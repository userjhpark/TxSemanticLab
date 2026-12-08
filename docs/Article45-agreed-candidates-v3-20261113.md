# 제45조 합의 해석 반영 후보 v3 — 2026-11-13

제45조14개 Rule의 확인 의견을 **새 후보 v3**에 반영했다. 승인 계약은 **v2를 유지**하며 계약에 묶이는 Rule JSON/TTL 안에 선택적 연차 의미 주석 v1을 추가했다. 현재 **Pending14 / Approved0**이며 RDF 승인은 수행하지 않았다. 이전 후보와14개 확인 의견을 포함한46파일은 해시가 동일하다.

## 검토할 최신 묶음

`Data/reviews/article45-conditions-20261113-v3/index.html`에서 원문·후보·기간의 의미·효과 범위를 나란히 확인한다. 기본 도우미도 v3를 연다.

```powershell
./tools/Open-Article45Review.ps1 -CheckOnly
./tools/Open-Article45Review.ps1
```

이전 묶음 `Data/reviews/article45-conditions-20261113/`은 덮어쓰지 않았다. 같은 DatasetId/RuleId의 후보 개정본이며 서로 다른 검토 공간에 보존했다. 운영 저장소에 둘을 함께 가져오거나 승인한 것이 아니다.

## 반영한 내용

### 기간의 용도

| 구분 | 새 표현 | 의미 |
|---|---|---|
| 제1항의1년 | AttendanceAssessment | 출근율을 보는 산정기간. 휴가 사용기한이 아님 |
| 제2항 두 분기의1개월 | MonthlyAccrual | 개근에 따라1일을 부여하는 단위. 새 사용기간이 아님 |
| 제3항의매2년 | SeniorityIncrementCycle | 최초1년을 초과한 계속 근로기간의 가산 산정 주기 |
| 제6항의일반1년 | LeaveExercise / Duration | 일반 휴가 사용기한. 실제 기산점은 별도 확인 |
| 제6항의최초1년 종료 | LeaveExercise / Deadline | 처음1년 근무가 끝나는 시점까지. 개근월마다 새1년을 주지 않음 |

기존 Effect.Window를 연차 후보에서 제거했다. 기간6개를 Role/Kind/Anchor/정수 Amount/Unit/원문 연결로 구분하며, 종료 시점 기준은 Amount/Unit을 넣지 않았다. 출근율 산정기간과 사용기간, 가산 주기의 혼동을 검증에서 거부한다. 일수도 기본 부여·개근월 부여·가산 단위·총상한을 DayValueMeaning으로 구분했다.

### 월 개근 대상의 관계

1년 미만과 출근율80퍼센트 미만 분기는 서로 배타적이지 않은 같은 급부다. 하나 이상 해당하면 되는 AnyOfInclusive 관계와 OncePerCompletedMonth 정책, EmployeeAndAccrualMonth 중복 구분 기준을 공유한다. 같은 직원·같은 개근월을 두 번 부여하는 표현, 두 분기의 급부 일수 불일치·구성원 불일치를 거부한다. 실제 개근 기록을 평가하거나 휴가를 지급한 것은 아니다.

### 적용·예외가 바꾸는 부분

Rule 전체를 덮어쓰는 OverridesRuleIds는 v3 연차 후보에서 비웠다. 대신 원문에 연결된 ScopedRelations16개에 대상 Rule·바꾸는 부분·처리·조건 충족 시라는 제한을 명시했다.

- 근속 가산은 제1항 기본휴가의 일수에 연결한다.
- 25일은 기본+가산의 합계 상한이다. 제2항 월 개근 급부로 확대하지 않는다.
- 사업 운영 지장 예외는 청구한 **시기만** 변경 가능하게 표현한다. 일수·유급·임금 의무를 없애지 않는다.
- 출근 간주3종은 제1항 출근율과 제2항 월 개근 산정에 연결한다. 임신/육아휴직의 법률명·조문 범위는 요약과 원문에 보존했다.
- 1년 미만 직원의 별도 기준은 **사용기한만** 바꾼다.
- 회사 책임으로 사용하지 못한 경우는 **기한 경과에 따른 소멸 여부만** 조정한다. 무기한 이월·수당·보상·새 연장기간을 정하지 않는다.

잘못된 대상·효과 범위 확대·무조건 예외·필요한 연결 누락을 거부한다. 모든 연결은 후보 데이터의 검토 의미이며 RDFS/OWL 추론이나 실제 조건 성립·날짜 계산을 수행하지 않는다.

## 같은 승인 계약과 미승인 격리

