# 5단계 — RDF 온톨로지·저장·SPARQL 검증

2026-11-10, Windows x64 / .NET SDK 10.0.403에서 실행했습니다.
4개 프로젝트, 대상 프레임워크, 직접 참조 방향을 유지했습니다.
Core에는 dotNetRDF/UI/AI 종속성을 추가하지 않았습니다.

## 구현 범위

- App.Base에 `dotNetRdf.Core` 3.5.2를 추가했습니다.
  복원에서 확인된 AngleSharp 간접 의존성 경고는 1.10.1을 명시해 해결했습니다.
- `RdfVocabulary`: `urn:txsemanticlab:knowledge:v1:`의 최소 연구용 RDF(S) 어휘입니다.
  Rule/SourceReference 클래스와 12개 속성을 선언합니다. 완전한 인사 규정 온톨로지가 아닙니다.
- `LocalRdfDatasetStore`: 별도 온톨로지·사실 TTL을 로컬 바이트로 읽고 파싱·출처 검증 후 버전 저장합니다.
  `GetInfoAsync`는 다시 로딩·검증하고, `ExportAsync`는 dotNetRDF Turtle writer로 새 파일을 만듭니다.
- `DiagnosticRdfQueryService`: 기존 `IRdfQueryService`를 구현합니다.
  명시적인 `ApplicationServices.RdfDiagnostics` API로만 제공합니다.
- 조회 시 `TripleStore`에 온톨로지와 사실을 **서로 다른 이름 있는 그래프**로 넣고,
  `InMemoryDataset`과 `LeviathanQueryProcessor`로 사실 그래프를 명시하여 SELECT를 실행합니다.
- PDF 근거 모델의 기존 생성자와 기존 검색·RDF 조회 계약은 유지했습니다.
  `Evidence.RdfSource`를 추가하여 PDF와 RDF/온톨로지 출처를 함께 전달합니다.

이 단계의 데이터는 모두 **DiagnosticsOnly**입니다.
TTL의 `Approved` 같은 임의 표시를 승인 증명으로 신뢰하지 않습니다.
후보 생성·사람 검토·승인/반려·승인 이력·승인 TTL 반영은 구현하지 않았고,
검증용 결과를 승인된 사실의 답변 경로에 연결하지 않았습니다.

## TTL 계약

최소 어휘는 `RdfVocabulary.OntologyTurtle`에 일반 소스로 보관하며,
`WriteOntologyAsync`로 새 로컬 TTL 파일을 만들 수 있습니다.
온톨로지의 필수 클래스와 `source`의 domain/range를 부분 검사합니다.
나머지 필수 값은 아래의 프로그램 계약으로 검사합니다. 범용 SHACL/OWL 검증은 수행하지 않습니다.

| 주체 | 필수 속성 |
|---|---|
| URI인 `lab:Rule` | `ruleId`, `summary`, 하나 이상의 `source` |
| URI인 `lab:SourceReference` | `documentId`, `snapshotId`, `revision`, `provisionId`, `pdfFileName`, `fileSha256`, `contentHash`, `pageStart`, `pageEnd` |

`lab:`은 `urn:txsemanticlab:knowledge:v1:`입니다.
식별자와 해시는 xsd:string, 페이지는 양의 xsd:integer/xsd:int 리터럴을 사용합니다.
`summary`는 문자열 또는 언어 태그 문자열입니다. 단일 값 속성의 누락·복수 값은 오류입니다.
RuleId는 데이터셋 내 유일해야 합니다. 한 Rule이 여러 문서/조항을 가리키는 것은 허용합니다.
이전 단계의 추출 해시는 정규화한 **추출 텍스트**의 해시이며 원문 전사의 정확성을 보증하지 않습니다.

출처 검증은 파일명만 맞추지 않습니다. 문서 ID로 현재 등록 스냅샷을 조회하여 다음을 확인합니다.

1. 스냅샷 ID·개정·원본 PDF SHA-256 일치.
2. ProvisionId 존재와 해당 청크의 페이지 범위·내용 해시 일치.
3. 원본 파일명 일치.

등록본이 바뀌면 저장된 RDF를 조용히 새 버전에 연결하지 않고 `StaleSource` 오류로 거부합니다.
그 과정에서 TTL이나 승인 상태를 수정하지 않습니다. 형식적으로 유효한 TTL이라도
출처가 없거나 잘못되면 가져오기를 실패시킵니다.

