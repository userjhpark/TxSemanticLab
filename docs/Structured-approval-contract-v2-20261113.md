# 상세 RDF 승인 계약 v2 — 2026-11-13

상세 조건·효과·적용 관계와 관련 파일 해시를 Rule 검토/승인 계약에 포함했다. 기존 네 프로젝트·참조 방향과 Core의 가벼운 DTO 경계를 유지했다. 실제 제50조는 별도 검증 저장소에서 **Pending 9개·Approved 0개**이며 사내 RDF 승인은 하지 않았다.

## 승인 대상과 다이제스트

새 `StructuredReviewBinding`은 App.Base의 승인 메타데이터다. Rule마다 전체 상세 JSON, 해당 Rule의 결정적 RDF 투영, 스키마 원문, 원문 등록 스냅샷 다이제스트, 참조 Rule 목록과 아래 여섯 파일의 원본 바이트 SHA-256을 저장한다.

| 파일 | 승인에 결합한 내용 |
|---|---|
| candidates.json | 기존 형식의 요약·출처 |
| structured-candidates.json | 상세 조건·효과·적용 관계 |
| candidate-facts.ttl | 상세 JSON과 정확히 일치하는 RDF 후보 |
| schema.ttl | 검토한 스키마 |
| source-snapshot.json | 복원 원문·조항·페이지·청크 전체 스냅샷 |
| source.pdf | 원본 PDF 바이트 |

여섯 파일 해시와 등록 스냅샷 다이제스트를 PackageDigest에 결합하고, Rule 요약/출처 및 저장한 상세 구조까지 포함해 ReviewDigest를 계산한다. ApprovalDigest는 이 검토 다이제스트와 같아야 한다. 정식 검토 내용은 `GetReviewContextAsync`가 반환하는 `Candidate.Structured`의 저장된 상세 구조와 파일 식별자다. HTML은 대조·메모용이며 승인 버튼은 없다.

`blueprint.json`은 후보 작성 입력이다. 이를 수정한 것만으로 승인 대상이 바뀌지는 않으며 상세 후보 JSON/TTL을 재생성하고 새 검토 묶음으로 갱신해야 한다. 화면용 review-package.json과 메모는 공식 여섯 파일과 구분한다. 화면 메모 내보내기에는 화면 자료까지 포함한 일곱 파일 해시를 남기지만 승인 자체를 수행하지 않는다.

## 동작

1. `ImportStructuredCandidatesAsync`는 구조화 계약 v2를 가져온다. 상세 JSON을 C#에서 독립적으로 RDF로 투영하고 제공된 TTL 전체와 트리플 단위로 대조한다. 요약·출처 JSON, 실제 PDF 해시, 등록 원문 스냅샷, 모든 인용·오프셋·페이지·조건·효과·적용 관계도 연결한다. 가져온 상태는 반드시 Pending이다.
2. Rule별 검토/결정 API는 상세 구조까지 포함한 다이제스트를 사용한다. 기존 요약 전용 Edit로 상세 계약을 제거할 수 없다. 상세 JSON이 함께 있는 폴더를 요약 전용 Import로 가져오면 StructuredImportRequired로 거부한다.
3. 조회/검토 진입 시 여섯 파일과 현재 등록 스냅샷을 확인한다. 내용·공백·파일 위치/삭제 등으로 바이트 해시 확인이 실패하거나 등록 스냅샷이 바뀌면 NeedsRevision으로 전환하고 ReviewDigest/ApprovalDigest를 비우며 새 이력을 남긴다. 과거 승인 파일/세대는 이력으로 보존한다.
4. 동일 파일을 복원해도 승인이 자동 복구되지 않는다. 최신 세대를 확인한 뒤 `RefreshStructuredPackageAsync`로 동일 Rule 집합을 갱신하면 Pending이 되며 새 검토가 필요하다. 이전 세대의 근거 탐색은 StaleEvidence로 거부한다.
5. 승인된 상세 구조는 조건·효과·적용 관계 및 스키마와 함께 approved.ttl/ontology.ttl에 포함된다. 원래 후보의 Pending 표시는 게시본에서 승인 상태 표시로 바뀌고, 핵심 Rule과 상세 노드는 structuredRule 및 reviewPackageDigest로 연결한다. 저장된 상태에서 예상 RDF/스키마를 재생성해 커밋 무결성도 검사한다.

## 미승인 참조와 버전 범위

Rule 단위 검토/승인은 유지한다. 단, 상세 Rule이 참조하는 다른 Rule까지 같은 PackageDigest의 현재 승인 상태여야 조회용 RDF에 공개한다. 참조가 미승인/구버전이면 해당 구조의 공개를 보류한다. 제50조 v2는 원칙·일수·신청·예외 참조가 서로 연결되어 있으므로 일부 Rule만 승인한 상태에서 불완전한 해석을 답변에 노출하지 않는다. ApprovalCoverage와 PublicationCoverage를 따로 기록한다.

