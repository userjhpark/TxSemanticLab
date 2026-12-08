# 6단계 — RDF Rule 검토·승인·반려·이력

2026-11-10, Windows x64 / .NET SDK 10.0.403에서 실제 검증했습니다.
네 프로젝트의 TFM·직접 참조 방향과 기존 `IRdfQueryService`를 유지했습니다.
패키지는 추가하지 않았고 Core는 UI/AI/RDF 라이브러리를 참조하지 않습니다.

## 구현 범위와 API

- `RdfRuleDraft` / `RdfRuleSource`: 불변 후보와 원문 등록본 바인딩 모델.
- `RdfApprovalWorkflow`: JSON 가져오기, Rule 단위 검토 시작·승인·반려·수정 요청·수정·승인 철회.
- `GetReviewContextAsync`: 후보 지문·버전, 현재 원문 청크와 상위 항/조 문맥, 추출 경고 제공.
- `GetHistoryAsync`: 검토자·사유·시각·이전/이후 후보와 상태를 보존한 Rule별 이력 조회.
- `ApprovedRdfQueryService`: 현재 유효한 승인 Rule만 SPARQL 템플릿으로 조회.
- `ExportApprovedAsync`: 승인 TTL·온톨로지·상태·해시 메타데이터를 새 로컬 폴더로 내보내기.

기본 DI의 `RdfWorkflow`와 `RdfQuery`가 일반 승인 경로입니다.
앞 단계의 `RdfDatasets` / `RdfDiagnostics`는 명시적인 개발·진단 경로로 남겼으며,
여기에 TTL을 가져오거나 TTL에 Approved를 쓰는 것으로 일반 조회의 승인을 얻을 수 없습니다.
미승인 데이터셋으로 자동 대체하는 경로도 없습니다.

LLM 후보 생성, 모델 설치·실행, 승인 UI와 메인 UI Rev.5는 구현하지 않았습니다.
현재 Rule 내용은 앞 단계의 최소 계약인 **summary와 출처**입니다.
조건·기간·예외를 기계적으로 검증하는 완성된 인사 규정 모델은 아직 아닙니다.

## 후보 JSON

다음은 형식 예시입니다. 출처 값은 실제 현재 등록본의 값으로 채워야 가져올 수 있습니다.
속성 이름은 아래와 같은 대소문자를 사용합니다.

```json
{
  "SchemaVersion": 1,
  "Rules": [
    {
      "RuleId": "synthetic-rule-a",
      "Summary": "가상 규칙의 검토할 내용",
      "Sources": [
        {
          "DocumentId": "registered-document-id",
          "SnapshotId": "registered-snapshot-id",
          "Revision": "Rev.1",
          "ProvisionId": "registered-provision-id",
          "FileName": "synthetic.pdf",
          "PageStart": 1,
          "PageEnd": 1,
          "FileSha256": "registered-file-sha256",
          "ContentHash": "registered-content-hash"
        }
      ]
    }
  ]
}
```

상태·승인 지문·검토자를 후보 JSON으로 입력하지 못하도록 알 수 없는 속성을 거부합니다.
배치 내 중복 RuleId, 이미 존재하는 RuleId, 잘못된 출처를 거부하며 일부 Rule만 가져오지 않습니다.
기존 Rule 수정은 버전을 지정한 `EditAsync`로 수행합니다.
RuleId는 256자, summary는 16,000자, 출처는 32개 이내이며 동일 문서/조항의 중복 출처는 거부합니다.

## 상태와 검토 동작

| 동작 | 전제 | 결과 |
|---|---|---|
| 가져오기 | 새 RuleId, 현재 출처에 유효한 JSON | Pending |
| 검토 시작 | Pending / Rejected / NeedsRevision, 유효한 출처 | InReview + 검토 지문 |
| 승인 | InReview, 현재 버전·검토 지문 일치, 출처 재검사 통과 | Approved + 승인 지문 |
| 반려 | InReview, 버전·지문 일치 | Rejected |
| 수정 요청 | InReview, 버전·지문 일치 | NeedsRevision |
| 수정 | 기존 RuleId와 버전 일치, 새 내용·출처 유효 | Pending, 기존 승인 제거 |
| 명시적 승인 철회 | Approved, 버전 일치 | NeedsRevision, 기존 승인 제거 |
| 원문 재검사 | 등록본·페이지·해시 불일치 또는 원문 사용 불가 | NeedsRevision + 출처 갱신 필요 |