여섯 파일 candidates.json, structured-candidates.json, candidate-facts.ttl, schema.ttl, source-snapshot.json, source.pdf를 새 해시/묶음 다이제스트로 결합했다. schema에 ReviewPeriod/SharedEntitlementGroup/ScopedEffectRelation과 해당 어휘를 추가했고, 필요한 클래스 누락도 거부한다. 후보 개정3의 연차 Rule에서 의미 주석 전체를 빼면 가져오기를 거부한다. 구버전 후보와 제50조 계약은 주석이 없는 기존 형식도 그대로 지원한다.

Rule의 JSON 전체·TTL 투영·스키마·등록 원문 다이제스트를 포함한 기존 검토 계약을 유지한다. 변경 시 재검토·승인 무효·새 이력·미승인/구버전 제외 계약도 유지한다. 원래 확인 의견은 이전6파일을 대상으로 한 기록이므로 interpretation-confirmations.json에 원래 파일/해시와 반영 관계를 보존했다. 이를 새 묶음의 승인으로 옮기지 않았다. **새 묶음에 대한 검토 다이제스트와 승인은 별도**다.

새 묶음의 별도 workflow는 Pending14이며 검토/승인 다이제스트는 모두null, 이력은 가져오기14건뿐이다. 재시작 전/후 승인 답변 조회0행, pending-export/approved.ttl 0트리플을 확인했다. 실제 제50조 승인 공간에는 가져오지 않았다.

## 실제 빌드·테스트

- 최종 C# **314개 통과 / 실패0 / 건너뜀0**: 일반/합성312 + 실제 제45조 v3 후보1 + 기존 승인 제50조 조회·선택 사전검사1. TRX는 article45-agreed-v3-final-20261113.trx다.
- 독립 합성 TTL로 새 기간 역할의 C# 투영을 확인했다. 기간 의미/기준점·출처·일수 역할·전체 Rule 덮어쓰기·효과 확대·스키마/주석 누락을 거부하고, 검토 후 파일 변경 시 NeedsRevision 및 답변 제외를 확인했다. 실제 사내 후보 승인 동작은 하지 않았다.
- 실제14개 JSON→TTL 전체 일치와 원문 구간/페이지/해시, 기간6개·관계16개·공통 급부1개를 dotNetRDF/SPARQL로 확인했다. 조회가 조건 평가/계산의 성공을 뜻하지 않는다.
- Python **16개 통과**: 준비 경계7, 연차 의미 경계6, 검토 화면3. 실제 메모 내보내기 JavaScript도 DOM 대역에서14항목/승인false로 검증했다. 실제 브라우저 시각·다운로드 동작은 검증하지 않았다.
- 전체 Debug, CPU Release, GPU 별도 출력 Release 빌드 각각 **경고0/오류0**. 새 GPU 추론을 실행한 것은 아니다.

```powershell
$env:TXSEMANTICLAB_ANNUAL_REVIEW_PACKAGE = Join-Path $PWD 'Data/reviews/article45-conditions-20261113-v3'
$env:TXSEMANTICLAB_APPROVED_WORKSPACE = Join-Path $PWD 'Data/approved/article50-20261113'
$env:TXSEMANTICLAB_APPROVAL_ARTIFACTS = Join-Path $PWD 'Data/verification/article45-agreed-v3/20261113/approved50-preflight'
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter '(TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu)|TestCategory=LocalAnnualLeaveReview|TestCategory=LocalRdfSelection'
python -m unittest discover -s tools -p 'test_*review*.py' -v
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true -p:OutputPath=bin/contract-verification/Release/ --no-restore
```

## 보존과 한계

이전 검토본46파일, 제50조 승인 산출물93파일과 실제 Approved9/27이력은 그대로다. 원본PDF/등록 스냅샷709청크/질문 JSON·미확정 정답/인용·채점·검색·계산·질의 소스 및 네 프로젝트 참조도 유지했다. 기존 운영 소스 변경은 StructuredRuleGraph/StructuredReviewContract와 새 AnnualReviewSemantics의 검토 검증·투영뿐이다. Core/UI·패키지 참조는 변경하지 않았다.

**새 모델 호출과 Q01–Q15 답변/응답시간 평가는 실행하지 않았다.** 승인 전 후보를 답변에 사용하지 않았고, 연차 Rule의 운영 질의 선택·실제 계산/추론 연결도 추가하지 않았다. 회사 책임, 막대한 지장, 실제 출근/개근·임금 기준·사용기간 날짜·사용촉진/이월/수당 등은 확인된 사실과 관련 규정이 필요하다. 공식 법률·인사 판단의 자동화를 검증한 결과가 아니다.

결과는 Data/verification/article45-agreed-v3/20261113/의 final-verification.json, TRX, Python 로그, 보존 해시에 있다. 사내 자료는 로컬 Data에서만 처리했고 외부 API/업로드·Git stage/commit/push·RDF 승인은 하지 않았다. sources/와 기존 앱/대화 이력도 변경하지 않았다.
