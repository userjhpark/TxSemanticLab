# RDF 사실 요약 첫 문장 보완 — 2026-11-14

완료. Q11의 나이·학년 선택 관계와 Q12의 허용 의무 예외가 자동 금지는 아니라는 설명을 첫 문장에서도 명시한다. 승인된 기존 문장을 그대로 사용하며, 새 사실 표현이나 정답용 별칭을 추가하지 않았다.

## 변경

RdfFactSummaryBuilder가 승인 Summary에서 또는/그리고 관계 또는 자동 금지 설명이 뒤 문장에 있는 경우, 해당 문장까지 원래 순서대로 첫 문장의 괄호 설명에 넣는다. 단어·숫자·긍정/부정·관계는 바꾸지 않고 문장부호만 조정한다. 뒤의 다른 문장도 삭제하지 않는다.

- Q11: 첫 허용 문장에 학년 기준과는 또는 관계이고 판단 기준일은 미확정이라는 승인 문장을 포함한다. 나이와 학년을 동시에 요구하지 않는다. 계속근로 예외는 유의사항과 별도 예외 사실에 유지한다.
- Q12: 첫 예외 문장에 정확히6개월은 미만이 아니며 휴직의 자동 금지로 바꾸지 않는다는 승인 문장을 포함한다. 질문의 입사3개월만으로 개인의 허용/금지를 계산하지 않는다.

Q번호·정답·Rule ID·모델을 조건으로 문장을 끼워 넣지 않는다. 긍정/부정·그리고/또는도 승인 문장 그대로 옮긴다. 원래 정답 문자열인 초2, 신청과 의무적 허용 구별 등을 새로 만들지 않는다.

Facts의 파생 표시 버전은 ProjectionVersion=2로 기록한다. 이전 결과는 기본 버전1로 읽어 호환성을 유지한다. 버전2도 정확히 승인된 원래 문장 순서와 내용으로 만들어졌는지 독립 감사한다. 이는 사실 요약의 표시 규칙이며 Claims.Quote, 원본 PDF 인용, 근거 ID,240자/3개 인용 제한, 승인 계약을 완화하지 않는다.

## 동일 PDF·Q01–Q15 비교 방법

직전 실제 모델 평가60건(Qwen CPU SQLite/Lucene, Phi CPU SQLite, Qwen GPU SQLite)의 근거 선택을 고정하고 **수정된 실제 C# Builder로60건 재생**했다. 승인 상태·스냅샷·원문을 다시 검증했으며 기존 .NET EvaluationScoring으로 PDF/RDF/통합180개 평가를 재계산해 기록된 기준선과 동일한지 확인했다.

이번 변경은 모델 생성 이후의 결정적 요약 구성이다. 새 모델 추론은0회이며 전체 응답시간을 새로 측정하지 않았다. 이 결과를 새 Qwen/Phi/CUDA 추론 실험이나 속도 개선으로 표현하지 않는다. Data의 ProjectionOnlyMilliseconds는 재생 코드의 처리시간이며 전체 모델 응답시간과 다르다.

| 항목 | 전 | 후 |
|---|---:|---:|
| Q11·Q12 대상8관측에서 필요한 설명이 첫 문장에 명시됨 | 0/8 | 8/8 |
| 첫 문장이 달라진 사실 요약 | — | 16개 |
| 첫 문장 표시가 달라진 RDF 답변 | — | 8건 |
| 그 외52관측의 요약 문구 | 기준선 | 유지 |
| 원문 PDF 인용 | 44개 | 44개 동일·검증 통과 |
| RDF 공식 문구 점수(각 설정) | 0/9 | 0/9 |
| 기존 RDF 인용 유효성 | 36/36 | 36/36 |
| 기존 통합 인용 유효성 | 113/113 | 113/113 |
| 새 인용·출처 오류 | — | 0 |

16개는 Q11의 나이·학년·계속근로3요약과 Q12의 계속근로1요약×4설정이다. 바뀐 사실 수나8/8은 정답률이 아닌 첫 문장 표시 점검이다. 표시 버전 필드는 추가되지만 인용·상태·경고·근거는 바뀌지 않는다.

기존 별도 정답 요소 대조에서도 제58조 확인 대상4문항의 필수6그룹·추가 조건6점검을 그대로 보존했다. 첫 문장으로 옮긴 구절을 원문과 재대조하고 새 내용 해시에 의견을 연결했다. 기존 검토 의견을 해시 불일치 상태로 자동 재사용하지 않았다. 이 의견은 AssistantSourceComparison이며 사람의 새 확정 의미 정답률이 아니다.

