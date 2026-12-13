<#
  Builds the release: one self-contained exe for 64-bit Windows (nothing to install), plus the two files the update check
  reads, all in out/release:
    VisualLogicCompanion.exe   the app
    SHA256SUMS.txt             its SHA-256; the app refuses an update whose hash doesn't match
    companion-release.json     the version, protocol and capabilities this release knows (spec section 12)
  Upload all three to a GitHub release tagged v<version>.
  Usage: tools/publish.ps1 [-NoTrim]
#>
param([switch]$NoTrim)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src/VisualLogicCompanion/VisualLogicCompanion.csproj'
$out = Join-Path $root 'out/release'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }

$trim = if ($NoTrim) { 'false' } else { 'true' }
dotnet publish $proj -c Release -r win-x64 --self-contained true -o $out --nologo -v q `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=$trim -p:DebugType=none -p:GenerateDocumentationFile=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Get-ChildItem $out | Where-Object { $_.Name -ne 'VisualLogicCompanion.exe' } | Remove-Item -Recurse -Force

$exe = Join-Path $out 'VisualLogicCompanion.exe'
$version = [regex]::Match((& $exe --version), '\d+\.\d+\.\d+').Value
if (-not $version) { throw 'the exe did not report its version' }
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $out 'SHA256SUMS.txt'), "$hash  VisualLogicCompanion.exe`n")

# what this release can do, from the code itself
$caps = Select-String -Path (Join-Path $root 'src/VisualLogicCompanion/Compatibility.cs') -Pattern 'KnownModCapabilities' -Context 0,1 |
    ForEach-Object { $_.Context.PostContext } | Select-String -Pattern '"([a-z.]+)"' -AllMatches |
    ForEach-Object { $_.Matches } | ForEach-Object { '"' + $_.Groups[1].Value + '"' }
$envelope = Get-Content (Join-Path $root 'src/Protocol/Envelope.cs') -Raw
$major = [regex]::Match($envelope, 'Major\s*=\s*(\d+)').Groups[1].Value
$minor = [regex]::Match($envelope, 'Minor\s*=\s*(\d+)').Groups[1].Value
$meta = "{`"version`":`"$version`",`"protocol`":`"$major.$minor`",`"majors`":[$major],`"capabilities`":[" + ($caps -join ',') + "]}`n"
[IO.File]::WriteAllText((Join-Path $out 'companion-release.json'), $meta)

$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Output "VisualLogicCompanion $version, $size MB, trimmed: $trim"
Write-Output $meta.Trim()
