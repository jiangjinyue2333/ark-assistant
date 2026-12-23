param([string]$Archive)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $root 'artifacts/tools/arkcli-1.0.97'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$metadata = Invoke-RestMethod 'https://registry.npmjs.org/@volcengine%2fark-cli-win32-x64/1.0.97'
if (-not $Archive) {
    $Archive = Join-Path $destination 'official-package.tgz'
    Invoke-WebRequest -Uri $metadata.dist.tarball -OutFile $Archive
}
$digest = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($Archive)))
if ($metadata.dist.integrity -ne "sha512-$digest") { throw 'Official package integrity mismatch.' }
& tar -xzf $Archive -C $destination package/bin/arkcli-windows-amd64.exe package/LICENSE
if ($LASTEXITCODE -ne 0) { throw 'Official package extraction failed.' }
Copy-Item -LiteralPath (Join-Path $destination 'package/bin/arkcli-windows-amd64.exe') -Destination (Join-Path $destination 'arkcli.exe') -Force
Copy-Item -LiteralPath (Join-Path $destination 'package/LICENSE') -Destination (Join-Path $destination 'LICENSE.txt') -Force
$manifest = [ordered]@{ package=$metadata.name; version=$metadata.version; source=$metadata.dist.tarball; integrity=$metadata.dist.integrity; executable_sha256=(Get-FileHash -LiteralPath (Join-Path $destination 'arkcli.exe') -Algorithm SHA256).Hash }
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'provenance.json') -Encoding utf8
Write-Output "Verified official Ark CLI 1.0.97: $destination"