여섯 파일 해시는 묶음 전체를 대상으로 하므로 한 파일 변경은 그 묶음에 연결된 모든 Rule의 재검토를 요구한다. 변경된 Rule 하나만 최소 무효화하는 기능으로 표현하지 않는다.

기존 요약·출처 전용 자료와 이력은 호환되며 상세 승인으로 자동 승격하지 않는다. 기존 컨테이너 형식에 선택적 Structured 계약을 넣어 과거 이력 해시를 보존했다. 새 상세 입력의 SchemaVersion/Structured.ContractVersion은 2다. 기존 동일 Rule ID를 새 가져오기로 덮어쓰지 않는다. 이 작업의 실제 제50조 검증은 별도의 새 저장소를 사용했다.

## 실제 결과

- 최종 전체 C# **291 통과, 실패/건너뜀 0**. 기존 278개 범위에 합성 승인 계약 12개와 실제 사내 Pending 계약 1개를 추가했다. TRX: `tests/TxSemanticLab.Test.Win/TestResults/structured-contract-final-all-20261113.trx`.
- 합성 성공 경로에서 상세 RDF/스키마 게시·재시작·참조 미승인 제외를 검증했다. 여섯 파일 각각 변경, 파일 복원 후 자동 승인 복구 금지, 검토 도중 변경/오래된 다이제스트, 등록 스냅샷 변경, JSON/TTL 불일치, 스키마에 사실 혼입, 효과 변경 후 다이제스트 변경, 구세대 근거 제외, 요약 계약으로의 잘못된 가져오기를 검사했다.
- Python 후보 준비 경계 **6개 통과**. 새 승인 성공 테스트는 모두 공개 합성 자료로만 수행했다.
- 실제 제50조: 여섯 원본 파일 변경 없이 상세 페이로드를 별도 `Data/verification/structured-approval-contract/20261113/article50/`에 저장했다. Pending 9·Approved 0·승인 TTL 0트리플·재시작 전후 승인 근거 0건. BeginReview/Approve를 실제 자료에 호출하지 않았다.
- GPU Debug 빌드와 CPU Release 빌드: 경고 0·오류 0.
- 기본 GPU Release 출력은 실행 중인 TxSemanticLab.App.Win(PID 1092)이 App.Base.dll을 잠가 복사 단계에서 실패했다(재시도 경고 10·오류 2). 프로그램을 종료하지 않고 `-p:OutputPath=bin/contract-verification/Release/`로 우회한 최종 GPU Release 빌드는 경고 0·오류 0으로 통과했다. 실행 중인 앱에는 새 DLL을 교체하지 않았다.
- 기존 Core/UI 및 프로젝트 관련 29파일, PDF/709청크·질문/정답 세트와 여섯 실제 후보 파일 해시를 보존했다. Q01–Q05 제외·Q14 미확정과 정답·인용 검증 기준은 그대로다.

## API 사용 경계

```csharp
// Local package import only; this does not approve anything.
var state = await workflow.ImportStructuredCandidatesAsync(datasetId, packageDirectory, actor, reason);
var context = await workflow.GetReviewContextAsync(datasetId, ruleId);
var fullContract = context.Candidate.Structured;
// After an edit: reload current state, then replace the reviewed package as Pending.
var latest = await workflow.GetStateAsync(datasetId);
var pending = await workflow.RefreshStructuredPackageAsync(datasetId, latest.GenerationId, newPackageDirectory, actor, reason);
```

새 계약은 검토/승인/저장/게시 무결성을 확장했다. 조건 판단·예외 우선순위·연차/달력 계산 엔진이나 LLM의 의미 추론을 새로 구현한 것은 아니다. 일반 RDF 답변은 기존 요약·출처 조회를 유지한다. 스키마는 현재 로컬 RDFS 검토 어휘를 지원하며 외부 URI를 가져오지 않는다. 실제 모델 추론·Q01–Q15 답변/지연시간 재평가는 실행하지 않았다. 사내 자료 외부 전송·공개 커밋·Git stage/commit/push는 하지 않았다.

## 재검증

```powershell
dotnet build TxSemanticLab.sln -p:TxSemanticLabUseCuda=true --no-restore
$env:TXSEMANTICLAB_REVIEW_PACKAGE = Join-Path $PWD 'Data/reviews/article50-conditions-20261113-v2'
$env:TXSEMANTICLAB_REVIEW_WORKSPACE = Join-Path $env:TXSEMANTICLAB_REVIEW_PACKAGE 'workspace'
$env:TXSEMANTICLAB_STRUCTURED_APPROVAL_PROOF = Join-Path $PWD 'Data/verification/structured-approval-contract/20261113/article50'
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -p:TxSemanticLabUseCuda=true --no-build --no-restore --filter 'FullyQualifiedName~StructuredApprovalContractTests|TestCategory=LocalStructuredApproval'
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true -p:OutputPath=bin/contract-verification/Release/ --no-restore
```
