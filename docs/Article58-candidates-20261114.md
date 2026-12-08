# 제58조 육아휴직 RDF 후보 준비 — 2026-11-14

**같은 승인 계약v2로15개 Rule의 미승인 후보를 준비했다. Pending15 / Approved0이며 RDF 승인은 수행하지 않았다.**

검토 화면: Data/reviews/article58-conditions-20261114/index.html. 실행: tools/Open-Article58Review.ps1. 원문과 구조화 조건·효과·관계·확인할 사항을 Rule별로 나란히 보고 로컬 검토 메모를 저장할 수 있다. 원문 세부 내용은 로컬 Data에만 보관했다.

## 검토 범위

- 대상3: 임신 중 모성 보호 / 자녀 나이 / 자녀 학년. 양육 대상의 대안 관계와 입양자녀를 보존한다.
- 신청 허용 의무의 예외1: 개시예정일 전날까지의 계속근로 기간.
- 기본 기간·근속기간2.
- 연장 대상3과 분할 사용1.
- 불이익 금지·휴직 중 해고 금지·사업 계속 불가 단서3.
- 종료 후 복귀1, 급여 신청 증빙 등 협조1.

신청 절차와 제출기한은 제59조에 있어 관련 원문으로만 분리했다. 제59조 Rule 작성·승인은 이번 범위에 넣지 않았다. 제60조는 다른 제도이므로 그 대상 기준을 제58조에 가져오지 않는다.

## 남은 확인

15개 모두 사용자 원문 대조 대기다. 특히 분할 사용 문장의 적용 범위, 사업 계속 불가 단서의 범위, 연장 대상의 구체 정의·증빙·사용 순서는 별도 확인이 필요하다. 미확정 관계를 자동 추론/판정으로 확정하지 않았다. 사업 계속 불가 단서는 직전 해고 금지에 잠정 연결하고, 분할 사용의 AppliesTo는 비워 두었다. 임신 보호 신청에 구체적으로 어떤 절차·서류가 필요한지도 제59조를 포함해 후속 확인할 사항이다.

RDFS 클래스 ParentalLeaveRule만 기존 후보 유형에 추가했다. 조건/효과/원문/관계/검토 사항은 기존 상세 JSON 필드로 보존하며 계약v2 구조를 바꾸지 않았다. 기간은 역할을 명시한 Effect.Window 문자열로 보존했으며 범용 기간 계산·OWL 추론을 구현한 것은 아니다. 승인 전 조회에 새 유형을 연결하는 운영 선택 로직도 추가하지 않았다.

## 실제 검증

- 원본 PDF 물리25쪽을 Poppler로 렌더링해 화면과 기존 추출문을 대조했다. 제58조의 항·숫자·단서·연결 문장을 확인했다. 새로운 OCR·폰트 복구·재청킹은 하지 않았다.
- 일반/합성 회귀329개 통과/실패0/건너뜀0. 새 유형은 같은 여섯 파일 계약·필수 스키마 클래스·Pending 격리를 따르는지 합성 테스트를 추가했다.
- 실제 PDF 패키지 검증1개 통과. JSON→TTL 일치, 스키마, 원본 PDF·스냅샷·각 인용/조항/25쪽·해시,15개 가져오기 이력과 승인 없음, 관련 관계 SPARQL을 검사했다.
- 실제 검증 패키지에서 승인 조회 재시작 전후0행, 내보낸 승인 TTL0트리플. 운영 제45·50조에는 새 후보를 가져오거나 승인하지 않았다.
- 준비/검토 화면 도구 Python11개 통과. 실제 생성 HTML도15개 카드·각 Rule 앵커·원본 페이지 이미지를 검사했다. 실제 브라우저의 배치·메모 다운로드는 이번에 재조작하지 않았다.
- 전체CPU Debug·CPU Release·GPU 별도 Release 빌드 경고0/오류0. GPU 추론을 실행했다는 뜻은 아니다.
- 기존314개 동결 파일 중 운영 StructuredRuleGraph.cs/StructuredReviewContract.cs만 허용한 유형·스키마 확인을 위해 변경했다. 나머지312개는 동일 해시다. 네 프로젝트 참조, PDF 청킹·질문 선택·정답/채점/인용·기존 승인·옛 검토 자료는 유지했다.

새 Q01–Q15·실제 LLM 평가는 수행하지 않았다. 후보는 답변에서 제외되므로 모델 품질이나 정답률 개선을 주장하지 않는다. Q14 미확정, Q01–Q05 채점 제외도 그대로다. 사내 자료는 로컬에서만 사용했고 외부 API·업로드·Git stage/commit/push는 하지 않았다.

## 재현

```powershell
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu' --logger 'trx;LogFileName=article58-candidates-regression-20261114.trx'
$env:TXSEMANTICLAB_PARENTAL_REVIEW_PACKAGE=Join-Path $PWD 'Data/reviews/article58-conditions-20261114'
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory=LocalParentalLeaveReview' --logger 'trx;LogFileName=article58-local-candidates-20261114.trx'
python tools/render_rdf_review.py --package Data/reviews/article58-conditions-20261114
./tools/Open-Article58Review.ps1 -CheckOnly
./tools/Open-Article58Review.ps1
```

Data/reviews/article58-conditions-20261114/README.md에15개 Rule 목록과 상세 검토 사항이 있다. 같은 경로의 verification.json/structured-verification.json/applicability-verification.json은 실제 로컬 검사 결과다. Data/verification/article58-candidates/20261114/에 전후 해시·계약 여섯 파일 해시·실제 TRX와 원본25쪽 대조 이미지를 보존했다. 후보를 수정하면 같은 계약으로 다시 검증하고 사용자 원문 대조를 받아야 하며, 이번에는 원문 대조 의견이나 승인을 대신 기록하지 않았다.
