# Qwen GPU 지연 분석과 모델 재사용 — 2026-11-12

## 비교 범위

직전 JSON 안정화 완료 실행 `run-57073f5921d442bf8216916e31f2caa9`를 개선 전으로 고정했다.
기준 결과 SHA는 `040cc8789553879845d078a165dc42ce456548cd2a59efcc99c88dabbe81c9b2`다.
PDF·고정 Q01–Q15·정답 Facts/Alternatives·원문 구간 진단·스키마·프롬프트·근속 조건 선택·인용 검증은 바꾸지 않는다.
검증은 사내 자료와 모델을 로컬에서만 사용한다. 새 패키지·프로젝트·외부 서비스는 없다.

장비는 RTX 4060 Laptop GPU, 드라이버621.01, Windows x64, SDK10.0.404, GenAI0.19.0이다.
직전 보고의 GPU 평균6.13→8.02초는 서로 다른 시점의 문항당1회 관측이었으므로, 그 차이 전체를 특정 원인에 단정하지 않는다.

## 원인 분석

기존 보고에는 모델 로딩과 생성기 준비의 상세 시간이 없어 과거 실행을 사후 분해할 수 없었다.
이번에는 모델 파일 무결성 확인, 모델 로딩, 입력 토큰화, 생성기 준비, 입력 처리, 토큰 생성, 디코딩 시간을 추가 기록했다.
기존 시간 필드를 제거하지 않았고, API/프로젝트 참조 방향은 유지한다.
BackendWallTime에는 자원 해제 등 주변 시간이 포함된다. 모델 로딩은 문법 준비를 포함하지 않으며,
GeneratorSetupTime은 GeneratorParams·SetGuidance·Generator 생성 전체다. 각 값의 경계를 구분해 읽는다.

동일한 세 문항의 채택 원문 문맥을 고정하고 두 라운드에서 실행 순서를 바꿔18회 실제 CUDA 추론을 수행했다.
이는 전체 검색 평가와 별도의 네이티브 원인 분리 실험이며, 정답 판정이나 전체15문항 측정으로 소개하지 않는다.

| 모드 | 실행 수 | 평균 전체 초 | 모델 로딩 초 | 생성기 준비 초 | 생성 단계 초 | 생성 루프 호출 수 |
|---|---:|---:|---:|---:|---:|---:|
| 문법 제한 없음(진단 전용) | 6 | 5.980 | 1.513 | 0.0019 | 2.440 | 23.67 |
| 기존 JSON 스키마 | 6 | 7.555 | 1.428 | **1.511** | 2.612 | 23.67 |
| JSON + force-forward(진단 전용) | 6 | 7.177 | 1.385 | **1.472** | 2.337 | 16.67 |

세 모드의 진단에서는 JSON/인용 오류와 추론 오류가 각각0이었다. 전체 의미 정답의 증거는 아니다.
문법 제한의 증가분은 주로 생성기 준비에 관측됐다. 토큰 생성만의 평균은 제한 없음1.674초/기존 스키마1.656초로 비슷했다.
force-forward는 호출을 줄였지만 매 질문의 약1.5초 준비는 남았다. **생산 경로에서는 계속 force-forward=false**다.
문법 제한을 제거하거나 프롬프트·답변 수치를 바꾸는 방법은 적용하지 않았다.

## 수정과 격리

- ApplicationServices가 생성하는 Backend에만 GPU 모델 한 개의 재사용을 켰다. 직접 생성하는 Backend는 기본적으로 기존 일회성이다.
  같은 검증된 모델·장치·CPU 스레드 조건에서 Model/Tokenizer와 모델에 연결된 불변 준비 자산을 재사용한다.
  매 질문 Generator·입력·KV 상태·문법 진행 상태는 새로 만든다. 다른 질문의 답이나 근거를 캐시하지 않는다.
- 모델 카탈로그는 매 요청 모든 자산 크기와 SHA를 여전히 확인한다. 비용 약1.9초는 이번 최적화에서 생략하지 않았다.
  자산 manifest 해시를 재사용 키에 포함해 같은 경로·파일 크기·설정 해시라도 가중치가 바뀌면 모델을 새로 로딩한다.
- 모델/스레드 변경, CPU 전환, 취소·추론 오류 시 기존 GPU 모델을 해제한다. Backend 단위 잠금으로 재사용과 해제를 직렬화한다.
  앱 종료와 평가 종료에 ApplicationServices.Dispose가 소유한 Backend를 해제한다. 프로파일링을 켠 실행은 모델을 유지하지 않는다.
