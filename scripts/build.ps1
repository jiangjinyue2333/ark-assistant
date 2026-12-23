$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build-key-api.ps1')
& dotnet build (Join-Path $root 'src/ArkAssistant/ArkAssistant.csproj') -c Release --artifacts-path (Join-Path $root 'artifacts/build') --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
