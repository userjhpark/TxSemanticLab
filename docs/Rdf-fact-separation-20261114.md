# RDF 사실 요약·PDF 원문 인용 분리 — 2026-11-14

구현과 실제 전후 비교를 완료했다. 직전 실제60건과 새60건(30분23초)을 비교했다. 사실 요약·조건·원문 표시를 개선했으며 **기존 공식 문구 점수는 RDF0/9 그대로**다. 새 요약을 정답으로 추가 집계하거나 채점 기준을 완화하지 않았다.

새 ROOT의 기존 네 프로젝트 참조 방향, PDF 청킹, 승인 계약, 정답·인용 검증을 유지한다. 현재 승인 제58조 단일 데이터셋과 직전 실제60관측을 기준선으로 고정했다. 제45조·제50조 승인본은 별도 보존하며 비교 분모를 바꾸기 위해 합치지 않는다.

## 구현

QueryAnswer.Facts에 승인된 사실 요약과 PDF 원문 인용을 별도 저장한다. 기존 Claims.Quote는 승인 RDF 요약에 대한 인용으로 유지한다. PDF 인용을 이 필드에 덮어쓰지 않는다. 모델은 여전히 승인 근거 ID만 선택하며 추가 자유 문장 생성은 하지 않는다.

- Facts.Text: 승인 Summary의 첫 문장. 질문·정답 문구를 읽거나 끼워 넣지 않는다.
- Qualifications: 나머지 승인 문장 전체. 예외·또는 관계·계속근로 조건을 버리지 않는다.
- Conditions: 승인 구조의 조건 Label 전부.
- UnconfirmedItems: 승인 구조에 결합된 미확정 항목을 그대로 보존. 자동 적용 판단 금지.
- OriginalQuotes: 승인 SourceBindings를 현재 문서 스냅샷에서 다시 찾아 파일·버전·페이지·UTF-16 시작 위치·텍스트를 검증. 240자 초과 바인딩은 모든 후속 구간을 보존한다. 이는 원본 화면의 새 OCR 인증이 아니라 복원된 동일 PDF 추출 스냅샷과의 문자 일치 검증이다.

RDF 카드에는 사실 요약, 조건·유의사항, 미확정 사항, PDF 원문을 구분해 표시한다. 동일 원문 바인딩은 표시만 중복 제거하고 각 Rule의 연결은 유지한다. 통합 답변은 RDF 사실과 PDF 인용을 구분하고 긴 RDF 원문 인용을 반복하지 않는다. 충돌·오류에서는 사실 결론을 표시하지 않는다. 기존 근거 버튼은 승인 Rule·PDF 원문 탐색 연결을 유지한다.

요약 생성 전에 Approved/current 상태·세대·문서 해시·스냅샷을 확인한다. 요약 문구가 승인 Summary와 다르거나 원문 연결이 깨지거나 적용 범위 미확정 Rule이면 오류로 보류한다. 생성 후 및 전체 질의 종료 전에 기존 재검증을 다시 수행한다. 오류·충돌·추가 확인 상태의 일반 대화 전환은 허용하지 않는다.

## 평가 원칙

공식 평가기는 기존 Claims.Quote만 채점한다. 새로운 Facts.Text·조건 Label·원문 표시를 문서 정답에 섞지 않는다. 기존 문구 점수와 새 구조·출처 보존 지표는 별도 보고한다. Facts에만 정답 문자열이 있어도 공식 점수를 올릴 수 없음을 합성 테스트로 검증한다.

Q01–Q05의 기존 채점 제외, Q14 정답 미확정, 미확정37항목·분할/사업 계속 불가2Rule 자동 적용 금지를 유지한다. 일반 대화·시스템 정보·계산값도 문서 정답에서 제외한다. 새 의미 정답률이나 개인 적용 자격, 범용 RDFS/OWL 추론 효과를 주장하지 않는다.

## 실제 전후 결과

