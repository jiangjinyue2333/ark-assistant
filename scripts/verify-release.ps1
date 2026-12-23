param([Parameter(Mandatory)][string]$Directory, [string]$Version, [string]$ManifestPath)
$ErrorActionPreference = 'Stop'
$bundle = (Resolve-Path -LiteralPath $Directory).Path
if (-not $ManifestPath) {
    $ManifestPath = Join-Path (Split-Path -Parent $PSScriptRoot) ('artifacts/release-checks/' + (Split-Path -Leaf $bundle) + '/manifest.json')
}
$expected = @(
    'ArkAssistant.exe', 'ArkAssistant.dll', 'ArkAssistant.deps.json', 'ArkAssistant.runtimeconfig.json', 'LICENSE.txt',
    'tools/arkcli.exe', 'tools/LICENSE.txt', 'tools/ve.exe', 'tools/VE-LICENSE.txt',
    'tools/ArkKeyApi.exe', 'tools/KeyApi-LICENSES.txt'
)
$entries = @(Get-ChildItem -LiteralPath $bundle -Recurse -Force)
if ($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Release must not contain linked files or directories.' }
$files = @($entries | Where-Object { -not $_.PSIsContainer })
$actual = @($files | ForEach-Object { [IO.Path]::GetRelativePath($bundle, $_.FullName).Replace('\', '/') })
if ($actual.Count -ne $expected.Count -or (Compare-Object $expected $actual) -or
    @($entries | Where-Object { $_.PSIsContainer -and [IO.Path]::GetRelativePath($bundle, $_.FullName) -ne 'tools' }).Count) {
    throw 'Release file set differs from the approved application, tools and licenses; documents, build metadata, symbols and local data are excluded.'
}
$manifest = @(Get-Content -Raw -LiteralPath $ManifestPath | ConvertFrom-Json)
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $manifest) {
    $relative = ([string]$entry.file).Replace('\', '/')
    if ($expected -notcontains $relative -or -not $seen.Add($relative)) { throw 'Manifest contains an unexpected or duplicate file.' }
    $file = Get-Item -LiteralPath (Join-Path $bundle $relative)
    if ($file.Length -le 0 -or $file.Length -ne $entry.bytes -or $entry.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $entry.sha256) { throw "Manifest mismatch: $relative" }
}
if ($seen.Count -ne $expected.Count) { throw 'Manifest coverage is incomplete.' }

$runtime = (Get-Content -Raw -LiteralPath (Join-Path $bundle 'ArkAssistant.runtimeconfig.json') | ConvertFrom-Json).runtimeOptions
$frameworks = @($runtime.frameworks)
if ($runtime.includedFrameworks -or $runtime.tfm -ne 'net10.0' -or $frameworks.Count -ne 2 -or
    (Compare-Object @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') @($frameworks.name)) -or
    @($frameworks | Where-Object { $_.version -notmatch '^10\.0\.\d+$' }).Count) { throw 'Runtime contract must be framework-dependent .NET 10 Windows Desktop.' }
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $bundle 'ArkAssistant.dll'))
$expectedVersion = if ($Version -match '^\d+\.\d+$') { "$Version.0" } else { $Version }
if ($assembly.Name -ne 'ArkAssistant' -or ($expectedVersion -and $assembly.Version.ToString(3) -ne $expectedVersion)) { throw 'Application version or identity mismatch.' }

foreach ($name in @('ArkAssistant.exe', 'tools/arkcli.exe', 'tools/ve.exe', 'tools/ArkKeyApi.exe')) {
    $stream = [IO.File]::OpenRead((Join-Path $bundle $name))
    $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw "Expected a PE executable: $name" }
        $stream.Position = 0x3C
        $offset = $reader.ReadInt32()
        if ($offset -lt 64 -or $offset -gt $stream.Length - 24) { throw "Invalid PE header: $name" }
        $stream.Position = $offset
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw "Expected x64 PE executable: $name" }
    } finally { $reader.Dispose() }
}
$checks = Split-Path -Parent $ManifestPath
$provenance = Get-Content -Raw -LiteralPath (Join-Path $checks 'tools/provenance.json') | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $bundle 'tools/arkcli.exe') -Algorithm SHA256).Hash -ne $provenance.executable_sha256) { throw 'Official tool provenance hash mismatch.' }
foreach ($pair in @(@('ve.exe','ve-provenance.json'), @('ArkKeyApi.exe','keyapi-provenance.json'))) {
    $toolManifest = Get-Content -Raw -LiteralPath (Join-Path $checks ('tools/' + $pair[1])) | ConvertFrom-Json
    if ((Get-FileHash -LiteralPath (Join-Path $bundle ('tools/' + $pair[0]))).Hash -ne $toolManifest.executable_sha256) { throw 'Key tool provenance hash mismatch.' }
}
$displayVersion = if ($Version) { $Version } else { $assembly.Version.ToString(3) }
Write-Output "PASS release directory: $displayVersion, $($files.Count) files, complete manifest, x64, no runtime/PDB/local data"
