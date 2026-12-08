# 질의 속도 구간별 진단 — 2026-11-18

현재 지연의 주된 개선 대상은 그래프 DB 교체가 아니라 반복 원문·승인 검증과 모델 처리다. 이번에는 계측만 추가했으며 최적화는 하지 않았다.

## 실제 측정

동일 PDF(709청크), 현재 Q01–Q15 중 Q14 한 문항, 승인 45·50·58조 38 Rule 읽기 그룹, Qwen3/SQLite. GPU 첫 실행 → 같은 인스턴스 GPU 반복 → CPU 순서. 앱 종료 확인 후 실행했다. 첫 실행은 프로세스 기준이며 OS 파일 캐시가 비어 있다는 뜻은 아니다.

| 측정 | 전체 | 모델 호출 합계 | 모델 호출 외 잔여 벽시계 시간 |
|---|---:|---:|---:|
| gpu-first | 33.06초 | 18.04초 | 15.02초 |
| gpu-repeat | 27.46초 | 13.35초 | 14.11초 |
| cpu | 57.12초 | 43.02초 | 14.10초 |

매 질문 모델 호출 3회(RdfIntent/PdfAnswer/RdfAnswer), 총 9회. GPU 6회 모두 실제 Cuda/CPU 대체 0, CPU 3회는 명시 CPU 정책. GPU 모델은 첫 호출 후 재사용했다. CPU는 매 호출 모델을 다시 로드했고 합계 8.11초였다. CUDA 배포에서 CPU 정책을 비교했으므로 CPU 전용 배포 성능과 동일하다고 단정하지 않는다.

## 지연 위치

GPU 반복 실행 기준:

| 구간 | 횟수 | 포괄 시간 |
|---|---:|---:|
| 원문 현재 스냅샷 로딩·무결성 확인 | 905 | 10.603초 |
| 승인 상태 확인 | 25 | 10.692초 |
| 모델 파일 출처·전체 SHA 검증 | 3 | 6.005초 |
| SPARQL 실행·결과 구성 | 3 | 0.00214초 |
| 통합 조건부 결론 경로와 전후 검증 | 1 | 4.721초 |
| 그 안의 조건부 결론 계산 자체 | 1 | 0.00122초 |

위 시간은 부모·자식 구간을 포함하므로 서로 더하면 안 된다. 모델 호출 시간에는 모델 파일 검증·모델 로딩·생성 준비·생성이 포함된다. 잔여 벽시계 시간은 전체에서 직렬 모델 호출 시간을 뺀 값이며, 병렬로 겹친 비모델 작업 총량이 아니다.

원문 읽기 905회 중 즉시 부모 구간은 Approval.GetState 666회, Rdf.QueryGroup 155회, Evidence.Validate 56회, Evidence.Revalidate 23회, 기타 5회다. FileDocumentRegistry.LoadCurrentAsync는 매번 manifest 역직렬화와 원본 PDF SHA-256을 다시 수행한다. RdfApprovalWorkflow.Run은 상태를 읽을 때마다 Reconcile로 각 후보를 재검토하고 ValidateDraft/StructuredReviewContract.ValidateLive에서 같은 원문을 반복 읽는다. 모델도 호출마다 LocalModelCatalog.ResolveAsync에서 전체 모델 자산 해시를 확인한다. 이는 RDF 의미론의 계산 비용과 구분해야 하는 현재 프로그램의 검증 구현 비용이다.

일반 RDFS/OWL 추론기는 실행하지 않았다. 이번 조건부 결론은 기존 C# 제한된 Rule 조합이며 모델 호출을 추가하지 않는다. Neo4j로 SPARQL 구간만 대체해도 현재 수십 초 지연을 크게 줄일 근거는 없다.

## 기존 결과와 비교

직전 실제 모델 결과(q14-confirmed 재채점 원본)의 같은 Q14는 GPU 20.02초/CPU 41.61초였다. 이번 GPU 반복 27.46초/CPU 57.12초로 더 길다. 날짜·컴파일 구성·캐시·실행 순서·추가된 검증 경로가 달라 통제된 전후 최적화 비교가 아니다. 이번 결론 경로 4.67~4.72초는 직접 계측했지만, 과거 대비 증가분 전체를 그 경로 탓으로 돌리지는 않는다.

