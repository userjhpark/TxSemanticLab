# TxSemanticLab

**PDF 검색과 RDF 질의를 비교하는 Windows 로컬 규정 질의응답 PoC**

> **과제 제출**
>
> 국립순천대학교 일반대학원 스마트융합학부 정보통신공학 전공
>
> 2026학년도 2학기 응용시스템 공학 대학원 최종 과제 제출용
>
> 이 프로젝트와 제출 자료는 **OpenAI ChatGPT(Codex)의 도움을 받아 작성했습니다.**

- **최초 작성일시** 2026-11-10 10:38:28 KST
- **1차 배포일시** 2026-12-08 12:21:49 KST

## 프로젝트 소개

TxSemanticLab은 같은 질문에 대한 **PDF 답변, RDF 답변, 통합 답변**과 각각의 근거를 한 화면에서 비교하는 C# WinForms 애플리케이션입니다. 문서 검색과 모델 추론은 Windows PC에서 로컬로 수행합니다.

| 답변 방식 | 처리와 근거 |
|---|---|
| PDF | SQLite FTS5 또는 Lucene.NET으로 문서의 관련 조항을 찾아 PDF 원문 페이지와 연결합니다. |
| RDF | 승인된 규칙을 SPARQL 템플릿으로 조회하고, 규칙과 PDF 출처의 관계를 그래프로 표시합니다. |
| 통합 | 두 경로의 근거를 함께 보여줍니다. RDF 근거가 없으면 PDF 사용 범위를 표시하고, 근거가 충돌하면 통합 결론을 보류합니다. |

로컬 모델은 Qwen3-1.7B와 Phi-4-mini-instruct를 지원합니다. CPU와 CUDA의 전체 응답시간을 비교하고, 질문 이력에서 당시 모델·장치와 채택 인용을 다시 확인할 수 있습니다.

## 시작하기

Windows x64와 .NET 10 SDK가 필요합니다. 개발에는 Microsoft Visual Studio 2026 Pro를 사용했습니다. 최초 패키지 복원에는 NuGet 연결이 필요합니다.

### 빌드와 합성 자료 시연

저장소 루트에서 PowerShell로 실행합니다.

~~~powershell
dotnet restore TxSemanticLab.sln
dotnet build TxSemanticLab.sln -c Release --no-restore
$demoDir = Join-Path (Get-Location).Path "Data/demo-explorer"
dotnet run --project src/TxSemanticLab.App.Win/TxSemanticLab.App.Win.csproj -c Release --no-build -- --verify-explorer $demoDir
~~~

합성 시연은 모델 파일 없이 실제 WinForms의 PDF 뷰어, RDF 그래프, SPARQL 및 근거 연결을 확인합니다. 진단이 끝나면 창이 닫히고, 결과와 화면 캡처가 `Data/demo-explorer/`에 저장됩니다. 다시 실행할 때는 새 출력 폴더를 지정합니다.

### 로컬 모델 준비

Python 3에서 아래 스크립트를 실행하면 고정된 리비전의 공개 ONNX GenAI 모델 두 개를 내려받고 출처 및 파일 해시를 기록합니다. 모델 파일은 약 7.3 GB이며 다운로드 중에는 추가 저장 공간이 필요합니다. 모델 다운로드는 사용자가 스크립트를 실행할 때 이루어집니다.

~~~powershell
python tools/download_local_models.py --output Models
$workspace = (Get-Location).Path
dotnet run --project src/TxSemanticLab.App.Win/TxSemanticLab.App.Win.csproj -c Release --no-build -- --workspace $workspace
~~~

위 실행은 현재 폴더의 `Models/`와 로컬 데이터 구성을 사용합니다. 문서 질의에는 등록 및 색인된 PDF가 필요하며, RDF 답변에는 현재 원문 버전에 연결된 승인 규칙이 필요합니다. 문서 준비에는 [앱 서비스](src/TxSemanticLab.App.Base/Composition/ApplicationServices.cs)의 `Documents.RegisterAsync`, `SearchIndexes.RebuildAsync`, `RdfWorkflow`를 사용합니다.

CUDA 환경에서는 `-p:TxSemanticLabUseCuda=true`를 지정해 별도로 복원하고 빌드합니다. 실행에는 호환되는 NVIDIA 드라이버, CUDA와 cuDNN이 필요합니다.

## 과제 평가 결과

Ryzen 7 8845HS와 GeForce RTX 4060 Laptop GPU가 탑재된 노트북에서 SQLite FTS5와 동일한 15문항을 사용했습니다. 아래 값은 질문 처리 시작부터 PDF·RDF·통합 카드의 생성과 검증이 끝날 때까지의 평균입니다. 모델·장치 조합마다 15문항을 한 번씩 실행했습니다.

| 모델 | CPU | CUDA | 평균 시간 감소 |
|---|---:|---:|---:|
| Qwen3-1.7B | 19.91초 | 8.63초 | 56.6% |
| Phi-4-mini-instruct | 34.18초 | 12.10초 | 64.6% |

Qwen3의 CUDA 답변은 원문 기준으로 결론·수치·조건·예외를 재채점했습니다.

| 질문 범위 | PDF | RDF | 통합 |
|---|---|---|---|
| 기존 15문항 | 정답 12 · 부분 정답 3 | 정답 13 · 부분 정답 2 | 정답 13 · 부분 정답 2 |
| RDF 구축 범위 밖 6문항 | 정답 4 · 부분 정답 2 | 적정 보류 6 | 정답 4 · 부분 정답 2 |

기존 15문항에는 참고 채점 5문항이 포함됩니다. 이를 제외한 10문항에서 세 방식의 판정이 갈린 사례는 1건이었습니다. 범위 밖에서는 통합 답변이 6건 모두 PDF로 응답했고, PDF에서 빠진 두 문항의 요건은 통합에서도 빠졌습니다. 이 결과는 해당 문항과 장비에서 관측한 PoC 결과입니다. 후속 과제로 조건의 경계, 예외, 여러 조항을 함께 적용하는 질문을 보강할 계획입니다.

## 저장소 구성

| 프로젝트 | 역할 |
|---|---|
| [TxSemanticLab.Core](src/TxSemanticLab.Core/) | 공통 DTO, 설정, 상태 모델 |
| [TxSemanticLab.App.Base](src/TxSemanticLab.App.Base/) | PDF 등록·검색, RDF 질의, 모델 추론, 근거 검증 |
| [TxSemanticLab.App.Win](src/TxSemanticLab.App.Win/) | WinForms UI, 답변 카드, PDF·RDF 근거 탐색 |
| [TxSemanticLab.Test.Win](tests/TxSemanticLab.Test.Win/) | 단위·통합·회귀 및 평가 테스트 |

공개 소스에는 합성 시연 코드와 모델 준비 도구가 포함됩니다. 비공개 원본 PDF, 추출문, 평가 질문, 승인 데이터 및 모델 가중치는 로컬에서 관리합니다. 앱의 답변은 연구·시연용으로 제공됩니다.
