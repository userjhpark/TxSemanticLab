# Launch the prepared PRIVATE demo without registering/rechunking/approving any data.
[CmdletBinding()]
param([switch]$Cpu, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$workspace = Join-Path $repo 'Data/demos/gpu-latency-20261112-fcd2c5d1'
$manifestPath = Join-Path $workspace 'demo.json'
if (!(Test-Path -LiteralPath $manifestPath)) { throw 'Prepared local demo is missing. See docs/Implementation-status.md.' }
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if (!$manifest.Ready -or !$manifest.PrivateData) { throw 'The private demo is not marked ready.' }
$binaryFolder = if ($Cpu) { 'bin/Release/net10.0-windows' } else { 'bin/cuda/Release/net10.0-windows' }
$exe = Join-Path $repo "src/TxSemanticLab.App.Win/$binaryFolder/TxSemanticLab.App.Win.exe"
foreach ($path in @($exe, (Join-Path $workspace 'Config/settings.json'), (Join-Path $workspace 'Models/Qwen3-1.7B/genai_config.json'))) {
    if (!(Test-Path -LiteralPath $path)) { throw "Required local file is missing: $path" }
}
if ($CheckOnly) {
    [pscustomobject]@{ Ready = $true; Executable = $exe; Workspace = $workspace; Build = $(if ($Cpu) { 'CPU' } else { 'CUDA' }); AnswerQualityVerified = $manifest.AnswerQualityVerified }
    return
}
if (!$Cpu) {
    if ($env:CUDA_PATH) {
        $cudaBin = Join-Path $env:CUDA_PATH 'bin/x64'
        if (Test-Path -LiteralPath $cudaBin) { $env:PATH = "$cudaBin;$env:PATH" }
    }
    $cudnnRoot = Join-Path $repo 'Data/verification/gpu-packages/cudnn'
    if (Test-Path -LiteralPath $cudnnRoot) {
        $cudnn = Get-ChildItem -LiteralPath $cudnnRoot -Recurse -Filter cudnn64_9.dll -File | Select-Object -First 1
        if ($cudnn) { $env:PATH = "$($cudnn.DirectoryName);$env:PATH" }
    }
}
Write-Host 'GPU 확인: 설정에서 Qwen / GPU 우선을 선택하고 실제 사용 장치 표시를 확인하세요. 초기 로딩은 첫 질문에 포함됩니다.'
& $exe --workspace $workspace --document-id $manifest.DocumentId --dataset-id $manifest.DatasetId
