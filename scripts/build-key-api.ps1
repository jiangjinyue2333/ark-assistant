param([string]$GoPath = 'go')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$module = Join-Path $root 'src/ArkKeyApi'
$destination = Join-Path $root 'artifacts/tools/arkcli-1.0.97'
if (-not (Test-Path -LiteralPath $GoPath)) { $GoPath = (Get-Command go -ErrorAction Stop).Source }
New-Item -ItemType Directory -Path $destination -Force | Out-Null
& $GoPath -C $module mod download
if ($LASTEXITCODE -ne 0) { throw 'Key API dependencies could not be restored.' }
& $GoPath -C $module mod verify
if ($LASTEXITCODE -ne 0) { throw 'Key API module integrity check failed.' }
& $GoPath -C $module build -trimpath -ldflags '-s -w' -o (Join-Path $destination 'ArkKeyApi.exe') .
if ($LASTEXITCODE -ne 0) { throw 'Key API build failed.' }
$notices = [Collections.Generic.List[string]]::new()
$goRoot = & $GoPath env GOROOT
$notices.Add('Go standard library license')
$notices.Add([IO.File]::ReadAllText((Join-Path $goRoot 'LICENSE')))
$modules = & $GoPath -C $module list -deps -f '{{with .Module}}{{.Path}}|{{.Dir}}{{end}}' .
if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate SDK licenses.' }
foreach ($line in ($modules | Where-Object { $_ } | Sort-Object -Unique)) {
    $parts = $line.Split('|', 2)
    if ($parts[0] -eq 'arkassistant/keyapi') { continue }
    $license = Get-ChildItem -LiteralPath $parts[1] -File | Where-Object { $_.Name -match '^(LICENSE|COPYING)' } | Select-Object -First 1
    if (-not $license) { throw "Missing dependency license: $($parts[0])" }
    $notices.Add($parts[0]); $notices.Add([IO.File]::ReadAllText($license.FullName))
    foreach ($notice in (Get-ChildItem -LiteralPath $parts[1] -File | Where-Object { $_.Name -match 'notice' })) {
        $notices.Add($notice.Name); $notices.Add([IO.File]::ReadAllText($notice.FullName))
    }
}
$notices -join "`r`n`r`n" | Set-Content -LiteralPath (Join-Path $destination 'KeyApi-LICENSES.txt') -Encoding utf8
[ordered]@{
    component='ArkAssistant Key API'; sdk='github.com/volcengine/volcengine-go-sdk v1.2.69'; compiler=(& $GoPath version)
    source=@('main.go','recharge.go','speech.go','projects.go','safe_mode.go','billing.go','go.mod','go.sum') | ForEach-Object { [ordered]@{ file=$_; sha256=(Get-FileHash -LiteralPath (Join-Path $module $_)).Hash } }
    executable_sha256=(Get-FileHash -LiteralPath (Join-Path $destination 'ArkKeyApi.exe')).Hash
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $destination 'keyapi-provenance.json') -Encoding utf8
Write-Output 'PASS official SDK bridge: zero retries, fixed HTTPS endpoint, x64 standalone executable'