- 처음 질문은 여전히 초기 로딩과 문법 준비를 수행한다. 이후 질문의 개선과 구분해 기록한다.
  실행 중 GPU 메모리에 모델 하나를 유지하는 비용이 생긴다. 제한 시간·토큰 한도·실패 시 CPU 대체는 유지한다.
- JSON schema, greedy 설정, 토큰 한도, 원문 문맥, 정답·인용 검증기는 그대로다.
  단계별 시간과 ModelReused 여부를 답변 실행 이력에 보존한다.

집중 실험에서 처음 질문은 약7.7초, 준비된 모델을 사용한 질문은4.2–4.9초였다.
모델 로딩은약1.5초→1ms미만, 생성기 준비는약1.6초→1–3ms로 줄었다.
Q01→Q09→Q12→Q01에서 처음/마지막Q01의 출력 문자열이 같았고 모두 기존 인용 검증을 통과했다.
취소·CPU전환·Qwen→Phi→Qwen 교체 후 새 모델 로딩도 확인했다. 잘못된 실제 CUDA 장치 번호를 사용한 실패에서는
JSON 제한을 유지한 CPU 대체와 빈 claims를 확인했다. 이 합성 대체 실험을 사내 RDF 사실 검증으로 섞지 않는다.

## 전체 Q01–Q15 결과

완료 실행은 `run-fcd2c5d19a934a0e91a5d9fcdf8f8acc/Data/Results/results.json`이다.
PDF·질문/정답 바이트·모델revision/configuration·복원709청크 본문/계층/페이지/해시/검색 토큰이 동일함을 확인했다.
JSON 스키마·프롬프트·문맥 선택·정답/인용 검증기·네 프로젝트 파일도 해시가 그대로다.

| 구성 | 평균 초 전→후 | 중앙값 초 전→후 | 필수 원문 구간 전→후 | 형식/인용 오류 전→후 |
|---|---:|---:|---:|---:|
| Qwen CPU / SQLite | 13.35→13.59 | 14.02→14.21 | 9/9→9/9 | 0/0→0/0 |
| Qwen CPU / Lucene | 13.24→13.42 | 13.78→13.85 | 9/9→9/9 | 0/0→0/0 |
| Phi CPU / SQLite | 25.42→24.87 | 25.76→24.50 | 9/9→9/9 | 0/0→0/0 |
| **Qwen GPU 우선 / SQLite** | **8.02→4.70** | **8.14→4.56** | **9/9→9/9** | **0/0→0/0** |

GPU15건 전체 평균에 **초기 로딩1회도 포함**했고, 관측 감소율은41.4%다.
첫 질문Q01은8.65초이며, 모델을 재사용한 나머지14건은평균4.42초/중앙값4.49초다.
따라서 앱을 새로 열어 한 번만 질문할 때의 초기 지연이 해결됐다고 표현하지 않는다.

| GPU 단계 | 첫 질문 초 | 재사용14건 평균 초 |
|---|---:|---:|
| 매 요청 모델 파일 검증 | 2.774 | 1.812 |
| 모델 로딩/재사용 확인 | 1.816 | 0.000061 |
| 생성기 준비 | 1.357 | 0.001048 |
| 입력 처리·생성·디코딩 | 2.593 | 2.462 |
| 백엔드 전체(주변 처리 포함) | 5.766 | 2.464 |

- GPU15건 모두CUDAExecutionProvider, 실패에 의한CPU대체0, 재사용14/15다. CPU45건의모델재사용은0이다.
- 전후60건의 PDF Claims가 **문자열과 순서까지 동일**하다. 목표 조항15/15·고정Recall@5 12/15·필수 원문9/9·수치 누락0을 네 구성 모두 유지했다.
  채택 인용/원문 검증61/61, 형식 오류0·인용 오류0도 유지했다. 원문 판단의 기준을 바꾸거나 실패 사례를 제외하지 않았다.
- 기존 문구 일치 점수1/9·요소8/19는 네 구성 모두 그대로다. 사람 의미 정확도·충실성은null이다.
  PDF60건 모두Partial, 실제RDF승인0·후보3Pending·RDF60건NotFound를 유지한다.
- 전체평가는 구성/문항당1회이며 시점·전력/열 상태 등 환경 차이가 있을 수 있다. 41.4%는 이 실행의 관측값이다.
  다른 장비나 부하에 일반화한 보장/통계적 유의성으로 표현하지 않는다. CPU/Phi의 작은 시간 변화는 이번 GPU 최적화의 효과로 주장하지 않는다.

