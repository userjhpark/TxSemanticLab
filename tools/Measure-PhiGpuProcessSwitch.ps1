param([ValidateSet('repeated','full')][string]$Mode = 'repeated')
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$base = Join-Path $root 'Data/verification/phi-gpu-process-switch/20261119'
$env:TXSEMANTICLAB_PERFORMANCE_ROOT = $root
$env:PATH = 'C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.5\bin\x64;' + $env:PATH
function Stage($Folder, $Stage, $Order) {
    $out = Join-Path $base $Folder
    New-Item -ItemType Directory -Path $out | Out-Null
    $env:TXSEMANTICLAB_SWITCH_OUTPUT = $out
    $env:TXSEMANTICLAB_SWITCH_MODE = $Stage
    $env:TXSEMANTICLAB_SWITCH_ORDER = $Order
    $log = Join-Path $base "$Mode-progress.log"
    Add-Content $log ([DateTimeOffset]::UtcNow.ToString('o') + " start $Folder")
    dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj -c Release -p:TxSemanticLabUseCuda=true --no-build --no-restore --filter TestCategory=LocalPhiGpuSwitch --results-directory $out --logger "trx;LogFileName=test.trx" --nologo
    if ($LASTEXITCODE -ne 0) { throw "Evaluation failed: $Folder" }
    Add-Content $log ([DateTimeOffset]::UtcNow.ToString('o') + " exit $Folder")
}
function Fresh($Prefix, $Order, $Full) {
    Stage "$Prefix-qwen" 'qwen-only' $Order
    Start-Sleep -Seconds 2
    if ($Full) { Stage "$Prefix-phi" 'fresh-full' $Order }
    else { Stage "$Prefix-phi" 'fresh' $Order }
}
New-Item -ItemType Directory -Force -Path $base | Out-Null
$monitor = Start-Process -FilePath (Get-Command nvidia-smi).Source -ArgumentList '--query-gpu=timestamp,memory.used,memory.total,utilization.gpu --format=csv --loop-ms=250' -RedirectStandardOutput (Join-Path $base "$Mode-gpu.csv") -WindowStyle Hidden -PassThru
try {
    if ($Mode -eq 'full') {
        Fresh 'full-fresh' 'Q09,Q13,Q15' $true
        Stage 'full-switch' 'switch-full' 'Q09,Q13,Q15'
    } else {
        Stage 'pair1-switch' 'switch' 'Q09,Q13,Q15'
        Fresh 'pair1-fresh' 'Q09,Q13,Q15' $false
        Fresh 'pair2-fresh' 'Q13,Q15,Q09' $false
        Stage 'pair2-switch' 'switch' 'Q13,Q15,Q09'
        Stage 'pair3-switch' 'switch' 'Q15,Q09,Q13'
        Fresh 'pair3-fresh' 'Q15,Q09,Q13' $false
    }
} finally {
    if (-not $monitor.HasExited) { Stop-Process -Id $monitor.Id }
}
