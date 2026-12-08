# 제50조 조건·효과별 RDF 후보 확장 — 2026-11-13

합성 RDFS 예제를 실제 제50조의 출처 연결 후보로 확장했다. 원문은 고정본 PDF 실제 22~23쪽 화면과 복원 추출문을 대조했다. 사내 원문/조건/일수/질문 데이터는 로컬 Data 아래에만 작성했다. 기존 네 프로젝트/참조 방향·청킹·운영 답변 엔진·정답/인용 기준은 변경하지 않았다.

## 사람이 검토할 위치

`Data/reviews/article50-conditions-20261113/index.html`이 최신 검토 화면이다. `tools/Open-Article50Review.ps1 -CheckOnly`로 준비 상태를 확인하고 CheckOnly 없이 실행하면 기본 브라우저로 연다. 기존 8개 후보는 보존하고 공통 신청·유급 Rule을 추가한 새 9개 검토본을 만들었다. 이전 패키지를 덮어쓰지 않았다. 둘을 동시에 승인할 대상이라고 해석하면 안 된다.

| Rule 그룹 | 개수 | 구분한 의미 |
|---|---:|---|
| 제1항 각 호 일수 | 5 | 사건/관계 대상·신청 조건·유급·일수 |
| 제1항 공통 신청 | 1 | 열거 사건과 직원 신청 조건, 유급 성격 |
| 제2항 사용 시기 | 1 | 발생일 포함 전후 연속 사용 ‘원칙’ |
| 제3항 일반 개시 | 1 | 발생일 또는 다음 날, OneOf 선택 |
| 제3항 특수 조건 | 1 | 사망과 평일 근무 종료 후 조건, 다음 날 개시 |

모든 Rule은 Pending이다. 각 조건·효과를 정확한 원문 인용과 연결하고 DocumentId/SnapshotId/Revision/ProvisionId/ChunkId/파일 해시/내용 해시/페이지/인용 오프셋을 기록했다. 원문과 후보 사이의 연결을 검증한 것이며 의미 정확성에 대한 사람 승인을 대신하지 않는다. 제53·54조는 관련 원문으로 표시하지만 이번 제50조 Rule에 자동 합치지 않았다. Q01–Q05 채점 제외와 Q14 미확정은 유지했다.

## 구현 및 경계

- `tools/prepare_rdf_condition_review.py`: 로컬 비공개 blueprint와 문서 스냅샷을 검증하고 승인 계약용 candidates.json, 상세 검토 JSON, 별도 네임스페이스의 후보 TTL을 생성한다. 원문에 없는 인용·해시 불일치·누락 출처·끊긴 Rule 관계·선택 의미 누락·승인 입력을 거부한다. 기존 출력 패키지를 덮어쓰지 않는다.
- `docs/examples/source-linked-conditions/schema.ttl`: 회사 사실을 포함하지 않는 검토용 스키마. 후보·조건·효과·원문 구간 및 원칙/선택/예외 관계를 구분한다.
- `tools/render_rdf_review.py`: 기존 검토 화면에 구조화 조건·효과·적용 대상·예외 관계와 정확한 원문 구간을 추가했다. 카드별 원문 대조 체크와 메모를 JSON으로 다운로드하며 메모에 검토 파일 해시를 남긴다. 메모는 승인이나 자동 저장이 아니다.
- `LocalStructuredConditionReviewTests`: 실제 로컬 JSON/TTL 값·자료형·원문·출처와 RDFS 전파, Pending 후보의 답변 제외를 검증한다.

RDFS 두 규칙(하위 속성 전파/클래스 소속 전파)으로 검토 그래프에 72트리플을 추가했다. 대안 조건은 필수 조건으로 바뀌지 않는다. 이는 분류/관계 전파이며 새 휴가 권리나 일수 생성이 아니다. AllOf/OneOf와 overridesRule는 검토 의미를 표시한다. 예외 우선순위나 달력 계산을 RDFS만으로 실행하지 않았다. OWL 추론기를 도입하지 않았다.

현 승인 계약은 Rule 요약·출처만 저장한다. 상세 조건·효과 TTL은 검토 전용이며 향후 승인·실행에는 별도 버전 계약과 검증이 필요하다. 운영 materializer나 답변 경로로 자동 반영하지 않았다. 이번 후보는 로컬 원문 대조 blueprint로 작성했으며 새 LLM 추출 호출은 없다.

## 실제 검증

- 최종 C# 회귀 **277 통과, 실패/건너뜀 0**: 일반 테스트 + 고정 모델 파일 검증 + 실제 로컬 후보 검증 2개. TRX: `tests/TxSemanticLab.Test.Win/TestResults/article50-conditions-regression-final-20261113.trx`.
- Python 후보 준비 경계 테스트 **3개 통과**. 승인/버전 변경, 위조 인용/해시/누락 출처, 선택 의미/예외 연결 손상을 거부했다.
- CPU/GPU Release 및 GPU Debug 빌드: 경고 0·오류 0.
- 실제 후보 JSON과 TTL의 효과 값/자료형 및 조건 출처를 비교했고 일수를 원문 구간과 대조했다. 예외는 사망 관련 세 Rule에만 연결되어 결혼에 적용되지 않는다.
- 별도 검토 저장소에 Pending 9개 등록, Approved 0·승인 TTL 0트리플·재시작 전후 승인 답변 근거 0건. 검증용 저장소 두 개는 동일한 9개 후보의 격리 증명이며 실제 후보 18개를 만들었다는 뜻이 아니다.
- 기존 검토 패키지 318파일과 질문 JSON/PDF/운영 src의 해시 동일성을 확인했다. 이전 기준선 manifest는 변경하지 않았다.
- 로컬 headless 화면 미리보기와 메모 내보내기 코드의 DOM 대역 검증을 수행했다. 사람의 실제 브라우저 다운로드 조작까지 검증했다는 뜻은 아니다.

새 실제 모델 추론, Q01–Q15 재평가, 날짜 계산 또는 규정 의미에 대한 정답 승인은 수행하지 않았다. 승인 RDF 부재는 유지된다. 사내 자료 전송·공개 커밋·Git stage/commit/push는 하지 않았다.

## 다시 검증하는 명령

```powershell
$env:TXSEMANTICLAB_REVIEW_PACKAGE = Join-Path $PWD 'Data/reviews/article50-conditions-20261113'
$env:TXSEMANTICLAB_REVIEW_WORKSPACE = Join-Path $env:TXSEMANTICLAB_REVIEW_PACKAGE 'workspace'
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -p:TxSemanticLabUseCuda=true --no-build --no-restore --filter 'TestCategory=LocalRdfReview'
python -m unittest discover -s tools -p test_prepare_rdf_condition_review.py -v
python tools/render_rdf_review.py --package Data/reviews/article50-conditions-20261113
./tools/Open-Article50Review.ps1 -CheckOnly
```

다음 작업은 사용자가 카드별 원문과 해석을 검토하고 수정 사항을 남기는 것이다. 메모 작성 뒤에도 별도 승인 요청 전에는 Pending을 유지한다.
