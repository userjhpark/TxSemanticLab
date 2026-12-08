# Local-only relocation. Preserve the source mirror, target Git history and target working files.
[CmdletBinding()]
param(
    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$TargetRoot = 'E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$source = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
$target = [IO.Path]::GetFullPath($TargetRoot).TrimEnd('\')
if ($source -eq $target -or $target.StartsWith($source + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Use a separate explicit destination.' }
if (!(Test-Path -LiteralPath (Join-Path $source 'TxSemanticLab.sln'))) { throw 'Completed source solution missing.' }
if (!(Test-Path -LiteralPath (Join-Path $target '.git'))) { throw 'Expected existing destination Git repository.' }
if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Destination root must be an ordinary directory.' }
foreach ($name in @('src','tests','docs','tools','Data','Models','sources')) {
    if (Test-Path -LiteralPath (Join-Path $target $name)) { throw "Destination already contains $name; do not overwrite an earlier migration." }
}
$migration = Join-Path $target ('Data/migration/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$backup = Join-Path $migration 'previous-root'
New-Item -ItemType Directory -Path $backup -Force | Out-Null
Get-ChildItem -LiteralPath $target -File -Force | Copy-Item -Destination $backup
& git -C $target status --porcelain=v1 | Set-Content (Join-Path $migration 'previous-git-status.txt') -Encoding utf8
& git -C $target diff --binary | Set-Content (Join-Path $migration 'previous-working-diff.patch') -Encoding utf8
# Protect private data before copying it into a repository with an existing public remote.
Add-Content -LiteralPath (Join-Path $target '.gitignore') -Value ("`n# Local TxSemanticLab research data`n" + (Get-Content -LiteralPath (Join-Path $source '.gitignore') -Raw)) -Encoding utf8
foreach ($name in @('TxSemanticLab.Core','TxSemanticLab.App.Base','TxSemanticLab.App.Win','TxSemanticLab.Test.Win')) {
    $oldPath = [IO.Path]::GetFullPath((Join-Path $target $name))
    $backupPath = [IO.Path]::GetFullPath((Join-Path $backup $name))
    if (!$oldPath.StartsWith($target + '\',[StringComparison]::OrdinalIgnoreCase) -or !$backupPath.StartsWith($target + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Backup move escaped destination root.' }
    if (Test-Path -LiteralPath $oldPath) { Move-Item -LiteralPath $oldPath -Destination $backupPath }
}
$copied = @()
foreach ($name in @('src','tests','docs','tools','Data','Models','sources')) {
    Write-Output "Copying $name locally..."
    $from = Join-Path $source $name
    $to = Join-Path $target $name
    & robocopy $from $to /E /XJ /XD bin obj __pycache__ /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NFL /NDL /NP /NJH /NJS "/LOG:$(Join-Path $migration ($name + '-copy.log'))" | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copy failed: $name; see local migration log." }
    $copied += $name
}
foreach ($name in @('Directory.Build.props','TxSemanticLab.sln','README.md')) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination (Join-Path $target $name)
}
Write-Output 'Verifying copied source, data and model hashes...'
$verified = 0
foreach ($name in $copied) {
    $from = Join-Path $source $name
    foreach ($file in Get-ChildItem -LiteralPath $from -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath($source,$file.FullName)
        if ($relative -match '\\(bin|obj|__pycache__)\\') { continue }
        $destination = Join-Path $target $relative
        if (!(Test-Path -LiteralPath $destination) -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) { throw "Copied file mismatch: $relative" }
        $verified++
    }
}
# Recreate model junctions against the NEW root, never the old mirror.
$links = @()
foreach ($link in Get-ChildItem -LiteralPath (Join-Path $source 'Data') -Directory -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
    if ($link.Name -ne 'Models' -or $link.Target -ne (Join-Path $source 'Models')) { throw 'Unexpected source link; resolve it explicitly.' }
    $relative = [IO.Path]::GetRelativePath($source,$link.FullName)
    New-Item -ItemType Junction -Path (Join-Path $target $relative) -Target (Join-Path $target 'Models') | Out-Null
    $links += $relative
}
# Raw historical reports/gold/references remain byte-identical. Only operational pointers change.
$rebased = @()
$names = @('latest-run.json','latest-selection-probe.json','latest-latency-probe.json','baseline.json','demo.json')
$escapedOld = $source.Replace('\','\\')
$escapedNew = $target.Replace('\','\\')
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $target 'Data') -Recurse -File -Filter *.json | Where-Object { $_.Name -in $names -and !$_.FullName.StartsWith($migration + '\',[StringComparison]::OrdinalIgnoreCase) }) {
    $text = [IO.File]::ReadAllText($file.FullName)
    $updated = $text.Replace($escapedOld,$escapedNew).Replace($source,$target)
    if ($updated -cne $text) {
        $relative = [IO.Path]::GetRelativePath($target,$file.FullName)
        $saved = Join-Path $migration ('original-pointers/' + $relative)
        New-Item -ItemType Directory -Path (Split-Path -Parent $saved) -Force | Out-Null
        [IO.File]::WriteAllText($saved,$text)
        [IO.File]::WriteAllText($file.FullName,$updated)
        $rebased += $relative
    }
}
[xml]$slnx = Get-Content -LiteralPath (Join-Path $target 'TxSemanticLab.slnx') -Raw
foreach ($project in $slnx.Solution.Folder.Project) {
    $prefix = if ($project.Path.StartsWith('TxSemanticLab.Test.Win/')) { 'tests/' } else { 'src/' }
    $project.Path = $prefix + $project.Path
}
$slnx.Save((Join-Path $target 'TxSemanticLab.slnx'))
Add-Content -LiteralPath (Join-Path $target 'AGENTS.md') -Encoding utf8 -Value @"

## Current working root and approved research direction (2026-11-12)
- Active ROOT: $target. Use src/, tests/, docs/, tools/, Data/, Models/.
- Implementation is already present. Read docs/Next-session.md and docs/Implementation-status.md for current status; PLANS.md is the historical design baseline.
- Keep the existing PDF chunking. Compare simple RAG with RDF/RDFS/OWL; semantic-web superiority is a hypothesis until verified with approved facts.
- Preserve original sources/ references and private data locally. Do not upload or commit private PDFs, extracted text, questions, Data/, or Models/.
- Keep the four projects and existing reference directions. Do not stage, commit or push without a user request.
"@
@{ SourceRoot=$source; ActiveRoot=$target; PreviousRootBackup=$backup; CopiedFolders=$copied; VerifiedFiles=$verified; NewModelLinks=$links; RebasedPointers=$rebased; SourceMirrorPreserved=$true; HistoricalReportsPreserved=$true; GitHistoryPreserved=$true; CommittedOrPushed=$false } |
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $migration 'migration.json') -Encoding utf8
Write-Output "Migration copy verified: $verified files. Active root: $target"
