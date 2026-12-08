[CmdletBinding()]
param([switch]$Gpu,[switch]$CheckOnly)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$workspace=Join-Path $repo 'Data/approved/article50-20261113'
$manifest=Get-Content -LiteralPath (Join-Path $workspace 'approved.json') -Raw -Encoding UTF8|ConvertFrom-Json
if (!$manifest.Ready -or $manifest.ApprovedRules -ne 9) { throw 'Approved article50 workspace is not ready.' }
foreach($property in $manifest.BoundFileHashes.PSObject.Properties){
    $file=Join-Path $manifest.CandidatePackage $property.Name
    if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $property.Value){throw 'Reviewed package changed; review is required.'}
}
$workflowRoot=Join-Path $workspace 'Data/RDF/Workflow'
$pointers=@(Get-ChildItem -LiteralPath $workflowRoot -Recurse -Filter current.json -File)
if($pointers.Count -ne 1){throw 'Expected one approved dataset pointer.'}
$generation=Get-Content -LiteralPath $pointers[0].FullName -Raw -Encoding UTF8|ConvertFrom-Json
$statePath=Join-Path $pointers[0].DirectoryName ("versions/"+$generation+"/state.json")
$state=Get-Content -LiteralPath $statePath -Raw -Encoding UTF8|ConvertFrom-Json
if($generation -ne $manifest.ApprovalGeneration -or $state.DatasetId -ne $manifest.DatasetId -or @($state.Candidates).Count -ne 9 -or @($state.Candidates | Where-Object {$_.Status -ne 'Approved' -or $_.NeedsSourceRefresh}).Count -ne 0){throw 'Approval state changed; recheck the current dataset.'}
$binary=if($Gpu){'src/TxSemanticLab.App.Win/bin/contract-verification/Release/TxSemanticLab.App.Win.exe'}else{'src/TxSemanticLab.App.Win/bin/Release/net10.0-windows/TxSemanticLab.App.Win.exe'}
$exe=Join-Path $repo $binary
if(!(Test-Path -LiteralPath $exe)){throw 'Build the approved-contract executable first. See approval report.'}
if($CheckOnly){[pscustomobject]@{Workspace=$workspace;Executable=$exe;Dataset=$manifest.DatasetId;ApprovedRules=9;AnswerQualityVerified=$manifest.AnswerQualityVerified};return}
if($Gpu -and $env:CUDA_PATH){$env:PATH="$(Join-Path $env:CUDA_PATH 'bin/x64');$env:PATH"}
& $exe --workspace $workspace --document-id $manifest.DocumentId --dataset-id $manifest.DatasetId
