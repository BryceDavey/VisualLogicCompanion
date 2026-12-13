<#
  Prints one version's section of CHANGELOG.md (the text under "## <version>", without the heading), for the
  release notes the app's update box shows. Fails if the changelog has no section for that version.
  Usage: tools/release-notes.ps1 -Version 0.1.0
#>
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
$lines = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '..\CHANGELOG.md'))
$out = New-Object System.Collections.Generic.List[string]
$inside = $false
foreach ($line in $lines) {
    if ($line -match '^## ') {
        if ($inside) { break }
        $inside = $line -match ('^## v?' + [regex]::Escape($Version) + '(\s|$)')
        continue
    }
    if ($inside) { $out.Add($line) }
}
if (-not $inside -and $out.Count -eq 0) { throw "CHANGELOG.md has no section for $Version" }
($out -join "`n").Trim()