## SPARQL 템플릿

| TemplateId | 정확히 필요한 슬롯 |
|---|---|
| `rules-by-document-v1` | datasetId, documentId |
| `rules-by-provision-v1` | datasetId, documentId, provisionId |
| `rules-by-id-v1` | datasetId, ruleId |

호출자가 임의 SPARQL을 전달하지 않습니다. 슬롯은 `SparqlParameterizedString`의 리터럴로 넣습니다.
따옴표·줄바꿈·한글을 포함한 값과 SPARQL 삽입처럼 보이는 값도 문자열 데이터로 처리하는 것을 검증했습니다.
알 수 없는 템플릿, 누락/추가 슬롯, 1,024자를 넘는 값은 오류입니다.

조회 결과는 Rule-Source 쌍별로 하나씩 반환하며 `R01`부터 번호를 붙입니다.
`Content`는 TTL의 summary이며 PDF 전체 조항을 RDF 사실로 둔갑시키거나 요약의 사실성을 검증하지 않습니다.
`Source`에는 원본 문서·개정·조항·파일명·페이지가,
`RdfSource`에는 DatasetId·DatasetVersionId·RuleId·Rule URI·사실/온톨로지 파일명이 들어갑니다.
검증 전용·추론 미수행·PDF 추출 경고는 일반 반환 근거의 `Warnings`에도 포함됩니다.
101번째 결과를 감지하면 `TooManyResults` 오류를 반환하여 100건 초과를 조용히 자르지 않습니다.

온톨로지의 Rule 같은 사실 모양 트리플이 사실 그래프로 섞이지 않는 것도 검사했습니다.
RDFS 하위 클래스 선언만으로 Rule 타입이 추론되지는 않습니다.
이는 **명시적 RDF 트리플 조회**이며 RDF(S)/OWL 함의 계산, 법률 의미 검증과 다릅니다.

## 로컬 저장·오류 처리

기본 위치는 `%LOCALAPPDATA%\TxSemanticLab\Data\RDF`입니다.
`CreateDefault(..., rdfDataPath: ...)`로 다른 로컬 위치를 지정할 수 있습니다.

```text
<rdfDataPath>/<SHA-256 of DatasetId>/
  current.json
  versions/<version-id>/
    ontology.ttl
    facts.ttl
    manifest.json
```

두 TTL의 원래 바이트·SHA-256·원래 파일명·트리플 수·직전 버전 ID를 저장합니다.
파싱과 출처 검사 완료 후 새 버전을 쓰고 현재 포인터를 교체합니다.
잘못된 TTL·출처 오류·취소·포인터 교체 실패 시 기존 정상 데이터셋을 유지합니다.
조회 시 TTL 바이트 해시와 트리플 수, 출처를 다시 검사합니다.
과거 버전 파일은 남지만 과거 버전을 지정하는 조회 API와 자동 정리는 구현하지 않았습니다.
커밋에 실패한 미참조 버전 폴더가 남을 수 있습니다.

오류는 `RdfDataException`의 Code/FileRole/Line/Position으로 전달합니다.
구문 오류의 행·열은 파서가 제공할 때 포함합니다. UI용 메시지에는 TTL 본문을 넣지 않습니다.
`InvalidTurtle`, `InvalidOntology`, `InvalidShape`, `InvalidLiteral`, `MissingSource`,
`UnknownDocument`, `UnknownProvision`, `StaleSource`, `SourceMismatch`, `DatasetIntegrityFailed`,
`UnknownTemplate`, `InvalidSlots` 등을 구분합니다. 실패를 빈 조회 결과로 숨기지 않습니다.

HTTP/UNC 입력 경로와 UNC 저장 루트는 거부하며 로컬 TTL만 지원합니다.
IRI는 식별자로만 읽고 `owl:imports`를 따라가거나 외부 URI를 자동 로드하지 않습니다.
질의에 SERVICE·원격 FROM·갱신 구문을 생성하는 템플릿은 없습니다.
내보내기는 새 로컬 폴더를 요구합니다. 실패 시 부분 내보내기 폴더가 남을 수 있습니다.

## 실제 빌드·테스트

