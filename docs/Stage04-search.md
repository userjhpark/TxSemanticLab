# 4단계 — 동일 청크의 PDF 검색 비교

2026-11-10, Windows x64 / .NET SDK 10.0.403에서 실제 실행했습니다.
4개 프로젝트와 TFM·직접 참조 방향을 유지했습니다. RDF·SPARQL·LLM·메인 UI는 구현하지 않았습니다.

## 구현과 비교 조건

- 기존 `IDocumentSearchService` 서명을 유지한 SQLite/Lucene 구현과 설정 선택기를 추가했습니다.
- 등록 스냅샷의 **709개 계층 청크 전체를 두 엔진에 동일하게 색인**했습니다.
  청크 원문·메타데이터·검색 토큰을 포함한 공통 지문을 기록하고 각 네이티브 색인의 지문·개수도 확인합니다.
- 결과는 **조항 141개 + 목차/앞부분 1개 = 142개 단위**에서 상위 5개를 반환합니다.
  문서·장·항·호 집계 청크가 결과를 중복 점유하지 않도록 조항 전체를 검색 결과 단위로 사용합니다.
  조항의 상위 장/부칙 제목도 검색 필드에 넣으며 반환 본문은 등록된 조항 원문 그대로입니다.
- 한글 NFC 정규화·소문자화·한글 사이 공백 접기·겹치는 2글자 토큰을 공통 적용합니다.
  질의 공백은 AND 조건을 구분합니다. 영문·숫자는 단어 토큰을 사용합니다.
  원문 저장 텍스트는 바꾸지 않으며 토큰은 ASCII 인코딩해서 두 엔진의 토큰 경계 차이를 제거했습니다.
- SQLite FTS5는 `unicode61`, Lucene은 `WhitespaceAnalyzer`로 이 공통 토큰을 받아 처리합니다.
  이는 **공통 분석 조건의 저장·검색 엔진 비교**이며 각 엔진의 기본 한국어 분석기 비교가 아닙니다.
  Lucene의 CJKAnalyzer·형태소 분석기 비교는 수행하지 않았습니다.
- 네이티브 BM25 기반으로 순위를 매깁니다. 점수 크기는 엔진 간 직접 비교하지 않습니다.
  질의를 SQL/FTS/Lucene 구문으로 실행하지 않고 공통 토큰의 AND 검색으로 구성합니다.
  한글 한 글자만 있는 질의·토큰 없는 질의·256자 초과 질의는 명시적으로 거부합니다.
- 검색 결과에는 원본 문서·개정·ProvisionId·파일명·물리 페이지 및 `Warnings`가 유지됩니다.
  항·호의 내용과 신청 조건·예외는 조항 전체 문맥 안에서 함께 반환됩니다.

## 패키지와 실제 호환성

| 구성 | 사용 버전 |
|---|---|
| Microsoft.Data.Sqlite | 10.0.14 |
| SQLitePCLRaw.bundle_e_sqlite3 | 3.0.5 |
| 실행된 SQLite 네이티브 라이브러리 | 3.53.4 (`sqlite_version()` 실측) |
| Lucene.Net / Analysis.Common | 4.8.0-beta00017 |

초기 패키지 복원에서 SQLite 네이티브 의존성의 보안 경고가 발생하여 패키지 버전을 조정했습니다.
최종 복원·빌드에는 경고가 없었고 실제 FTS5 테이블 생성·검색과 Lucene 파일 색인 검색이 성공했습니다.
Lucene은 시험판 패키지이며 다른 운영체제·배포 환경은 검증하지 않았습니다.

