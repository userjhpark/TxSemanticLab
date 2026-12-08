[CmdletBinding()]
param([switch]$CheckOnly, [string]$Package='Data/reviews/article45-conditions-20261113-v3')
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$reviewRoot=[IO.Path]::GetFullPath((Join-Path $repo 'Data/reviews'))
$root=[IO.Path]::GetFullPath((Join-Path $repo $Package))
if (!$root.StartsWith($reviewRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {throw 'Use a private local Data/reviews package.'}
$verification=Get-Content (Join-Path $root 'verification.json') -Raw -Encoding UTF8|ConvertFrom-Json
$bundle=Get-Content (Join-Path $root 'review-package.json') -Raw -Encoding UTF8|ConvertFrom-Json
$page=Join-Path $root 'index.html'
if(!(Test-Path -LiteralPath $page) -or $verification.ApprovedRules -ne 0 -or $verification.PendingRules -ne $bundle.Rules.Count){throw 'Expected local unapproved review package not ready.'}
if($CheckOnly){[pscustomobject]@{Review=$page;Pending=$verification.PendingRules;Approved=$verification.ApprovedRules;ChunkCount=$verification.ChunkCount};return}
Start-Process -FilePath $page
