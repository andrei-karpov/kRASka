[CmdletBinding()]
param(
    [string]$Output,
    [ValidateSet('release','debug')][string]$Profile = 'release',
    [switch]$PackageOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$windowsHost = $env:OS -eq 'Windows_NT'
if (!$windowsHost -and !$IsLinux) { throw 'Supported targets: Windows x64, Linux x64.' }
$platform = if ($windowsHost) { 'win-x64' } else { 'linux-x64' }
$ext = if ($windowsHost) { '.exe' } else { '' }
if (!$Output) { $Output = Join-Path $root "artifacts/rust-portable/$platform" }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$saved = @{}
foreach ($key in 'CARGO_PROFILE_RELEASE_OPT_LEVEL','CARGO_PROFILE_RELEASE_LTO','CARGO_PROFILE_RELEASE_BUILD_OVERRIDE_DEBUG','CARGO_ENCODED_RUSTFLAGS') {
    $saved[$key] = [Environment]::GetEnvironmentVariable($key)
}
Push-Location (Join-Path $root 'rust')
try {
    $target = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { 'target' }
    $triple = 'x86_64-pc-windows-msvc'
    if ($windowsHost -and $Profile -eq 'release') {
        $target = Join-Path $target $triple
    }
    if (!$PackageOnly) {
        & npm ci
        if ($LASTEXITCODE) { throw 'npm ci failed' }
        & npm run build
        if ($LASTEXITCODE) { throw 'Frontend build failed' }
        $options = @('build','--locked','-p','kraska','--features','custom-protocol')
        if ($Profile -eq 'release') {
            $options += '--release'
            if ($windowsHost) {
                # Keep symbols for the build-time rustversion helper only.
                $options += @('--target', $triple, '--config', 'profile.release.package.rustversion.debug=true')
                $env:CARGO_PROFILE_RELEASE_OPT_LEVEL = 's'
                $env:CARGO_PROFILE_RELEASE_LTO = 'thin'
                $env:CARGO_PROFILE_RELEASE_BUILD_OVERRIDE_DEBUG = 'false'
                $flags = @()
                if ($env:CARGO_ENCODED_RUSTFLAGS) { $flags += $env:CARGO_ENCODED_RUSTFLAGS -split [char]31 }
                elseif ($env:RUSTFLAGS) { $flags += $env:RUSTFLAGS -split '\s+' }
                $flags += @("--remap-path-prefix=$root=/build/kraska", "--remap-path-prefix=$($root.Replace('\','/'))=/build/kraska", '-Ctarget-feature=+crt-static')
                $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]31
            }
        }
        & cargo @options
        if ($LASTEXITCODE) { throw 'Rust build failed' }
    }
    $binary = (Resolve-Path -LiteralPath (Join-Path $target "$Profile/kraska$ext")).Path
    & (Join-Path $PSScriptRoot 'package-portable.ps1') -Platform $platform -Binary $binary -Output $Output
} finally {
    Pop-Location
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
}