세 실행 모두 과거 같은 구성의 PDF/RDF/통합 Claims와 Facts는 그대로다. 신규 조건부 결론은 총 18개월·대안 3개·개인 자격 미확정으로 생성됐다. 기존 Q14 문구 점수는 세 카드 모두 불충족 그대로이며, 별도 결론을 문서 정답으로 가산하지 않았다. 인용·원문 검사 카드별 24/24(통합 카드의 중복 포함), 출처 탐색은 실행별 고유 4개, 오류 0. 승인 저장소 321개 파일과 현재 질문·정답 세트 SHA가 보존됐다. Q01–Q05 공지 차이 제외, 제58조 세부 미확정 사항과 자동 적용 금지는 유지한다.

## 변경과 검증

App.Base에 내용·경로를 싣지 않는 ActivitySource 시간 계측만 추가했다. 리스너가 연결되지 않으면 진단 파일을 쓰지 않는다. 프로젝트 참조·PDF 청킹·모델 프롬프트/생성 옵션·정답/인용 기준·승인 파일·저장 설정은 변경하지 않았다. 테스트와 수집 결과는 모두 로컬에 있다.

- CUDA 테스트 Release 빌드: 경고 0/오류 0.
- 실제 Q14 GPU 2회/CPU 1회를 포함한 로컬 진단: 1 테스트 통과(2분 12초).
- 첫 일반 회귀: 395 통과/2 실패. UI 배포 DLL이 이전 빌드라 무결성 보호 검사에서 중단됨. 실패 TRX 보존.
- 전체 CPU Release 재빌드: 경고 0/오류 0. 최종 일반 회귀 397/397 통과.
- 실행 스크립트용 CUDA WinForms Release 재빌드: 경고 0/오류 0. -Gpu -CheckOnly로 CUDA·승인 38개 확인. 메인 앱을 상시 실행하지 않았다.

재실행 명령(PowerShell, ROOT에서):

```powershell
$env:TXSEMANTICLAB_PERFORMANCE_ROOT=(Get-Location).Path
$env:TXSEMANTICLAB_PERFORMANCE_OUTPUT=Join-Path (Get-Location).Path 'Data/verification/query-performance/20261118'
$env:PATH='C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.5\bin\x64;'+$env:PATH
dotnet build tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -c Release -p:TxSemanticLabUseCuda=true --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -c Release -p:TxSemanticLabUseCuda=true --no-build --no-restore --filter TestCategory=LocalQueryPerformance
```

기존 진단 파일을 덮어쓰지 않으려면 OUTPUT을 새 폴더로 지정한다. tools/summarize_query_performance.py는 본 측정 폴더를 재집계하는 도구다.

## 다음 개선 순서와 한계

1. 같은 검증 경계 안에서 동일 문서 로딩을 묶고 재사용한다. 먼저 스냅샷·해시·개정·승인 세대를 고정하고 변경/변조/질의 도중 변경 시 기존과 같이 차단되는 검사를 유지해야 한다. 전역 무기한 캐시나 검증 생략으로 줄이지 않는다.
2. 승인 상태의 한 번 검증된 스냅샷을 해당 작업 범위에서 공유하여 Rule별 반복 로딩과 같은 세대 반복 처리를 줄인다.
3. 모델 자산 검증의 반복 비용을 별도로 줄일 수 있는 안전한 수명·무효화 정책을 검토한다.
4. 같은 질문과 구성으로 최적화 전후를 여러 번 측정한 뒤 필요할 때 Q01–Q15 회귀로 넓힌다.

이번에는 Q14 1문항만 측정했다. Phi·전체 Q01–Q15·다른 규정 규모·동시 사용·일반 OWL 추론 성능은 검증하지 않았다. 아직 성능 개선율이나 절감 보장값을 제시할 수 없다.