## 실제 검증과 시연

- CPU/GPU Release빌드 각각 경고0·오류0.
- 회귀·전체60회 평가를 포함한202개 통과(`gpu-latency-evaluation.trx`). 평가60건을 테스트60개로 중복 합산하지 않는다.
- 원인 분리 진단1개(실제18추론), 재사용·카탈로그·수명 집중6개 통과.
- 최종 네이티브재사용/모델교체/취소/CPU전환·실제GPU실패CPU대체2개 통과(`gpu-reuse-native-final.trx`).
  반복한 동일 검증을 고유 테스트 개수로 더하지 않는다. Python 비교/진단 도구6개 통과.
- `comparison-verified.json`, `comparison-summary.csv`, `comparison-cases.csv`(전후120행), `gpu-timing-summary.json`에 결과를 저장했다.
  `final-input-verification.json`은 고정 입력/검증 기준 파일9개의 해시 유지를 확인한다.

최신 별도 시연 자료는 `Data/demos/gpu-latency-20261112-fcd2c5d1/`다.
원본을 덮어쓰지 않았고 복사 데이터 해시 일치·승인0·후보3·AnswerQualityVerified=false를 확인했다.
다음 **CUDA 빌드**로 실행한 뒤 설정에서 **Qwen / GPU 우선**을 선택하고 같은 앱에서 연속 질문한다.
시연 자료의 기본 설정은CPU이므로 실제 사용 장치 표시를 함께 확인한다.

```powershell
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true
& ./src/TxSemanticLab.App.Win/bin/cuda/Release/net10.0-windows/TxSemanticLab.App.Win.exe `
  --workspace Data/demos/gpu-latency-20261112-fcd2c5d1 `
  --document-id stage11-local-document --dataset-id stage11-pending-human-review
```

CUDA/cuDNN 경로와 로컬 모델 준비는 README의 GPU 지침을 따른다. CPU 전용 실행 파일에서 CPU로 대체된 시간을 GPU 개선으로 비교하지 않는다.
평가 재실행은 앞선 Phi JSON 보고서의 동일 환경 변수/명령에서 TXSEMANTICLAB_EVALUATION_SUITE만
`Data/verification/gpu-latency/20261112/q01-q15.json`으로 지정한다. 새 run 폴더에 누적되고 latest-run 포인터가 갱신된다.

원인 분리 실험은 같은 로컬 CUDA 환경에서 다음과 같이 재현한다. 새 latency-* 폴더를 만들며 전체 평가 지표와 구분한다.

```powershell
$env:TXSEMANTICLAB_LATENCY_REPORT=(Resolve-Path Data/verification/phi-json/20261112/run-57073f5921d442bf8216916e31f2caa9/Data/Results/results.json).Path
$env:TXSEMANTICLAB_LATENCY_OUTPUT=Join-Path (Get-Location) 'Data/verification/gpu-latency/20261112'
$env:TXSEMANTICLAB_MODEL_ROOT=(Resolve-Path Models).Path
dotnet test tests/TxSemanticLab.Test.Win -p:TxSemanticLabUseCuda=true --filter TestCategory=GpuLatencyProbe
```

코딩/분석과 집중 검증 후 전체 반복 평가에 들어갈 때 모델을 낮춰도 되는 시점을 안내했다. 로컬 평가 대상 Qwen/Phi는 변경하지 않았다.

## 로컬 산출물과 한계

자료는 `Data/verification/gpu-latency/20261112/`에 저장한다.

- baseline.json, q01-q15.json, source-references.json, source-span-criteria.json, before-audit.json
- latency-*/observations.json, ablation-summary.json: 원인 분리18회, 입력 원문은 공개하지 않는다.
- model-reuse.json: 재사용/해제 집중 재현, native-fallback.json: 합성 GPU 실패/CPU 대체
- verification-inputs.json: 원본PDF·스키마/프롬프트·문맥 선택·정답/인용 검증기·프로젝트 파일 해시

Q01–Q05는 PDF 기준 정확도 제외·공지 차이 별도, Q14는 미확정이다. 실제 승인 RDF는0·후보3 Pending을 유지한다.
문자 일치/원문 보존을 의미 정확도로 바꾸지 않는다. 사람 검토 전까지 연구 답변의 정확성은 확정하지 않는다.
GPU/CPU 혼합 커널 모델이며 모든 연산이 GPU라고 주장하지 않는다. 여러 사용자 동시 부하·다른 GPU·전체 PDF 전사 정확도는 이번 측정 밖이다.
