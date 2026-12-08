# 로컬 실행·데이터 준비 안내

2026-11-11. PowerShell 7, 솔루션 루트에서 실행한다. 기존 네 프로젝트를 유지하며 별도 서버는 없다. 이 문서는 준비 절차를 안내하며 새로운 데이터 등록·RDF 승인을 자동으로 완료했다고 가정하지 않는다.

## 실행 환경과 빌드

현재 검증 환경은 Windows x64 / .NET SDK 10.0.404다. CPU가 기본이다. 최초 NuGet 복원과 공개 모델 다운로드에는 네트워크가 필요할 수 있으나 사내 PDF·질문·추출문은 로컬에서만 처리한다. 준비된 패키지·모델이 있으면 다운로드를 다시 실행하지 않는다.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet --version
dotnet restore TxSemanticLab.sln
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet test TxSemanticLab.sln -c Release --no-build --no-restore --filter 'TestCategory!=LocalPdf&TestCategory!=LocalLlm'
```

일반 테스트에도 실제 WinForms 프로세스 검증이 있어 솔루션 전체를 먼저 빌드한다. 위 필터는 사내 PDF·실제 모델·긴 평가를 제외한다. 전체 평가를 생략하고 180개가 모두 실행됐다고 보고하면 안 된다.

## 공개 로컬 모델

```text
Models/Qwen3-1.7B/genai_config.json
Models/Phi4Mini/genai_config.json
```

각 폴더에는 ONNX·외부 가중치·토크나이저 및 고정 배포 manifest가 필요하다. 임의 모델을 같은 이름으로 복사한 것만으로 호환된다고 가정하지 않는다. 기존 다운로드 도구는 공개 자산을 고정 revision으로 내려받고 해시를 검사하며 모델 저장소 코드를 실행하지 않는다.

```powershell
# 모델이 없을 때만 실행. <python>은 기존 로컬 Python 경로다.
& '<python>' -X utf8 tools/download_local_models.py --output Models
```

검증한 Qwen 변환물은 lokinfey/Qwen3-1.7B-ONNX-INT4-CPU의 비공식 시험용 변환물이다. Phi는 microsoft/Phi-4-mini-instruct-onnx의 고정 CPU INT4 변환물이다. 정확한 revision·제약은 [7단계 기록](Stage07-local-llm.md)을 따른다. 이번 단계에서 모델 재다운로드·새 라이선스 검토·새 PC 설치는 하지 않았다.

## 현재 사내 평가 자료로 시연 폴더 준비

정상 UI는 PDF 등록·색인·후보 검토·승인을 자동 수행하지 않는다. 가장 짧게 재현하는 방법은 **완료된 실제 질문 평가 폴더의 복사본**을 만드는 것이다. 기존 평가 결과를 바로 시연 작업 폴더로 쓰지 않는다.

```powershell
$demo = & ./tools/Prepare-LocalDemo.ps1 -Name private-demo-01
$demo | Select-Object Ready, Workspace, DocumentId, DatasetId, ApprovedCompanyRules
$exe = (Resolve-Path 'src/TxSemanticLab.App.Win/bin/Release/net10.0-windows/TxSemanticLab.App.Win.exe').Path
& $exe --workspace $demo.Workspace --document-id $demo.DocumentId --dataset-id $demo.DatasetId
```

도구는 `Data/verification/evaluation-stage11/supplied/latest-run.json`을 읽는다. 완료 관측 수·승인 generation·후보 상태를 확인한 뒤 Documents, Index, RDF를 새 `Data/demos/<이름>`에 복사한다. 원본과 복사본의 파일별 SHA-256을 대조하고 원본이 그대로인지 다시 확인한다. 기존 이름은 거부하고 덮어쓰거나 삭제하지 않는다. 실패한 부분 폴더는 Ready로 표시하지 않으므로 새 이름으로 원인을 확인한 뒤 다시 준비한다.

기존 모델은 `Models` NTFS junction으로 연결하므로 수 GB를 다시 복사하지 않는다. 연결 대상은 현재 저장소의 기존 Models다. 이 연결을 포함한 시연 폴더는 독립 배포 패키지가 아니며 다른 PC로 폴더만 복사하면 실행된다고 보장하지 않는다. 기존 모델 파일을 수정하지 않는다. 새 사용자 설정만 시연 폴더 Config에 저장한다.

```text
Data/demos/<이름>/
  demo.json                         # 복사·해시·승인 부재·출처 포인터
  Config/settings.json              # 처음에는 Qwen / CPU / SQLite
  Data/Documents/
  Data/Index/PdfSearch/              # 평가의 Data/Index를 정상 UI 경로로 배치
  Data/RDF/Workflow/
  Models/                           # 기존 공개 로컬 모델 폴더 연결