검토 지문은 정확한 후보 내용과 출처 전체에 대한 SHA-256입니다.
이전 버전으로 결정하면 `VersionConflict`, 다른 내용 지문으로 결정하면 `ReviewMismatch` 오류입니다.
수정 시 승인 지문은 지워집니다. 같은 조항의 여러 후보도 RuleId별로 각각 검토·승인합니다.
출처 갱신이 필요한 NeedsRevision은 먼저 새 출처로 수정해야 검토를 다시 시작할 수 있습니다.

후보·상태·조회 API를 사용할 때 원문 등록 정보를 다시 확인합니다.
문서 등록 버전이 바뀌면 그 문서에 연결된 후보를 보수적으로 모두 재검토 대상으로 처리합니다.
다른 문서에 연결된 유효한 승인 Rule은 계속 조회됩니다.
이는 배경 파일 감시가 아니며 외부 원본 변경은 먼저 PDF 등록 API에 반영해야 합니다.
원문 버전이 복구되어도 이전 승인을 자동 복원하지 않습니다.

데이터셋 상태는 후보 집합에 대해 NotBuilt / Draft / Partial / Ready / Outdated로 계산합니다.
Ready는 후보 집합 전체의 승인 상태이며 PDF 전체의 RDF 구축 완료나 사실 정확도를 의미하지 않습니다.
무결성·입출력 실패는 별도 오류로 보고합니다.

## 승인 TTL과 이력의 일관성

기본 저장 위치:

```text
%LOCALAPPDATA%/TxSemanticLab/Data/RDF/Workflow/<SHA-256 of DatasetId>/
  current.json
  versions/<generation-id>/
    state.json          # 후보, 상태, 검토/승인 지문, 전체 이력
    ontology.ttl
    approved.ttl        # 현재 Approved인 Rule만 포함
    manifest.json       # 상태·온톨로지·TTL 바이트 해시
```

새 버전의 상태·TTL·이력을 모두 기록한 뒤 포인터 하나를 교체합니다.
파일 잠금으로 같은 데이터셋의 작업 충돌을 막고, 다른 작업이 사용 중이면 WorkflowBusy로 보고합니다.
실패 시 부분 승인 상태와 이전 TTL을 섞지 않습니다.
원문 재검사에 의한 무효화는 독립 커밋으로 먼저 기록될 수 있으며,
그 뒤 사용자의 수정/결정이 실패하더라도 이미 감지된 구버전 승인을 되살리지 않습니다.

이력은 이전/이후 후보 전체, 상태, 버전, 검토자, 사유, UTC 시각과 이전 이벤트 해시를 보관합니다.
재개방 시 이벤트 해시 연결을 검증하고 이력을 재생한 결과가 현재 후보 상태와 같은지 확인합니다.
승인 지문·현재 상태로 재구성한 그래프와 저장된 승인 TTL도 비교합니다.
이전 커밋과 승인 철회 전 TTL은 수정하지 않고 남깁니다.
커밋 실패 후 미참조 버전이 남을 수 있으며 자동 정리·백업·수동 복구 도구는 없습니다.

일반 `RdfQuery`는 조회 전에 원문을 재검사하고 무효화한 Rule을 현재 승인 TTL에서 제외합니다.
이 갱신이 실패하면 `WorkflowCommitFailed`로 중단하며 구버전 사실을 반환하지 않습니다.
빈 결과의 이유는 `GetStateAsync`의 상태·후보 이력으로 확인할 수 있습니다.
조회 결과에는 승인 커밋 버전, RuleId, 원본 PDF 출처, 현재 후보 대비 승인 범위와 추출 경고가 포함됩니다.

내보낸 TTL은 승인 상태를 수입하는 수단이 아닙니다.
일반 조회는 워크플로의 커밋·이력을 기준으로 하며, 외부 TTL의 승인 표시를 신뢰하지 않습니다.
내보내기 중 실패하면 새 내보내기 폴더 일부가 남을 수 있습니다.

## 실제 빌드·테스트