```powershell
dotnet restore TxSemanticLab.sln
dotnet build TxSemanticLab.sln --configuration Release --no-restore

# 세 경로 준비는 README의 로컬 검증 절차 참조
$env:TXSEMANTICLAB_PDF_PATH = (Resolve-Path $pdf).Path
$env:TXSEMANTICLAB_PDF_REFERENCE = (Resolve-Path Data/verification/reference.json).Path
$env:TXSEMANTICLAB_SEARCH_CASES = (Resolve-Path Data/verification/search-cases.json).Path
dotnet test TxSemanticLab.sln --configuration Release --no-build --no-restore --logger 'trx;LogFileName=stage05.trx'
```

- 최종 Release 빌드: **경고 0개 / 오류 0개**.
- 전체: **70개 실행·통과 / 실패 0개 / 건너뜀 0개**.
  기존 50개 + RDF 합성/계약 19개 + 로컬 PDF/RDF 통합 1개입니다.
- 합성 데이터로 세 템플릿, 저장소 재개방, Turtle writer 내보내기/재로딩,
  여러 문서 출처, 구문 오류의 역할/위치, 잘못된 타입·중복/누락 속성·조항·페이지·버전·해시,
  입력 삽입 방지, 두 이름 있는 그래프의 분리, 추론/외부 import 미수행,
  기존 데이터셋 보존, 취소, 저장 파일 변조와 결과 상한을 검사했습니다.
- 출력: `tests/TxSemanticLab.Test.Win/TestResults/stage05.trx`.

사내 PDF에서는 **규정 내용의 사실 RDF가 아닌 조항 참조 메타데이터만** 로컬 생성했습니다.
제50조 → 제45조 → 제58조 참조 3개, 출처 3개, 온톨로지 40트리플·사실 파일 42트리플을 로딩했습니다.
실제 조회의 페이지는 다음과 같으며 앞 단계의 독립 페이지 기준과 일치했습니다.

| 조항 참조 | 물리 PDF 페이지 |
|---|---|
| 제45조 | 21 |
| 제50조 | 22–23 |
| 제58조 | 25 |

내보내기 후 다시 가져온 그래프도 동일한 트리플 수와 조회 연결을 유지했습니다.
잘못된 로컬 사실 TTL은 `InvalidTurtle`, facts, 2행 26열로 보고됐고 기존 정상 버전은 유지됐습니다.
보고서: `Data/verification/rdf-stage05/validation.json`.
검증용 TTL·원본 사본·상세 출처는 Git 제외 `Data/` 아래에만 생성했습니다.
PDF·추출 본문·사내 TTL을 외부로 전송하지 않았고 원본의 SHA-256과 읽기 전용 상태를 유지했습니다.

## 남은 한계

- TTL 구문·출처·고정 계약 통과는 규정 사실의 정확성이나 승인 완료를 의미하지 않습니다.
  실제 휴가 자격·조건·기간·예외를 RDF로 구축하거나 사실로 검증하지 않았습니다.
- RDF(S) 최소 어휘와 프로그램 계약만 검사하며 SHACL, OWL 추론기, 모순 탐지,
  전체 온톨로지의 의미 검증은 없습니다. 임의 어휘의 범용 TTL을 조회하는 API도 아닙니다.
- PDF의 한글 문자 치환·OCR 부재는 해결하지 않았으며 관련 경고를 유지합니다.
- 로컬 그래프를 조회마다 재구성합니다. 대규모 그래프 성능·동시 문서 변경의 원자적 일관성·배포 환경은 미검증입니다.
- 취소는 단계 경계에서 확인하며 동기 TTL 파싱을 즉시 중단하지는 않습니다.
  SPARQL에는 5초 실행 제한을 설정했지만 별도 부하/시간 초과 시나리오는 시험하지 않았습니다.
- 승인/반려·후보 상태 전이·승인 이력·승인 사실 조회·자동 LLM 변환·RDF UI는 구현하지 않았습니다.
  **6단계 승인 워크플로에는 진입하지 않았습니다.**

API 근거: [dotNetRDF 3.5.2](https://www.nuget.org/packages/dotNetRdf.Core/3.5.2),
[Turtle 파싱](https://dotnetrdf.org/docs/latest/user_guide/reading_rdf.html),
[매개변수화한 SPARQL과 조회](https://dotnetrdf.org/docs/latest/user_guide/querying_with_sparql.html).
