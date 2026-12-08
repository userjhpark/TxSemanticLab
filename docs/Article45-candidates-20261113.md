# 제45조 연차유급휴가 · 승인 계약v2 미승인 후보 — 2026-11-13

새 ROOT에 **Pending14 / Approved0** 후보를 준비했다. 원본 PDF 물리21쪽 화면을 기존 복원 추출문과 대조했다. 새 추출/OCR/청킹은 하지 않았다. 사람의 원문 대조·의미 검토와 RDF 승인은 아직 남아 있다.

## 검토 방법

`Data/reviews/article45-conditions-20261113/index.html`에서 Rule 목록을 눌러 원문·후보를 나란히 대조한다. 정확한 인용/페이지/해시, 조건·효과·연결 관계와 HumanChecks를 함께 표시한다. 메모 체크/JSON 내보내기는 승인이 아니다.

```powershell
./tools/Open-Article45Review.ps1 -CheckOnly
./tools/Open-Article45Review.ps1
```

## 후보 목록

| Rule | 검토 내용 |
|---|---|
| a45-p1-basic | 제45조 ① 출근율과 기본일수 |
| a45-p2-first-year-monthly | 제45조 ② 1년 미만 월 개근 |
| a45-p2-low-attendance-monthly | 제45조 ② 출근율 미달 월 개근 |
| a45-p3-seniority | 제45조 ③ 근속 가산 |
| a45-p3-cap | 제45조 ③ 가산 포함 상한 |
| a45-p4-request-time | 제45조 ④ 직원 청구 시기 |
| a45-p4-wages | 제45조 ④ 휴가 중 임금 |
| a45-p4-business-exception | 제45조 ④ 사업 운영 지장 시기 변경 |
| a45-p5-injury | 제45조 ⑤ 1호 업무상 부상·질병 휴업 |
| a45-p5-maternity | 제45조 ⑤ 2호 법정 임신 관련 휴가 휴업 |
| a45-p5-parental | 제45조 ⑤ 3호 법정 육아휴직 휴업 |
| a45-p6-expiry | 제45조 ⑥ 일반 행사기간과 소멸 |
| a45-p6-first-year-window | 제45조 ⑥ 최초1년 종료까지의 기간 |
| a45-p6-employer-fault | 제45조 ⑥ 회사 귀책 소멸 예외 |

## 반드시 확인할 적용 관계

- 제2항의 `1년 미만 또는 출근율80퍼센트 미만`을 두 대상 분기로 나눴다. 둘을 동시에 충족해야 하거나 배타적으로 하나만 참인 조건으로 바꾸지 않았다. 두 대상이 겹쳐도 같은 개근월을 이중 합산하는 급부가 아니다. 연 출근율만으로 월별 개근을 추정하지 않는다.
- 근속 가산은 제1항 휴가에만 연결하고 3년 이상·최초1년 초과 매2년을 유지한다. 25일은 가산 포함 총 상한으로 구분하며 제2항 월 개근 급부의 일반 상한으로 임의 확대하지 않았다.
- 청구 시기·임금·막대한 사업 지장 시 시기 변경을 분리했다. 시기 변경은 휴가 자체나 유급/일수를 없애는 예외가 아니다. 통상임금 또는 평균임금 중 실제 기준·금액은 임의 선택하지 않는다.
- 업무상 부상/질병·법정 임신 관련 휴가·법정 육아휴직의 출근 간주는 제1항·제2항 적용에만 연결했다. 모든 휴직이나 계속근로기간·임금 판단으로 확대하지 않는다. PDF에 기재된 법령 참조를 보존하며 현행 법령을 외부 조회해 대체하지 않았다.
- 일반 미행사 소멸·1년 미만 제2항 휴가의 최초1년 종료 특칙·회사 귀책 미사용 예외를 분리했다. 귀책 예외를 무기한 이월·보상이나 새 정해진 연장기간으로 바꾸지 않았다.
- 회계연도 환산·정확한 연수/개근월·출근율 분모·귀책사유 판단·제46조 사용촉진/시행일은 추가 확인 대상이다. 기존 Q01–Q05 채점 제외·Q14 미확정도 그대로다.

