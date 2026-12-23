param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [string]$Extractor = 'innounp.exe'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'verify-release.ps1') -Directory $ReleaseDirectory
if (-not (Get-Command $Extractor -ErrorAction SilentlyContinue)) { throw 'Install innounp 2.67 or newer, or supply -Extractor to inspect the finished installer.' }
$inspection = Join-Path $root ('artifacts\installer-payload-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $inspection -Force | Out-Null
try {
    & $Extractor -x -b -q -a "-d$inspection" $Installer
    if ($LASTEXITCODE -ne 0) { throw 'Cannot extract installer payload for independent verification.' }
    $expected = @{}
    foreach ($file in Get-ChildItem -LiteralPath $ReleaseDirectory -Recurse -File) {
        $expected['{app}/' + [IO.Path]::GetRelativePath($ReleaseDirectory, $file.FullName).Replace('\', '/')] = $file.FullName
    }
    $expected['{app}/installed.flag'] = Join-Path $PSScriptRoot 'installer\installed.flag'
    $expected['{tmp}/runtime.ps1'] = Join-Path $PSScriptRoot 'installer\runtime.ps1'
    $expected['{tmp}/runtime.json'] = Join-Path $PSScriptRoot 'installer\runtime.json'
    # innounp reconstructs install_script.iss from metadata; it is not an installed payload file.
    $files = @(Get-ChildItem -LiteralPath $inspection -Recurse -Force -File | Where-Object { $_.FullName -ne (Join-Path $inspection 'install_script.iss') })
    if ($files.Count -ne $expected.Count) { throw 'Installer contains an unexpected file count.' }
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($inspection, $file.FullName).Replace('\', '/')
        if (-not $expected.ContainsKey($relative) -or $file.Extension -eq '.pdb' -or
            (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $expected[$relative]).Hash) {
            throw "Installer payload mismatch: $relative"
        }
    }
    Write-Output "PASS installer payload: $($files.Count) exact files; no PDB, credentials, local data or runtime installers"
} finally {
    $allowed = [IO.Path]::GetFullPath((Join-Path $root 'artifacts')) + [IO.Path]::DirectorySeparatorChar
    $resolved = (Resolve-Path -LiteralPath $inspection).Path
    if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe installer inspection cleanup path.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
