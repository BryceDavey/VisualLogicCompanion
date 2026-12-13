<#
.SYNOPSIS
  Copies Visual Logic's protocol spec, code and fixtures into this repo, or with -Check fails if they differ.
.DESCRIPTION
  docs/companion-protocol.md is Visual Logic's docs/companion-protocol.md (the spec; Visual Logic's repo is private, so
  this copy is the public one), src/Protocol is its Data/Scripts/VisualLogic/Companion/Protocol, and
  tests/fixtures/<version> are its tests/companion-fixtures/<version>. Never edit the copies here: change Visual Logic, then run this.
  Fixtures of older versions stay here even when Visual Logic has them too; nothing is ever deleted.
#>
param(
    [string]$VisualLogic = (Join-Path $PSScriptRoot '..\..\VisualLogic'),
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
$pairs = @(
    @{ From = Join-Path $VisualLogic 'docs'; To = Join-Path $repo 'docs'; Filter = 'companion-protocol.md' }
    @{ From = Join-Path $VisualLogic 'VisualLogic\Data\Scripts\VisualLogic\Companion\Protocol'; To = Join-Path $repo 'src\Protocol'; Filter = '*.cs' }
)
foreach ($dir in Get-ChildItem (Join-Path $VisualLogic 'tests\companion-fixtures') -Directory) {
    $pairs += @{ From = $dir.FullName; To = Join-Path $repo ('tests\fixtures\' + $dir.Name); Filter = '*.txt' }
}
$different = @()
foreach ($p in $pairs) {
    if (-not (Test-Path $p.From)) { throw "Missing $($p.From): is -VisualLogic right?" }
    foreach ($f in Get-ChildItem $p.From -Filter $p.Filter -File) {
        $target = Join-Path $p.To $f.Name
        # code and the spec may differ in line endings only (git's autocrlf); fixtures must match byte for byte
        $same = (Test-Path $target) -and $(if ($f.Extension -eq '.cs' -or $f.Extension -eq '.md') {
            ([IO.File]::ReadAllText($f.FullName) -replace "`r`n", "`n") -eq ([IO.File]::ReadAllText($target) -replace "`r`n", "`n")
        } else { (Get-FileHash $f.FullName).Hash -eq (Get-FileHash $target).Hash })
        if ($same) { continue }
        if ($Check) { $different += $target; continue }
        New-Item -ItemType Directory -Force $p.To | Out-Null
        Copy-Item $f.FullName $target -Force
        Write-Host "updated $target"
    }
}
if ($Check -and $different.Count -gt 0) {
    $different | ForEach-Object { Write-Host "differs from Visual Logic: $_" }
    exit 1
}
if ($Check) { Write-Host 'Protocol spec, code and fixtures match Visual Logic.' }
