[CmdletBinding()]
param([switch]$Gpu,[switch]$CheckOnly,[string]$CudaBin,[string]$CudnnBin)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$manifestPath=Join-Path $repo 'Data/approved/read-groups/employment-45-50-58.json'
$group=Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8|ConvertFrom-Json
if($group.SchemaVersion -ne 1 -or @($group.Sources).Count -ne 3){throw 'Expected three declared original approved datasets.'}
$bindings=@();$rules=0
foreach($source in $group.Sources){
    $rdfParent=Split-Path -Parent $source.WorkflowPath
    $dataParent=Split-Path -Parent $rdfParent
    $sourceWorkspace=Split-Path -Parent $dataParent
    $m=Get-Content -LiteralPath (Join-Path $sourceWorkspace 'approved.json') -Raw -Encoding UTF8|ConvertFrom-Json
    if(!$m.Ready -or $m.DatasetId -ne $source.DatasetId -or $m.DocumentId -ne $group.DocumentId){throw 'Original approved dataset identity mismatch.'}
    foreach($property in $m.BoundFileHashes.PSObject.Properties){
        if((Get-FileHash -LiteralPath (Join-Path $m.CandidatePackage $property.Name) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $property.Value){throw 'Reviewed source package changed; re-review required.'}
    }
    $pointers=@(Get-ChildItem -LiteralPath $source.WorkflowPath -Recurse -Filter current.json -File)
    if($pointers.Count -ne 1){throw 'Expected one original dataset pointer per declared workflow.'}
    $generation=Get-Content -LiteralPath $pointers[0].FullName -Raw -Encoding UTF8|ConvertFrom-Json
    $state=Get-Content -LiteralPath (Join-Path $pointers[0].DirectoryName ("versions/"+$generation+"/state.json")) -Raw -Encoding UTF8|ConvertFrom-Json
    if($generation -ne $m.ApprovalGeneration -or $state.DatasetId -ne $source.DatasetId -or @($state.Candidates|Where-Object {$_.Status -ne 'Approved' -or $_.NeedsSourceRefresh}).Count -ne 0){throw 'Original approval is stale or incomplete.'}
    $rules+=@($state.Candidates).Count
    $bindings+=[pscustomobject]@{Dataset=$source.DatasetId;Generation=$generation;Rules=@($state.Candidates).Count}
}
if($rules -ne 38){throw 'Expected 38 previously approved Rules; this launcher never approves anything.'}
$workspace=Join-Path $repo 'Data/approved/article58-v3-20261114'
# Honor the saved policy. A CPU distribution cannot gain CUDA merely by changing the UI setting.
$settingsPath=Join-Path $workspace 'Config/settings.json'
$configuredDevice='Cpu'
if(Test-Path -LiteralPath $settingsPath){
    $savedSettings=Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8|ConvertFrom-Json
    if($savedSettings.Device -notin @('Cpu','GpuPreferred')){throw 'Saved device policy is invalid. Check Config/settings.json.'}
    $configuredDevice=[string]$savedSettings.Device
}
$useGpuBuild=$Gpu.IsPresent -or $configuredDevice -eq 'GpuPreferred'
$buildName=if($useGpuBuild){'CUDA'}else{'CPU'}
$binary=if($useGpuBuild){'src/TxSemanticLab.App.Win/bin/contract-verification/Release/TxSemanticLab.App.Win.exe'}else{'src/TxSemanticLab.App.Win/bin/Release/net10.0-windows/TxSemanticLab.App.Win.exe'}
$exe=Join-Path $repo $binary
if(!(Test-Path -LiteralPath $exe)){throw 'Build the current solution in the selected configuration first.'}

function Find-LibraryDirectory([string]$Explicit,[string[]]$Candidates,[string]$Library){
    if($Explicit){return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Explicit)}
    foreach($candidate in $Candidates){
        if(!$candidate -or ![IO.Path]::IsPathRooted($candidate) -or $candidate.StartsWith('\\')){continue}
        if(Test-Path -LiteralPath (Join-Path $candidate $Library) -PathType Leaf){return (Get-Item -LiteralPath $candidate).FullName}
    }
}

