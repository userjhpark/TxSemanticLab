# 제50조 합의 해석의 후보 JSON·TTL 반영 — 2026-11-13

9개 Rule의 원문 대조 합의를 후보 v2에 반영했다. RDF 승인은 하지 않았다. 현재 9개 모두 Pending, Approved 0이다. 기존 네 프로젝트와 참조 방향, 운영 소스와 정답/인용 기준, 원본 PDF 및 709청크를 유지했다.

최신 로컬 패키지는 `Data/reviews/article50-conditions-20261113-v2/`다. 기존 패키지/워크플로/확인 메모 61파일은 덮어쓰지 않았다. 같은 RuleId·DatasetId를 새 검토 공간에서 사용하는 패키지 버전 2이며 이전 버전과 동시 승인할 대상이 아니다. 후보 버전과 승인 워크플로 내부 버전은 구분한다.

## 반영 사항

- `candidates.json`: 기존 계약의 요약·출처 형태를 유지하면서 9개 합의 문장을 반영했다.
- `structured-candidates.json` 및 `blueprint.json`: 상세 조건·효과와 `EffectQualifications`를 표현한다.
- `candidate-facts.ttl`: 같은 9개 요약·조건·효과·출처 및 적용 관계를 RDF로 직렬화한다. 원문 인용/오프셋/페이지/내용 해시·스냅샷을 유지한다.
- `schema.ttl`: 회사 사실을 포함하지 않는 효과별 적용 조정 어휘를 추가했다.
- 검토 화면과 `Open-Article50Review.ps1`은 v2를 대상으로 한다. 과거 패키지는 `-Package Data/reviews/article50-conditions-20261113`로 열 수 있다.

제2항은 `DefeasiblePrinciple`로 명시했다. 발생일 포함을 다음 날 개시에도 강제하거나 제2항 전체를 무효화하는 방식으로 만들지 않았다. 두 적용 조정 모두 **발생일 포함 효과만** 대상으로 삼고 연속 사용 원칙을 보존한다.

| 상황 | 후보에 명시한 관계 |
|---|---|
| 결혼 휴가 | 제2항 일반 원칙. 사망 개시 조정 대상에서 제외 |
| 사망 당일 개시 | 발생일 포함 원칙과 연속 사용 원칙 유지 |
| 사망 다음 날 개시 선택 | 발생일 포함만 강제하지 않음. 연속 사용 원칙 유지 |
| 평일 근무 종료 후 사망 발생 | 다음 날 개시 예외에 연결. 발생일 포함만 강제하지 않고 연속 사용 원칙 유지 |

관계마다 일반 원칙/특수 개시 원문을 함께 연결하고, 이를 함께 읽어 확인한 해석이라는 `HumanConfirmedInterpretation` 근거를 표시했다. PDF에 관계 문장이 직접 존재한다고 주장하지 않는다. 결혼으로 범위를 확대하거나 연속 사용 원칙을 제거하는 후보는 검증에서 거부한다.

## 변경 파일과 실제 검증

운영 App.Base/Core/UI나 패키지/프로젝트 참조는 변경하지 않았다. 후보 생성기·검토 렌더러·공통 검토 스키마·로컬 후보 테스트를 보완했다.

- GPU Debug 빌드: 경고 0·오류 0.
- CPU/GPU Release 빌드 각각: 경고 0·오류 0.
- 전체 C# 회귀 **278 통과, 실패/건너뜀 0**. 일반 회귀 + 고정 모델 파일 식별자 검증 + 로컬 후보 검증 3개다. TRX: `tests/TxSemanticLab.Test.Win/TestResults/article50-agreed-v2-20261113.trx`.
- 이후 상세 후보 JSON과 9개 확인 의견의 일치 검증을 보강했고 해당 로컬 후보 **3개 최종 재검증 통과**. TRX: `article50-agreed-v2-final-local-20261113.trx`. 이를 278+3개의 서로 다른 테스트로 합산하지 않는다.
- Python 경계 테스트 **6개 통과**: 승인/버전/인용·출처 손상, 선택 의미 누락, 적용 범위 확대, 원칙 강도 손실, 연속 원칙 제거, 잘못된 개시 트리거를 검사했다.
- JSON/TTL과 9개 합의 요약의 일치, 효과 값/자료형, 정확한 원문 인용 및 적용 관계 출처를 검사했다. JSON으로 TTL을 재생성한 결과가 동일했다.
- 별도 격리 워크플로에 Pending 9개 등록. 승인 TTL 0트리플, 재시작 전후 승인 답변 근거 0건. 운영 저장소는 변경하지 않았다.
- 기존 검토본 61파일, 운영 소스/프로젝트 관련 85파일 및 원본 PDF·질문 JSON 해시 동일성을 확인했다.
- 로컬 검토 메모 내보내기 DOM 대역 검사와 실제 headless 화면/제2항 카드 미리보기를 확인했다. 사용자의 실제 브라우저 다운로드 조작을 검증했다는 뜻은 아니다.

이번 검증은 실제 로컬 PDF 복사본의 해시 및 기존 복원 스냅샷/709청크를 사용했다. PDF를 새로 추출·청킹하지 않았다. 새 모델 추론이나 Q01–Q15 답변/지연시간 재평가는 실행하지 않았다.

## 한계와 유지한 경계

적용 관계는 후보 그래프에 명시하고 SPARQL 조건 조회로 검증했다. 실제 인사 판단·조건 평가·예외 우선순위·날짜 계산 엔진을 운영 답변에 연결한 것은 아니다. RDFS의 분류/속성 전파와 별도로 구분한다. 기존 승인 계약은 요약·출처만 저장하므로 상세 조건·효과까지의 승인 계약은 아직 미구현이다.

Q01–Q05 채점 제외·Q14 미확정과 승인 RDF 부재를 유지했다. 제53·54조 관계, 근무 달력·종료 시각·주말/교대·관계 대상 정의/증빙 등도 임의 확정하지 않았다. 사내 PDF/질문/실제 후보는 로컬 Data에만 보관했다. 업로드/외부 API/공개 커밋, Git stage/commit/push 및 RDF 승인 없이 마쳤다.

## 재검증

```powershell
$env:TXSEMANTICLAB_REVIEW_PACKAGE = Join-Path $PWD 'Data/reviews/article50-conditions-20261113-v2'
$env:TXSEMANTICLAB_REVIEW_WORKSPACE = Join-Path $env:TXSEMANTICLAB_REVIEW_PACKAGE 'workspace'
dotnet build TxSemanticLab.sln -p:TxSemanticLabUseCuda=true --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -p:TxSemanticLabUseCuda=true --no-build --no-restore --filter 'TestCategory=LocalRdfReview'
python -m unittest discover -s tools -p test_prepare_rdf_condition_review.py -v
python tools/render_rdf_review.py --package Data/reviews/article50-conditions-20261113-v2
./tools/Open-Article50Review.ps1 -CheckOnly
```