| 항목 | 전 | 후 |
|---|---:|---:|
| 실제 관측 | 60 | 60 |
| 별도 Facts 필드가 있는 제58조 RDF 답변 | 0 | 20 |
| 승인 원문과 분리된 사실 요약 | 0 | 36 |
| 별도 필드의 검증된 PDF 바인딩 인용 | 0 | 44/44 |
| 중복 제거 후 화면 표시용 원문 구간 | 0 | 28 |
| 기존 RDF 인용 유효성 | 36/36 | 36/36 |
| 기존 통합 인용 유효성 | 113/113 | 113/113 |
| RDF 공식 문구 점수(각 설정) | 0/9 | 0/9 |
| PDF·통합 공식 문구 점수(각 설정) | 1/9 | 1/9 |
| 인용·원문 구간·출처 탐색 오류 | 0 | 0 |
| 실행 오류·충돌 | 0 | 0 |

20답변은 제58조 5문항×4설정이며 정답 미확정 Q14도 포함한 구조 검증 수다. 정답률이 아니다. 조건·유의사항과 미확정 항목은 각 승인 Rule에서 전체 보존했고 독립 로컬 감사도 통과했다. 기존 Claims 인용은 PDF/RDF/통합 각각60/60 동일하다. 비교 도구의 Changed*Answers는 이 기존 인용 내용의 변경 수이며 새 Facts 필드·표시 변화는 별도 지표로 집계했다.

채점9문항 중 Q06–Q10 다섯 문항은 이번 제58조 단독 승인본의 범위 밖이다. Q11·Q12·Q13·Q15의 기존 승인 요약과 정답 문자열 표현 차이는 유지된다. 공식 점수는 새 Facts.Text·조건·PDF 인용을 합쳐 올리지 않았다. 이번 개선은 답변의 구분 표시와 근거 추적이며, 새 의미 정답률이나 사실 정확도 개선을 입증한 결과가 아니다.

범위 밖40관측 RDF 답변0·금지Rule채택0·중복Rule0, 선택된 조건 묶음20/20 유지. 모델의 원선택23인용·코드의 조건 보존13인용도 동일하다. 사실 요약 36개는 코드가 승인 문장을 나눈 결과이며 모델의 자유 요약 생성이나 RDF 추론 실적으로 집계하지 않는다.

선두 요약 문장은 평균99.78자였던 승인 Summary에서61.44자로 구분됐다. 나머지 문장은 조건·유의사항으로 전부 표시한다. 이 값은 첫 문장의 길이이며 전체 답변 길이가 줄었다는 뜻이 아니다. 전체 원문 연결은 별도 필드로 보존한다.

| 설정 | 전 평균 초 | 후 평균 초 |
|---|---:|---:|
| Qwen3-Cpu-SQLite | 26.91 | 27.67 |
| Qwen3-Cpu-Lucene | 26.82 | 27.20 |
| Phi4Mini-Cpu-SQLite | 47.79 | 48.05 |
| Qwen3-GpuPreferred-SQLite | 12.18 | 12.35 |

질문 접수부터 세 답변·검증 종료까지의 wall-clock 시간이며 각 설정15문항1회 평균이다. 이번 단회에서는 소폭 증가했다. 다른 시점의 단회 측정이므로 변화의 인과 효과나 유의성을 주장하지 않는다. 실제 모델 실행 중 빌드·일반 회귀를 병행하지 않았다. 모델 호출140회 유지, GPU설정35호출 실제Cuda·CPU대체0. 새 자유 요약 모델 호출은 추가하지 않았다. GPU 실패 강제 실험은 이번에 재실행하지 않았다.

## 실제 빌드·테스트

- CPU Debug·Release, GPU Debug·격리 Release 모두 최종 경고0·오류0.
- 최종 일반 회귀366개 통과, 실패·건너뜀0. 새 단위14개 포함.
- 새 경계 단위14개 통과: 미승인/구버전/적용금지 거부, 잘못된 ID·부분 인용에서 전체 사실 생성 금지, 가짜 PDF 인용 거부, 긴 원문·유니코드 후속 구간 보존, 기존 채점 격리, 충돌 시 결론 표시 금지.
- 실제 승인 자료 사전검증1개 통과: Q11–Q15에서9개 요약과 모든 원문 바인딩 대조, 미확정·분할/사업 계속 불가 자동 적용 차단 유지.
- 실제 Qwen/Phi 평가 테스트1개 통과(내부60관측,30분23초).
- Python 기존 비교 경계5개·새 근거 감사7개 통과. 실제 새36요약·44원문 인용의 독립 감사도 통과.