## 계약과 실행 경계

같은v2 여섯 파일(`candidates.json`, `structured-candidates.json`, `candidate-facts.ttl`, `schema.ttl`, `source-snapshot.json`, `source.pdf`)을 전체 JSON/TTL/스키마/등록 스냅샷 다이제스트와 해시로 묶었다. 해시는 `review-manifest.json`에 있다. App.Base의 허용 Rule 유형에 AnnualLeaveRule만 추가했다. 버전은2이며 기존 변경 시 재검토·미승인/구버전 제외 계약을 유지한다.

일수는 Effect.Days 정수, 급부/가산/상한/출근간주/소멸 등은 Effect.Action으로 구분한다. 출근율·근속연수 조건은 원문 연결 Label로 보존하며 범용 수학식/조건 실행기는 아니다. overridesRule 등은 검토 관계이며 자동 법률 판단이나 RDFS/OWL 예외 실행을 뜻하지 않는다. **연차 유형의 운영 질의 선택·자동 계산 연결은 추가하지 않았다.** 향후 사람 검토/승인과 별도로 연결 검증이 필요하다.

별도 `article45-conditions-review-20261113` 데이터셋을 패키지 내부 workflow/에 Pending으로만 등록했다. 실제 제50조 승인 작업공간에는 가져오지 않았다. 재시작 전/후 승인 조회0행, pending-export/approved.ttl 0트리플이다. 제50조 Approved9/27이력·승인93파일의 바이트는 동일하다.

## 실제 검증

- 최종 C# **304통과 / 실패0 / 건너뜀0**: 일반303(새 합성 연차 유형/계약 검사 포함) + 실제 로컬 후보1. TRX: article45-final-regression-20261113.trx.
- dotNetRDF로 JSON→TTL 완전 일치, 원문·내용 해시·페이지·조건/효과 출처를 확인했다. SPARQL로 기본일수/상한 자료형·근속 가산의 기본휴가 연결·상한 범위·시기 변경/소멸 예외를 검사했다. 구문/관계 검사가 최종 의미 승인을 뜻하지 않는다.
- Python **8통과**: 기존 준비 경계6 + 동적 조항/페이지/기존2쪽 검토 렌더링2.
- 실제 생성된 메모 JavaScript를 DOM 대역으로 실행해14항목·승인false·로컬 JSON을 확인했다. 실제 브라우저 다운로드/HTML 시각 검사는 하지 않았다. 원본 PDF21쪽 이미지는 직접 확인했다.
- CPU Release/GPU 별도 출력 Release 각각 경고0·오류0.
- src/프로젝트 해시를 비교해 운영 변경은 StructuredRuleGraph의 유형 허용 목록1파일뿐임을 확인했다. 청킹/검색/정답·인용 검증/채점·계산/질의 소스와 네 프로젝트 참조는 그대로다.
- 동일 PDF·스냅샷709청크·질문 JSON·기존 제50조 승인 자료를 유지했다. 새 모델 호출이나 Q01–Q15 답변/지연시간 평가는 실행하지 않았다. 미승인 후보를 답변에 섞지 않았다.

## 재검증과 결과

```powershell
$env:TXSEMANTICLAB_ANNUAL_REVIEW_PACKAGE = Join-Path $PWD 'Data/reviews/article45-conditions-20261113'
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter '(TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu)|TestCategory=LocalAnnualLeaveReview'
python tools/render_rdf_review.py --package Data/reviews/article45-conditions-20261113
```

결과는 Data/verification/article45-candidates/20261113/의 final-verification.json, TRX, 원본21쪽 이미지 및 메모 내보내기 대역 기록에 보존했다. 실제 후보/원문/메모는 로컬 Data에만 보관했다. 외부 API·업로드·Git stage/commit/push·RDF 승인은 하지 않았다. sources/도 그대로다.