```powershell
dotnet build TxSemanticLab.sln --configuration Release --no-restore
$env:TXSEMANTICLAB_PDF_PATH = (Resolve-Path $pdf).Path
$env:TXSEMANTICLAB_PDF_REFERENCE = (Resolve-Path Data/verification/reference.json).Path
$env:TXSEMANTICLAB_SEARCH_CASES = (Resolve-Path Data/verification/search-cases.json).Path
dotnet test TxSemanticLab.sln --configuration Release --no-build --no-restore --logger 'trx;LogFileName=stage06.trx'
```

- 최종 Release 빌드: **경고 0개 / 오류 0개**.
- 전체 테스트: **89개 실행·통과 / 실패 0개 / 건너뜀 0개**.
  기존 70개 + 승인 워크플로 합성/계약 18개 + 로컬 통합 1개입니다.
- 같은 조항 내 Rule별 승인, 부모 항/조 문맥, 미검토·검토 중·반려·재검토 후보 제외,
  재개방, 수정 후 승인 철회/재검토, 오래된 버전·지문 거부, JSON 자기 승인 거부,
  입력 배치 원자성, 다른 문서 영향 분리, 원문 버전 변경, 취소,
  상태·TTL·이력 변조, 승인 커밋 실패와 재검토 커밋 실패 시 구버전 조회 중단을 검사했습니다.
- 결과: `tests/TxSemanticLab.Test.Win/TestResults/stage06.trx`.
- 로컬 통합 결과: `Data/verification/approval-stage06/validation.json`.

사내 PDF에서는 실제 규정 사실의 승인과 구분하기 위해 **조항 참조 메타데이터와 모의 검토자**를 사용했습니다.
검증 데이터는 독립된 실행 폴더에 생성했고 검토자·사유에도 실제 회사 승인이 아니라는 점을 기록했습니다.

| 시점 | 후보 상태 / 일반 조회 |
|---|---|
| JSON 참조 후보 3개 가져오기 | 모두 Pending / 0개 |
| 제50조 참조만 승인 | Approved 1개 / 해당 참조만 1개 |
| 제45조 참조 반려, 제58조 미검토 | Approved / Rejected / Pending / 조회는 여전히 1개 |
| 등록 버전 모의 변경 | NeedsRevision 3개, Outdated / 0개 |
| 저장소 재개방 | 구버전 제외 유지, 이전 승인 TTL 보존 |

제50조 참조의 물리 페이지 22–23쪽과 원본 출처를 확인했습니다.
초기 가져오기 3건, 검토/결정 4건, 원문 무효화 3건으로 총 10개 이벤트가 보존됐습니다.
실제 새 개정 PDF가 제공된 것은 아니므로 버전 변경은 같은 PDF의 등록 메타데이터로 모의했습니다.
PDF와 사내 후보·TTL은 로컬에서만 사용했으며 원본 SHA-256과 읽기 전용 상태를 유지했습니다.
후보·이력·TTL·상세 검증 결과는 Git 제외 `Data/`에 보관했고 공개 저장소나 외부 서비스로 보내지 않았습니다.

## 한계

- 승인·검토는 호출자가 명시한 검토자 식별자와 사유, 버전·지문에 기반한 로컬 기록입니다.
  인증·권한 관리·전자서명·실제 사람이 내용을 읽었는지의 증명은 없습니다.
  체크섬과 해시 연결은 손상/불일치 검사이며 로컬 파일 전체를 조작할 권한을 가진 사람에 대한 보안 감사 원장은 아닙니다.
- 승인 API는 원문 연결과 데이터 구조를 검사하지만 규정 사실의 정확성, 법률 해석,
  조건·예외의 의미를 자동 검증하지 않습니다. PDF 한글 추출 오류와 OCR 부재도 남아 있습니다.
- 등록 버전 변경 시 해당 문서 연결 후보를 보수적으로 모두 무효화하며 변경 조항만 골라 승인을 유지하지 않습니다.
  여러 문서의 동시 변경과 결정 사이의 분산 원자성은 보장하지 않습니다.
- 파일 기반 전체 상태/이력 재기록·검증 방식이며 대규모 이력 성능과 동시 부하 시험은 하지 않았습니다.
  원문 재검사로 상태를 변경할 수 있어 조회 시에도 워크플로 저장소의 쓰기 권한이 필요합니다.
- 후보 자동 생성·조건/기간의 확장 RDF 모델·승인 UI·통합 답변·모델 실행은 없습니다.
  **7단계 로컬 LLM 기능에는 진입하지 않았습니다.**
