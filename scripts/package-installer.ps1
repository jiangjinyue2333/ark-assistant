param(
    [string]$ReleaseDirectory,
    [string]$Compiler = 'ISCC.exe',
    [string]$Extractor = 'innounp.exe'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$installer = Join-Path $PSScriptRoot 'installer'
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+(?:\.\d+)?$') { throw 'Invalid application version.' }
if (-not (Get-Command $Compiler -ErrorAction SilentlyContinue)) { throw 'Inno Setup compiler not found.' }
if (-not (Get-Command $Extractor -ErrorAction SilentlyContinue)) { throw 'innounp 2.67 or newer is required to verify the finished installer.' }
if (-not $ReleaseDirectory) {
    $ReleaseDirectory = Join-Path $root "artifacts/installer-input/ArkAssistant-$version-win-x64-$(Get-Date -Format yyyyMMdd-HHmmss)"
    & (Join-Path $PSScriptRoot 'publish.ps1') -Version $version -OutputDirectory $ReleaseDirectory
}
$ReleaseDirectory = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
& (Join-Path $PSScriptRoot 'verify-release.ps1') -Directory $ReleaseDirectory -Version $version

$runtime = Get-Content -Raw -LiteralPath (Join-Path $installer 'runtime.json') | ConvertFrom-Json
$metadata = Invoke-RestMethod -Uri 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json' -TimeoutSec 30 -MaximumRetryCount 2 -RetryIntervalSec 2
$official = @($metadata.releases | Where-Object { $_.windowsdesktop.version -eq $runtime.version } | ForEach-Object { $_.windowsdesktop.files } | Where-Object { $_.rid -eq 'win-x64' -and $_.name -like '*.exe' })
if ($official.Count -ne 1 -or $official[0].url -cne $runtime.url -or $official[0].hash -ne $runtime.sha512) { throw 'Pinned runtime does not match official Microsoft metadata.' }
$cache = Join-Path $root 'artifacts\installer-runtime'
New-Item -ItemType Directory -Path $cache -Force | Out-Null
$runtimeFile = Join-Path $cache ("windowsdesktop-runtime-{0}-win-x64.exe" -f $runtime.version)
if (-not (Test-Path -LiteralPath $runtimeFile)) {
    $partial = $runtimeFile + '.partial'
    Invoke-WebRequest -Uri $runtime.url -OutFile $partial -TimeoutSec 300
    . (Join-Path $installer 'runtime.ps1')
    Assert-RuntimePackage $partial $runtime
    Move-Item -LiteralPath $partial -Destination $runtimeFile
}
. (Join-Path $installer 'runtime.ps1')
Assert-RuntimePackage $runtimeFile $runtime

$stamp = Get-Date -Format yyyyMMdd-HHmmss
$name = "ArkAssistant-$version-win-x64-Setup-$stamp"
$output = Join-Path $root ('releases\' + $name)
if (Test-Path -LiteralPath $output) { throw 'Installer output already exists.' }
New-Item -ItemType Directory -Path $output | Out-Null
$fileVersion = ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $ReleaseDirectory 'ArkAssistant.dll'))).Version.ToString(4)
& $Compiler "/DReleaseDir=$ReleaseDirectory" "/DAppVersion=$version" "/DFileVersion=$fileVersion" "/DOutputDir=$output" "/DOutputName=$name" "/DRuntimeVersion=$($runtime.version)" "/DRuntimeUrl=$($runtime.url)" "/DRuntimeSha256=$($runtime.sha256)" (Join-Path $installer 'ArkAssistant.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$setup = Join-Path $output ($name + '.exe')
if (-not (Test-Path -LiteralPath $setup) -or (Get-Item -LiteralPath $setup).Length -eq 0) { throw 'Installer output is missing.' }
if (Get-ChildItem -LiteralPath $output -Recurse -File -Filter '*.pdb') { throw 'Debug symbols are forbidden.' }
& (Join-Path $PSScriptRoot 'verify-installer.ps1') -Installer $setup -ReleaseDirectory $ReleaseDirectory -Extractor $Extractor
[ordered]@{ file=[IO.Path]::GetFileName($setup); bytes=(Get-Item -LiteralPath $setup).Length; sha256=(Get-FileHash -LiteralPath $setup).Hash; version=$version; runtime=$runtime } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $root "artifacts/$name-manifest.json") -Encoding utf8
Remove-Item -LiteralPath $runtimeFile
if (Test-Path -LiteralPath ($runtimeFile + '.partial')) { Remove-Item -LiteralPath ($runtimeFile + '.partial') }
Write-Output "PASS installer: $setup"