```

현재 식별자는 문서 `stage11-local-document`, 데이터셋 `stage11-pending-human-review`다. 도구는 값을 기록에서 읽으므로 출력 demo.json을 우선한다. 후보는 3개, 승인 사내 Rule은 0개다. RDF 카드의 부재를 숨기거나 합성 승인을 넣지 않는다. 새 질의에서 같은 답변·시간이 정확히 재현된다고 약속하지 않는다. 원래 60회 결과는 별도로 남아 있다.

## 새 PDF·색인·RDF를 준비할 때

새 PC나 다른 문서를 대상으로 할 때는 위 복사 도구가 빈 저장소를 만들어주는 기능이 아니다. 다음은 기존 App.Base API 호출 예이며 PowerShell에 그대로 붙여넣는 스크립트가 아니다. 별도 C# 호스트 또는 기존 코드의 준비 경로에서 실행해야 한다. 준비 CLI/UI는 구현하지 않았다.

```csharp
var services = ApplicationServices.CreateDefault(
    settingsFilePath: Path.Combine(workspace, "Config", "settings.json"),
    documentDataPath: Path.Combine(workspace, "Data", "Documents"),
    searchIndexPath: Path.Combine(workspace, "Data", "Index", "PdfSearch"),
    rdfDataPath: Path.Combine(workspace, "Data", "RDF"),
    modelRoot: localModels);
var registered = await services.Documents!.RegisterAsync(
    new DocumentRegistrationRequest(documentId, revision, localPdf, bodyStartPage));
