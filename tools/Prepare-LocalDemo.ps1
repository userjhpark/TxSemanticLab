# Prepare an isolated PRIVATE demo from a completed local evaluation. No network or approval changes.
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$')]
    [string]$Name = ('stage12-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [string]$RunPointer = ''
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$allowedSource = [IO.Path]::GetFullPath((Join-Path $repo 'Data/verification'))
if (!$RunPointer) { $RunPointer = Join-Path $allowedSource 'evaluation-stage11/supplied/latest-run.json' }
$pointerPath = (Resolve-Path -LiteralPath $RunPointer).Path
if (!$pointerPath.StartsWith($allowedSource + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Select a completed supplied-question evaluation pointer under local Data/verification.'
}
$run = Get-Content -LiteralPath $pointerPath -Raw | ConvertFrom-Json
$source = (Resolve-Path -LiteralPath $run.Directory).Path
if (!$source.StartsWith($allowedSource + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Source escaped the local evaluation directory.' }
$report = Get-Content -LiteralPath (Join-Path $source 'Data/Results/results.json') -Raw | ConvertFrom-Json
if (@($report.Observations).Count -ne (@($report.Suite.Cases).Count * @($report.Configurations).Count * $report.Repetitions)) { throw 'Evaluation checkpoint is incomplete.' }
$execution = @($report.Observations | Where-Object { $null -ne $_.Execution })[0].Execution
$datasetId = $execution.Scope.DatasetId
$sourceData = Join-Path $source 'Data'
$workflowPointers = @(Get-ChildItem -LiteralPath (Join-Path $sourceData 'RDF/Workflow') -Recurse -Filter current.json -File)
if ($workflowPointers.Count -ne 1) { throw 'This helper requires the single-dataset supplied-question workspace.' }
$generation = Get-Content -LiteralPath $workflowPointers[0].FullName -Raw | ConvertFrom-Json
if ($generation -ne $report.ApprovalGeneration -or $generation -notmatch '^[a-f0-9]{32}$') { throw 'Approval input changed since evaluation.' }
$statePath = Join-Path $workflowPointers[0].DirectoryName "versions/$generation/state.json"
$state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
if ($state.DatasetId -ne $datasetId -or @($state.Candidates | Where-Object { $_.Status -eq 'Approved' }).Count -ne 0) {
    throw 'Expected the unchanged private dataset with zero approved facts; do not substitute a synthetic approval.'
}
$modelRoot = (Resolve-Path -LiteralPath (Join-Path $repo 'Models')).Path
foreach ($model in @('Qwen3-1.7B', 'Phi4Mini')) {
    if (!(Test-Path -LiteralPath (Join-Path $modelRoot "$model/genai_config.json"))) { throw "Missing prepared local model: $model" }
}
$demoRoot = [IO.Path]::GetFullPath((Join-Path $repo 'Data/demos'))
$target = [IO.Path]::GetFullPath((Join-Path $demoRoot $Name))
if (!$target.StartsWith($demoRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Destination escaped Data/demos.' }
if (Test-Path -LiteralPath $target) { throw 'Use a new demo name. Existing results are never overwritten.' }

function Get-TreeHashes([string]$Directory) {
    $files = @(Get-ChildItem -LiteralPath $Directory -Recurse -Force -File | Sort-Object FullName)
    foreach ($file in $files) {
        [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($Directory, $file.FullName); Sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
    }
}
$mappings = @(
    @{ Source = (Join-Path $sourceData 'Documents'); Destination = (Join-Path $target 'Data/Documents') },
    @{ Source = (Join-Path $sourceData 'Index'); Destination = (Join-Path $target 'Data/Index/PdfSearch') },
    @{ Source = (Join-Path $sourceData 'RDF'); Destination = (Join-Path $target 'Data/RDF') }
)
foreach ($mapping in $mappings) {
    if (@(Get-ChildItem -LiteralPath $mapping.Source -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) { throw 'Source data must be ordinary local files, not links.' }
    $mapping.Before = @(Get-TreeHashes $mapping.Source)
}
New-Item -ItemType Directory -Path (Join-Path $target 'Data/Index'), (Join-Path $target 'Config') | Out-Null
foreach ($mapping in $mappings) {
    Copy-Item -LiteralPath $mapping.Source -Destination $mapping.Destination -Recurse
    $before = ConvertTo-Json -InputObject $mapping.Before -Compress
    $copy = ConvertTo-Json -InputObject @(Get-TreeHashes $mapping.Destination) -Compress
    $after = ConvertTo-Json -InputObject @(Get-TreeHashes $mapping.Source) -Compress
    if ($before -cne $copy -or $before -cne $after) { throw 'Copy validation failed. Partial workspace is not marked ready; source data was not edited.' }
}
# Models are public, already verified local assets; use a junction to avoid duplicating gigabytes.
New-Item -ItemType Junction -Path (Join-Path $target 'Models') -Target $modelRoot | Out-Null
@{ SchemaVersion = 1; Model = 'Qwen3'; Device = 'Cpu'; Search = 'SQLite' } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $target 'Config/settings.json') -Encoding utf8
$manifest = [ordered]@{
    Ready = $true; PrivateData = $true; Workspace = $target; SourceEvaluation = $source
    DocumentId = $report.DocumentId; DatasetId = $datasetId; SnapshotId = $report.SnapshotId
    FileSha256 = $report.FileSha256; SourceIndexGeneration = $report.IndexGeneration
    SourceCorpusFingerprint = $report.CorpusFingerprint; ApprovalGeneration = $report.ApprovalGeneration
    ApprovedCompanyRules = 0; CandidateRules = @($state.Candidates).Count
    SourceFilesUnchanged = $true; CopiedDataHashesVerified = $true; ModelLinkTarget = $modelRoot
    DefaultDevice = 'CPU'; AnswerQualityVerified = $false
    Note = 'PRIVATE: original-PDF evaluation copy; no new registration, indexing, approval or inference. Demonstrate observed failures and RDF absence honestly.'
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $target 'demo.json') -Encoding utf8
[pscustomobject]$manifest