초기 Core 선언에서 C#7.3 미지원 nullable 문법 오류가 있었으며 기존 언어 버전에 맞게 수정했다. 최초 변조 테스트는 JSON 이스케이프 때문에 변조가 적용되지 않아 실패했고 실제 JSON 필드를 변조하도록 수정했다. 위 결과는 수정 후 최종 통과 결과다.

실행 명령(새ROOT, 기존로컬SDK/패키지, 네트워크복원없음):

```powershell
dotnet build TxSemanticLab.sln --no-restore -p:TxSemanticLabUseCuda=true
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore -p:TxSemanticLabUseCuda=true --filter 'FullyQualifiedName~RdfFactSummaryTests' --logger 'trx;LogFileName=rdf-fact-unit-20261114.trx'
# 로컬 승인 작업공간/자료 경로 지정 후 사전검증
# TXSEMANTICLAB_APPROVED_WORKSPACE=Data/approved/article58-v3-20261114 (절대 경로)
# TXSEMANTICLAB_APPROVAL_ARTIFACTS=Data/verification/rdf-fact-separation/20261114 (절대 경로)
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory=LocalParentalRdfSelection' --logger 'trx;LogFileName=rdf-fact-preflight-20261114.trx'
# 실제 모델 평가: 위 경로 + MODEL_ROOT=Models, APPROVAL_EVAL_PHASE=after,
# CUDA bin/x64를 현재 셸 PATH에 지정. 영구 환경 변경 없음.
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore -p:TxSemanticLabUseCuda=true --filter 'TestCategory=LocalParentalApprovalComparison' --logger 'trx;LogFileName=rdf-fact-native-models-20261114.trx'
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu' --logger 'trx;LogFileName=rdf-fact-regression-20261114.trx'
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true -p:OutputPath=bin/contract-verification/Release/ --no-restore
```

## 보존·실행·한계

동결540파일 중 계획한 기존 운영3파일(QueryAnswers/QueryOrchestrator/QueryPresenter)·실제자료 테스트1파일만 변경했다. Core RdfFactSummary와 App.Base RdfFactSummaryBuilder를 추가했다. 실제 평가 소스91파일은 실행 중·후 모두 동일하다. 청킹·정답·인용·평가 소스·네프로젝트 참조 방향·기존제45/50조승인본 유지. 원 승인139산출물·현재Approved15·45이력·세대f7dbe1128db64519bc187da47bbe39a2 유지, 재승인 없음.

미확정37항목, 분할 사용·사업 계속 불가2Rule 자동 적용 금지, Q01–Q05채점제외·Q14미확정을 유지했다. 일반 대화·시스템 정보·계산값은 문서 정답에 포함하지 않는다. 이번에 검증한 것은 승인 텍스트의 보존과 복원된 동일 PDF 스냅샷 문자열 연결이다. 실제 화면을 다시 읽은 OCR 품질 인증이나 인적 의미 정답률, 개인 자격·달력·범용RDFS/OWL 추론 검증은 아니다. 기존 FontMapping/VisualReviewRequired 등 추출 경고도 보존했다.

CPU 실행은 tools/Start-ApprovedArticle58.ps1, GPU는 동일 스크립트의 -Gpu 옵션을 사용한다. 최종 Release 실행 파일에 소스 변경이 반영됐다. 실제 WinForms 화면 재조작은 이번 미검증이며 표시 함수·오류/충돌 표시 계약은 테스트했다. AnswerQualityVerified=false를 유지한다.

로컬 상세결과: Data/verification/rdf-fact-separation/20261114/의 comparison.json·comparison-summary.csv, fact-separation-audit.json·fact-separation-cases.json, fact-source-preflight.json, final-verification.json·final-artifact-manifest.json 및 test-results/TRX. 기준선은 rdf-phrase-audit/20261114/evaluation-after의 실제60관측을 바이트 동일하게 보존했다.

사내 자료·질문·모델은 로컬에서만 처리했다. 외부 전송과 Git stage/commit/push는 실행하지 않았다.
