$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root 'artifacts/tools/ve-2.0.8'
$destination = Join-Path $root 'artifacts/tools/arkcli-1.0.97'
$source = 'https://github.com/volcengine/volcengine-cli/releases/download/v2.0.8/volcengine-cli_2.0.8_windows_amd64.zip'
$expected = 'd253113bf245b461243401bb519ee6bda597f52a8e6d8c51a27c5aeeb9e77368'
New-Item -ItemType Directory -Path $cache, $destination -Force | Out-Null
$archive = Join-Path $cache 'official-package.zip'
if (-not (Test-Path -LiteralPath $archive)) { Invoke-WebRequest -Uri $source -OutFile $archive }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Official VE package integrity mismatch.' }
Expand-Archive -LiteralPath $archive -DestinationPath $cache -Force
Copy-Item -LiteralPath (Join-Path $cache 've.exe') -Destination (Join-Path $destination 've.exe') -Force
Copy-Item -LiteralPath (Join-Path $cache 'LICENSE.txt') -Destination (Join-Path $destination 'VE-LICENSE.txt') -Force
[ordered]@{ version='2.0.8'; source=$source; archive_sha256=$expected; executable_sha256=(Get-FileHash -LiteralPath (Join-Path $destination 've.exe')).Hash } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 've-provenance.json') -Encoding utf8
& (Join-Path $PSScriptRoot 'build-key-api.ps1')