function Get-CudaDiagnostic{
    $process=[Diagnostics.Process]::new()
    try {
        $process.StartInfo.FileName=$exe
        $process.StartInfo.Arguments='--check-cuda-libraries'
        $process.StartInfo.UseShellExecute=$false
        $process.StartInfo.CreateNoWindow=$true
        $process.StartInfo.RedirectStandardOutput=$true
        $process.StartInfo.RedirectStandardError=$true
        [void]$process.Start()
        $stdout=$process.StandardOutput.ReadToEndAsync()
        $stderr=$process.StandardError.ReadToEndAsync()
        if(!$process.WaitForExit(30000)){ $process.Kill(); throw 'CUDA DLL check timed out.' }
        if($process.ExitCode -ne 0){throw "CUDA DLL check failed ($($process.ExitCode)). $($stderr.GetAwaiter().GetResult())"}
        $result=$stdout.GetAwaiter().GetResult() | ConvertFrom-Json
        if($null -eq $result){throw 'The CUDA build returned no DLL diagnostic. Rebuild the application.'}
        return $result
    } finally { $process.Dispose() }
}

$previousCudaBin=$env:TXSEMANTICLAB_CUDA_BIN
$previousCudnnBin=$env:TXSEMANTICLAB_CUDNN_BIN
try {
    $diagnostic=$null
    $cudaCandidates=@(if($env:CUDA_PATH){Join-Path $env:CUDA_PATH 'bin/x64'; Join-Path $env:CUDA_PATH 'bin'})
    $cudnnCandidates=@(if($env:CUDNN_PATH){Join-Path $env:CUDNN_PATH 'bin/x64'; Join-Path $env:CUDNN_PATH 'bin'; $env:CUDNN_PATH})
    if($useGpuBuild){
        $prepared=Join-Path $repo 'Data/verification/gpu-packages/cudnn'
        if(!$CudnnBin -and (Test-Path -LiteralPath $prepared -PathType Container)){
            $cudnnCandidates+=@(Get-ChildItem -LiteralPath $prepared -Recurse -Filter cudnn64_9.dll -File | Select-Object -ExpandProperty DirectoryName)
        }
        $pathDirectories=$env:PATH -split ';' | ForEach-Object { $_.Trim().Trim('"') }
        $env:TXSEMANTICLAB_CUDA_BIN=Find-LibraryDirectory $CudaBin (@($previousCudaBin)+$cudaCandidates+$pathDirectories) 'cublasLt64_13.dll'
        $env:TXSEMANTICLAB_CUDNN_BIN=Find-LibraryDirectory $CudnnBin (@($previousCudnnBin)+$cudnnCandidates+$cudaCandidates+$pathDirectories) 'cudnn64_9.dll'
        try { $diagnostic=Get-CudaDiagnostic }
        catch { $diagnostic=[pscustomobject]@{Ready=$false;ProbeError=$_.Exception.Message;SearchPaths=@($env:TXSEMANTICLAB_CUDA_BIN,$env:TXSEMANTICLAB_CUDNN_BIN)|Where-Object {$_}} }
    }
    if($useGpuBuild){
        $paths=$diagnostic.SearchPaths -join [Environment]::NewLine
        if($diagnostic.Ready){
            if(!$CheckOnly){Write-Host "CUDA DLL check passed. Search directories:`n$paths"}
        }else{
            Write-Warning "CUDA DLL check failed. The application may fall back to CPU. Search directories:`n$paths"
            if($diagnostic.MissingDlls){Write-Warning "Missing DLLs: $($diagnostic.MissingDlls -join ', ')"}
            foreach($failure in @($diagnostic.LoadFailures) + @($diagnostic.RegistrationErrors) | Where-Object {$_}){
                Write-Warning "$($failure.Name) $($failure.Path)$($failure.Directory) - $($failure.Error)"
            }
            if($diagnostic.ProbeError){Write-Warning $diagnostic.ProbeError}
            Write-Warning 'Use -CudaBin and -CudnnBin to select local DLL directories.'
        }
    }
    if($CheckOnly){
        [pscustomobject]@{ReadGroup=$group.GroupId;OriginalDatasets=$bindings;ApprovedRules=$rules;NewApprovalPerformed=$false;AnswerQualityVerified=$false;Build=$buildName;ConfiguredDevice=$configuredDevice;Executable=$exe;Cuda=$diagnostic}
        return
    }
    & $exe --workspace $workspace --document-id $group.DocumentId --dataset-id $group.GroupId --approved-read-group $manifestPath
} finally {
    $env:TXSEMANTICLAB_CUDA_BIN=$previousCudaBin
    $env:TXSEMANTICLAB_CUDNN_BIN=$previousCudnnBin
}
