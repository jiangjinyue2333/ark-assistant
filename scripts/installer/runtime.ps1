param([ValidateSet('Check','Verify')][string]$Mode, [string]$PackagePath)
$ErrorActionPreference = 'Stop'

function Test-X64Image([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.BaseStream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) { return $false }
        $reader.BaseStream.Position = 0x3C
        $offset = $reader.ReadInt32()
        if ($offset -lt 64 -or $offset -gt $reader.BaseStream.Length - 24) { return $false }
        $reader.BaseStream.Position = $offset
        return $reader.ReadUInt32() -eq 0x4550 -and $reader.ReadUInt16() -eq 0x8664
    } finally { $reader.Dispose() }
}

function Test-DesktopRuntimeRoot([string]$Root) {
    if (-not $Root -or -not (Test-X64Image (Join-Path $Root 'dotnet.exe'))) { return $false }
    $desktop = Join-Path $Root 'shared\Microsoft.WindowsDesktop.App'
    if (-not (Test-Path -LiteralPath $desktop -PathType Container)) { return $false }
    foreach ($version in Get-ChildItem -LiteralPath $desktop -Directory) {
        if ($version.Name -notmatch '^10\.0\.\d+$') { continue }
        $config = Join-Path $version.FullName 'Microsoft.WindowsDesktop.App.runtimeconfig.json'
        if (-not (Test-Path -LiteralPath $config) -or
            -not (Test-Path -LiteralPath (Join-Path $version.FullName 'System.Windows.Forms.dll'))) { continue }
        $required = (Get-Content -Raw -LiteralPath $config | ConvertFrom-Json).runtimeOptions.framework
        if ($required.name -ne 'Microsoft.NETCore.App' -or $required.version -notmatch '^10\.0\.\d+$') { continue }
        $core = Join-Path $Root 'shared\Microsoft.NETCore.App'
        if (-not (Test-Path -LiteralPath $core)) { continue }
        foreach ($coreVersion in Get-ChildItem -LiteralPath $core -Directory) {
            if ($coreVersion.Name -match '^10\.0\.\d+$' -and [version]$coreVersion.Name -ge [version]$required.version -and
                (Test-X64Image (Join-Path $coreVersion.FullName 'coreclr.dll'))) { return $true }
        }
    }
    return $false
}

function Test-DesktopRuntime {
    $registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry32')
    try {
        $key = $registry.OpenSubKey('SOFTWARE\dotnet\Setup\InstalledVersions\x64')
        $registered = if ($key) { try { $key.GetValue('InstallLocation') } finally { $key.Dispose() } }
    } finally { $registry.Dispose() }
    # Match the x64 apphost search order; an existing override must not be masked by another installation.
    foreach ($root in @($env:DOTNET_ROOT_X64, $env:DOTNET_ROOT, $registered, (Join-Path $env:ProgramW6432 'dotnet'))) {
        if (-not $root) { continue }
        $fxr = Join-Path $root 'host\fxr'
        if (-not (Test-Path -LiteralPath $fxr -PathType Container)) { continue }
        $hostExists = @(Get-ChildItem -LiteralPath $fxr -Directory | Where-Object { Test-X64Image (Join-Path $_.FullName 'hostfxr.dll') }).Count -gt 0
        if ($hostExists) { return Test-DesktopRuntimeRoot $root }
    }
    return $false
}

function Assert-RuntimePackage([string]$Path, $Metadata) {
    if ($Metadata.version -notmatch '^10\.0\.\d+$' -or $Metadata.sha512 -notmatch '^[0-9a-fA-F]{128}$' -or
        $Metadata.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or
        $Metadata.url -cne ('https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/{0}/windowsdesktop-runtime-{0}-win-x64.exe' -f $Metadata.version)) {
        throw 'Invalid pinned Microsoft runtime metadata.'
    }
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA512).Hash -ne $Metadata.sha512 -or
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Metadata.sha256) { throw 'Microsoft runtime checksum mismatch.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
        throw 'Microsoft runtime signature is not valid.'
    }
}

if ($Mode) {
    try {
        if ($Mode -eq 'Check') {
            if (Test-DesktopRuntime) { exit 0 }
            exit 10
        }
        Assert-RuntimePackage $PackagePath (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'runtime.json') | ConvertFrom-Json)
        exit 0
    } catch { Write-Error $_ -ErrorAction Continue; exit 1 }
}