Q01–Q05의 기존 정확도 제외, Q06–Q10의 이번 제58조 RDF 범위 밖, Q14의 정답 미확정을 유지한다. 분할 사용·사업 계속 불가 단서는 자동 적용하지 않는다. 일반 대화·시스템 정보·계산값을 문서 정답으로 집계하지 않는다.

## 실제 빌드·테스트

- CPU Debug·CPU Release·격리된 CUDA Release 솔루션 빌드 모두 경고0·오류0.
- 일반 회귀372개 통과(새 단위6사례 포함), 실패·건너뜀0.
- 사실 요약 단위20개 통과(일반 회귀에도 포함): 선택/결합 관계·부정 여부 보존, 중간 문장·미확정 보존, 이전 JSON 버전1 호환 등.
- 실제60선택 C# 재생 검증1개 통과(21초, 모델 추론 아님).
- 실제 승인 Rule 사전검증1개 통과(12초): 필요한 조건·예외와 미확정 적용 차단 유지.
- Python 원문·승인 텍스트 감사9개, 요소 평가 경계9개 통과. 버전2가 원래 없는 논리나 부정 표현을 추가하거나 관계를 바꾸면 거부한다.

재생 테스트 첫 실행은 기존 Evidence의 여러 생성자 때문에 JSON 직접 복원에 실패했다. 운영 DTO는 그대로 두고 테스트의 명시적 필드 복원으로 수정했다. 위 수치는 수정 후 최종 결과다.

실행 명령(새ROOT, 모든 .NET 명령 --no-restore):

```powershell
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-restore --filter 'FullyQualifiedName~RdfFactSummaryTests' --logger 'trx;LogFileName=rdf-lead-unit-20261114.trx'
# TXSEMANTICLAB_APPROVED_WORKSPACE=Data/approved/article58-v3-20261114 절대 경로
# TXSEMANTICLAB_APPROVAL_ARTIFACTS=Data/verification/rdf-fact-lead/20261114 절대 경로
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-restore --filter 'TestCategory=LocalFactLeadReplay' --logger 'trx;LogFileName=rdf-lead-replay-20261114.trx'
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu' --logger 'trx;LogFileName=rdf-lead-regression-20261114.trx'
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory=LocalParentalRdfSelection' --logger 'trx;LogFileName=rdf-lead-preflight-20261114.trx'
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true -p:OutputPath=bin/contract-verification/Release/ --no-restore
python -X utf8 -m unittest discover -s tools -p test_audit_rdf_fact_separation.py
python -X utf8 -m unittest discover -s tools -p test_evaluate_rdf_fact_elements.py
python -X utf8 tools/compare_rdf_fact_leads.py --root Data/verification/rdf-fact-lead/20261114
```

## 보존・한계

기존 운영 소스는 Core RdfFactSummary.cs와 App.Base RdfFactSummaryBuilder.cs 두 파일만 수정했다. 기존 단위·실자료 테스트 각1파일 수정, LocalFactLeadReplayTests.cs 추가. 네 프로젝트 참조, 검색·PDF 청킹·정답·인용·평가 코드는 유지했다. 새 소스는 CPU/CUDA Release 실행 파일에 반영했고 승인 실행 스크립트의 CheckOnly도 두 경로 통과했다.

기존 승인 입력·TTL·스키마·이력, 기존 실제 모델60관측은 해시 그대로 보존했다. Approved15/45이력/미확정37/자동 적용 금지2 및 금지Rule의 실행 적용 관계0을 확인했다. 재승인 없음. 전체 답변 상태는 여전히 Partial이며 개인 자격·날짜·범용RDFS/OWL 추론을 추가하지 않았다.

실제 WinForms 화면 재조작, 새 CPU/GPU 모델 추론·GPU 실패 대체·응답시간 측정, 원본 PDF 화면 재대조는 이번에 하지 않았다. 기존 추출 경고도 삭제하지 않았다. 단위 표시·실제 자료 재생·원문 문자열 연결을 검증한 결과다.

로컬 결과 Data/verification/rdf-fact-lead/20261114/: projection-replay.json, comparison.json, element-comparison-cases.json, before/after-element-review.json, lead-examples.md, final-verification.json, test-results/TRX. 사내 PDF·추출·질문·모델의 외부 전송과 Git stage/commit/push는 실행하지 않았다.
