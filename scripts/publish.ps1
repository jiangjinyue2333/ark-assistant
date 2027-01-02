param([string]$Version = '0.7.1', [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+(?:\.\d+)?$') { throw 'Use an explicit two- or three-part version.' }
$configured = [xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))
if ($Version -ne $configured.Project.PropertyGroup.Version) { throw 'Update the source and documentation version before publishing a different version.' }
& (Join-Path $PSScriptRoot 'build.ps1')
$tools = Join-Path $root 'artifacts/tools/arkcli-1.0.97'
if (-not (Test-Path -LiteralPath (Join-Path $tools 'provenance.json'))) { throw 'Run scripts/prepare-tools.ps1 first.' }
$provenance = Get-Content -Raw -LiteralPath (Join-Path $tools 'provenance.json') | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $tools 'arkcli.exe')).Hash -ne $provenance.executable_sha256) { throw 'Tool hash mismatch.' }
$release = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root "releases/ArkAssistant-$Version-win-x64-$(Get-Date -Format yyyyMMdd-HHmmss)" }
if (Test-Path -LiteralPath $release) { throw 'Release output already exists; do not overwrite an earlier candidate.' }
$checks = Join-Path (Join-Path $root 'artifacts/release-checks') (Split-Path -Leaf $release)
New-Item -ItemType Directory -Path (Join-Path $checks 'tools') -Force | Out-Null
& dotnet publish (Join-Path $root 'src/ArkAssistant/ArkAssistant.csproj') -c Release -r win-x64 --artifacts-path (Join-Path $root 'artifacts/build') --self-contained false -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version -o $release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $release 'LICENSE.txt')
New-Item -ItemType Directory -Path (Join-Path $release 'tools') -Force | Out-Null
foreach ($name in @('arkcli.exe','LICENSE.txt','ve.exe','VE-LICENSE.txt','ArkKeyApi.exe','KeyApi-LICENSES.txt')) {
    Copy-Item -LiteralPath (Join-Path $tools $name) -Destination (Join-Path $release 'tools') -Exclude '*.pdb'
}
foreach ($name in @('provenance.json','ve-provenance.json','keyapi-provenance.json')) {
    Copy-Item -LiteralPath (Join-Path $tools $name) -Destination (Join-Path $checks 'tools')
}
$published = Get-ChildItem -LiteralPath $release -Recurse -File
$forbidden = $published | Where-Object { $_.Name -match '(?i)\.pdb$|^(coreclr|hostfxr|hostpolicy|clrjit)\.dll$|^System\..*\.dll$|runtime.*\.(exe|msi)$|\.(zip|7z|tgz)$|^(settings\.json|keys\.dpapi)$' }
if ($forbidden) { throw 'Forbidden runtime, symbol, archive or local credential artifact in release.' }
$runtime = Get-Content -Raw -LiteralPath (Join-Path $release 'ArkAssistant.runtimeconfig.json') | ConvertFrom-Json
if ($runtime.runtimeOptions.includedFrameworks -or -not $runtime.runtimeOptions.frameworks) { throw 'Release must be framework-dependent.' }
$manifest = $published | ForEach-Object { [ordered]@{ file=[IO.Path]::GetRelativePath($release, $_.FullName); bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName).Hash } }
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $checks 'manifest.json') -Encoding utf8
& (Join-Path $PSScriptRoot 'verify-release.ps1') -Directory $release -Version $Version
Write-Output "PASS framework-dependent application files (no archive/PDB/runtime): $release"