await services.SearchIndexes!.RebuildAsync([registered.Snapshot]);
// 후보 JSON이 준비됐을 때만: ImportCandidatesAsync(datasetId, localJson, actor, reason)
// 사람 검토: BeginReviewAsync -> GetReviewContextAsync -> 원문/Rule 비교
// 실제 검토 결정 후에만: 해당 Version/ReviewDigest로 DecideAsync
```

최초 문서의 본문 시작은 물리 10쪽이었다. 다른 문서에서는 원문으로 다시 확인한다. 파일 SHA-256·Revision·청크 ContentHash·페이지 연결을 점검하고 두 엔진을 같은 스냅샷으로 색인한다. 원본이 바뀌면 재등록·재색인과 연결 Rule 재검토가 필요하다. 마지막 정상 색인이나 승인 기록을 수동 편집해 새 버전처럼 만들지 않는다.

후보 JSON은 `CandidateJson(1, Rules)` 형식과 문서·스냅샷·개정·조항·페이지·파일/내용 해시 연결을 따른다. 형식은 [6단계 승인 문서](Stage06-approval.md)를 참조한다. 미승인·반려·구버전 사실은 답변에 사용하지 않는다. 엑셀의 정답 ‘검증 완료’를 RDF Rule 승인으로 바꾸지 않는다.

## GPU 선택

CPU 시연은 CUDA 설치가 필요 없다. GPU를 쓰려면 GPU 구성으로 별도 복원·빌드하고 현재 셸에서 DLL 경로를 준비한다. 시스템 PATH나 설치 상태를 이 절차가 자동 변경하지 않는다.

```powershell
dotnet restore TxSemanticLab.sln -p:TxSemanticLabUseCuda=true
dotnet build TxSemanticLab.sln -c Release --no-restore -p:TxSemanticLabUseCuda=true
$cudaBin = Join-Path $env:CUDA_PATH 'bin/x64'
$cudnnBin = (Get-ChildItem Data/verification/gpu-packages/cudnn -Recurse -Filter cudnn64_9.dll | Select-Object -First 1).DirectoryName
if (!(Test-Path -LiteralPath $cudaBin) -or !$cudnnBin) { throw '준비된 CUDA/cuDNN 경로를 확인하세요.' }
$env:PATH = "$cudaBin;$cudnnBin;$env:PATH"
$gpuExe = (Resolve-Path 'src/TxSemanticLab.App.Win/bin/cuda/Release/net10.0-windows/TxSemanticLab.App.Win.exe').Path
& $gpuExe --workspace $demo.Workspace --document-id $demo.DocumentId --dataset-id $demo.DatasetId
```

상단에서 GPU 우선을 선택하더라도 실제 장치 표시는 실행 후 관측 결과를 따른다. 실패 시 CPU 대체가 가능하지만 실제 VRAM 부족·드라이버 장애·커널 실행 중 장애는 검증하지 않았다. 설치 조합과 기존 실제 실패 대체 기록은 [GPU 검증 문서](Stage07-gpu-verification.md)를 따른다. 현재 평균시간의 차이를 일반적 GPU 우위로 설명하지 않는다.

## 합성 화면 연결 시연

```powershell
$synthetic = Join-Path (Get-Location) ('Data/verification/stage12/synthetic-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
& $exe --verify-explorer $synthetic
Get-Content (Join-Path $synthetic 'verification.json') | ConvertFrom-Json |
    Select-Object Passed, PrivateDataUsed, PrivateScreenCaptured, ClipboardWriteIsTestDouble
```

실제 PDFium·MSAGL·dotNetRDF·WinForms 연결을 검사하고 합성 화면 PNG를 저장한다. 검색·LLM은 대역이고, 한국어 조항/페이지 연결도 통제된 합성 fixture다. 실제 모델의 사내 규정 정답 시연이 아니다. 이 검사는 승인 후 그래프 연결과 승인 철회 후 화면 제거까지 자동 진행한다. 종료 후 남은 폴더는 RDF가 철회된 상태다.

`--keep-open`을 덧붙이면 마지막 화면을 열어두지만 철회된 RDF 그래프를 다시 열 수는 없다. 저장 PNG는 철회 전 합성 그래프 화면이며 현재 살아 있는 승인 상태인 것처럼 설명하지 않는다. 질문 복사 검사는 사용자 클립보드를 덮어쓰지 않는 쓰기 대역이다. 실제 OS 클립보드 붙여넣기 검증으로 소개하지 않는다. 정상 앱의 복사 버튼은 Clipboard.SetText 경로를 사용한다.

## 평가 결과 조회·재실행

```powershell
$latest = Get-Content Data/verification/evaluation-stage11/supplied/latest-run.json | ConvertFrom-Json
$report = Join-Path $latest.Directory 'Data/Results/results.json'
& '<python>' -X utf8 tools/summarize_evaluation.py $report
```

이 명령은 기존 관측을 집계하며 모델 추론을 다시 실행하지 않는다. 원본 결과의 시간·오류를 새 실행 결과로 바꾸지 않는다. 실제 60회와 전체 회귀를 다시 돌리려면 [11단계 재현 절차](Stage11-evaluation.md#재현-방법)의 모델·PDF·독립 참조·검색 사례·평가 세트 환경변수와 COMPACT=1을 지정한다. 11단계의 전체 실행은 약 27분이 걸렸고 환경에 따라 달라진다. 과거 180개 결과와 이번 일반 회귀를 구분해 기록한다.

## 12단계 검증 기록

| 이번에 실행한 확인 | 실제 결과 |
|---|---|
| CPU / GPU Release 빌드 | 각각 경고 0 / 오류 0 |
| 일반 합성·WinForms 회귀 | **163 통과 / 실패 0 / 건너뜀 0**, 약 8초. stage12-synthetic.trx |
| Prepare-LocalDemo.ps1 | Data/demos/stage12-verified 준비, 복사/원본 파일 해시 일치, 후보 3 / 승인 0 유지 |
| 같은 이름 재준비 | 기존 폴더 덮어쓰기 거부 확인 |
| 비공개 복사본 앱 시작 | 정확한 MainForm 제목의 프로세스 소유 창 확인·정상 종료. **질의 실행·사내 화면 캡처는 하지 않음** |
| 합성 --verify-explorer | 16개 자체 검사 통과, 실제 PDFium/MSAGL 실행·합성 PNG 확인. 검색/LLM·클립보드 쓰기는 대역 |
| 원본 보존 | PDF·엑셀 SHA-256은 11단계 값과 동일 |

기록은 `Data/verification/stage12/summary.json`, `startup-check.json`, `explorer-confirmed/verification.json`,
`tests/TxSemanticLab.Test.Win/TestResults/stage12-synthetic.trx`에 있다. 기존 180개/60회 평가는 이번에 다시 실행하지 않았다. 실제 모델·GPU 추론·사내 답변의 이번 재측정으로 표현하지 않는다.

초기 제한된 실행 환경의 단독 합성 실행은 GDI+ 오류 대화상자에서 대기해 중단했다. 빌드·테스트와 같은 확장 실행 권한으로 새 결과 폴더에서 재실행한 진단은 16개를 통과했다. 이 차이의 정밀 원인 분석은 하지 않았으며 모든 실행 권한 환경에서 동작한다고 단정하지 않는다. 또한 숨긴 창은 일반 MainWindowTitle 조회에서 잡히지 않아 최초 시작 확인이 실패했다. 이후 시작한 프로세스의 창만 열거해 정확한 제목과 정상 종료를 확인했다. 실패한 최초 시작 확인 기록도 보존했다.

새 PC 설치, 일반 사용자의 전체 수동 시연, 실제 청중 앞 리허설, OS 클립보드 붙여넣기, 사내 RDF 승인과 의미 정답 평가는 이번 검증 범위가 아니다.