패키지/API 근거: [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.14),
[SQLitePCLRaw bundle](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/3.0.5),
[SQLite FTS5](https://www.sqlite.org/fts5.html),
[Lucene.NET](https://www.nuget.org/packages/Lucene.Net/4.8.0-beta00017).

## 색인 저장과 갱신

```text
<searchIndexPath>/
  current.json
  generations/<generation-id>/
    manifest.json       # 문서 버전·공통 지문·프로필·추출 경고
    corpus.json         # 원문 청크 및 공통 검색 토큰: 로컬 민감 데이터
    sqlite.db
    lucene/
```

두 엔진을 새 세대에 함께 구축하고 재개방 검증 후 현재 포인터를 교체합니다.
취소·색인 실패·포인터 교체 실패 시 마지막 정상 세대를 보존합니다.
동일 루트에서 다른 구축 작업이 진행 중이면 `IndexBusy` 오류를 반환합니다.
직전 포인터에 연결되지 않은 세대가 실패 후 남을 수 있으며 자동 삭제는 구현하지 않았습니다.

`RebuildAsync`는 전달한 문서 집합 전체를 다시 만듭니다. 변경 문서만 수정하는 증분 색인은 구현하지 않았습니다.
기본 DI 서비스는 질의 시 현재 등록 스냅샷을 확인하여 오래된 색인을 명시적으로 거부합니다.
재구축에 실패하면 이전 색인은 물리적으로 보존되지만 등록본이 이미 바뀌었다면 기본 서비스는
그 이전 색인을 최신인 것처럼 제공하지 않습니다.

직접 엔진을 사용할 때 `IDocumentRegistry`를 생략하면 고정된 색인 버전의 비교/진단 모드입니다.
실사용 기본 DI는 등록 저장소를 주입합니다. 색인이 없거나 손상된 경우 빈 결과로 숨기지 않습니다.
`SearchDetailedAsync`는 실제 엔진, 색인 버전, 경고, 전체/네이티브 시간을 제공하는 추가 진단 API입니다.
공통 인터페이스를 바꾸거나 검색 경고를 소실시키지 않습니다.

## 실제 빌드·테스트

```powershell
dotnet restore TxSemanticLab.sln
dotnet build TxSemanticLab.sln --configuration Release --no-restore

# 사내 자료 없는 일반 테스트
dotnet test TxSemanticLab.sln --configuration Release --no-build --no-restore --filter 'TestCategory!=LocalPdf'

# 로컬 PDF와 독립 페이지 기준은 README의 준비 절차 참조
$env:TXSEMANTICLAB_PDF_PATH = (Resolve-Path $pdf).Path
$env:TXSEMANTICLAB_PDF_REFERENCE = (Resolve-Path Data/verification/reference.json).Path
$env:TXSEMANTICLAB_SEARCH_CASES = (Resolve-Path Data/verification/search-cases.json).Path
dotnet test TxSemanticLab.sln --configuration Release --no-build --no-restore --logger 'trx;LogFileName=stage04.trx'
```

- 최종 Release 빌드: **경고 0개 / 오류 0개**.
- 일반 테스트: **48개 통과 / 실패 0개 / 건너뜀 0개**.
- 로컬 PDF 포함 최종 전체 테스트: **50개 통과 / 실패 0개 / 건너뜀 0개**.
  기존 38개 + 검색 합성/계약 테스트 11개 + 실제 PDF 검색 비교 1개입니다.
- 두 엔진의 짧은 단어·띄어쓰기·영문·없음 결과, 조항 전체/페이지 출처,
  재개방, 문서 삭제·개정 후 재구축, 두 엔진의 이전 색인 보존, 취소,
  색인/등록본 불일치, 네이티브 실패 시 자동 대체 금지, 설정별 엔진 선택을 검증했습니다.
- 결과 파일: `tests/TxSemanticLab.Test.Win/TestResults/stage04.trx`.
- 상세 비교: `Data/verification/search-stage04/comparison.json`.
  사내 질의 사례·원문·색인은 Git 제외 `Data/` 아래에만 보관했습니다.
- 제공 원본의 SHA-256은 작업 전후 동일하며 읽기 전용 파일과 `sources/`는 수정하지 않았습니다.
  PDF·추출 본문·질의는 외부 전송하지 않았습니다.

사례 파일은 다음 구조의 배열이며 실제 사내 문구는 공개 소스에 포함하지 않습니다.

```json
[
  {"Id":"example","Category":"baseline","Query":"가상 검색어","TargetArticle":1,"RequireHit":true}
]
```

`RequireHit`은 조회 회귀 검사의 선언입니다. 오류 영향·동의어 진단 사례는 미검색 결과도 그대로 기록합니다.
로컬 PDF/참조/질의 경로가 없으면 LocalPdf 테스트 2개는 건너뜁니다.

## 검색 결과와 한글 추출 오류 영향

44쪽 단일 PDF, 동일 스냅샷·공통 프로필에서 질의 진단 12건을 실행했습니다.
각 질의·엔진을 1회 준비 실행한 후 순서를 번갈아 5회 측정했습니다.
12건 모두 두 엔진의 순서 있는 상위 5개 결과 목록이 같았습니다.

| 진단 집합 | SQLite FTS5 | Lucene.NET |
|---|---:|---:|
| 제목·조건·2글자·띄어쓰기 기본 조회 | 목표 조항 6/6건이 Top 5 | 목표 조항 6/6건이 Top 5 |
| 올바른 원문 표기의 오류 영향 질의 | 목표 조항 0/2건 | 목표 조항 0/2건 |
| 실제 추출된 오류 표기의 대응 질의 | 목표 조항 2/2건 | 목표 조항 2/2건 |
| 동의어 진단 | 목표 조항 0/1건 | 목표 조항 0/1건 |
| 해당 없는 검색어 | 빈 결과 1/1건 | 빈 결과 1/1건 |

제45조·제50조·제58조에 대한 제목 조회와 제50조의 조건 조회에서 원본 페이지 연결을 확인했습니다.
제50조 결과는 22–23쪽의 항·호·전제·예외를 포함한 조항 전체로 반환됩니다.
한글 문자 치환으로 필요한 토큰이 색인에 없으면 **엔진 교체로 원문의 올바른 검색어를 복원할 수 없습니다**.
오류 표기 질의는 원인 진단용이며 사용자에게 오류 표기를 권장하지 않습니다.
추출 경고는 상세 진단뿐 아니라 일반 `Evidence.Warnings`에도 전달됩니다.

## 시간 실측과 한계

최종 실행 결과이며 숫자는 소수 둘째 자리로 반올림했습니다.
아래 조회 시간은 12개 질의별 5회 중앙값들을 다시 중앙값으로 집계했습니다.

| 측정 | SQLite FTS5 | Lucene.NET |
|---|---:|---:|
| 네이티브 조회 시간 | 1.24ms | 1.55ms |
| 전체 API 호출 시간 | 41.60ms | 41.08ms |
| 네이티브 색인 구축 1회 | 25.86ms | 368.76ms |

두 엔진과 공통 코퍼스·지문·메타데이터 저장을 포함한 총 구축 시간은 약 513.23ms였습니다.
전체 호출 시간에는 원문 코퍼스 JSON 읽기·지문 검증·등록된 PDF 무결성 검증이 포함됩니다.
네이티브 조회 시간에도 연결/리더의 열기·닫기가 포함되며 상주 리더 캐시는 구현하지 않았습니다.
이 단일 문서·작은 표본·따뜻한 파일 캐시·실행 순서 조건으로 성능 우열을 일반화하지 않습니다.

이는 핵심 단어 진단이며 Q01–Q15 정답 평가, 답변 정확도나 전체 Recall@5 평가가 아닙니다.
형태소·조사 처리, 동의어 확장, 의미 검색은 구현하지 않았습니다.
한글 공백 접기는 검색을 보완하지만 인접하지 않은 조건/항목이 같은 조항에서 함께 매칭되거나
인위적인 2글자 경계가 생기는 오탐 가능성이 있습니다. 어순/문장 의미도 검증하지 않습니다.
한글 한 글자가 다른 검색어와 섞이면 그 한 글자는 토큰에 포함되지 않습니다.
표지 이미지의 OCR 부재, 원문 폰트 매핑 오류와 복잡한 레이아웃의 추출 한계는 남아 있습니다.

후속 개선 후보는 원문 대조를 통한 추출 품질 개선, 공통의 검토된 동의어 사전,
별도의 분석기 비교, 변경 문서 단위 갱신과 검증 캐시입니다. 이번 단계에서는 구현하지 않았습니다.
검색 취소는 단계/반복 경계에서 확인하며 진행 중인 단일 네이티브 호출을 즉시 중단하는 것은 보장하지 않습니다.
검색 UI·배포·대규모 부하·다른 OS는 검증하지 않았습니다. **5단계 RDF 구현에는 진입하지 않았습니다.**
