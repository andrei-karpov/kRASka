# Run in a separate process to avoid changing the caller's environment:
# pwsh -File rust/check.ps1
[CmdletBinding()]
param(
    [switch]$Full,
    [switch]$Layout,
    [string]$RacPath,
    [ValidateRange(1,65535)][int]$TestPort
)
$ErrorActionPreference = 'Stop'
if ($TestPort -and !$RacPath) { throw 'Specify -RacPath with -TestPort.' }
if ($Layout -and !$Full) { throw 'Layout checks require -Full -Layout.' }
$cache = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../.cache'))
$toolchain = Join-Path $cache 'rustup/toolchains/stable-x86_64-pc-windows-msvc/bin'
$npmCli = Join-Path $cache 'npm/package/bin/npm-cli.js'
$keys = 'PATH','CARGO_HOME','CARGO_TARGET_DIR','npm_config_cache','KRASKA_RAC','KRASKA_TEST_PORT'
$saved = @{}
foreach ($key in $keys) { $saved[$key] = [Environment]::GetEnvironmentVariable($key) }

function Invoke-KraskaCheck {
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable $Arguments failed ($LASTEXITCODE)" }
}

function Invoke-KraskaNpm {
    param([string[]]$Arguments)
    if (Test-Path -LiteralPath $npmCli) {
        Invoke-KraskaCheck 'node' (@($npmCli) + $Arguments)
    } else {
        Invoke-KraskaCheck 'npm' $Arguments
    }
}

if ($RacPath) {
    $rac = Get-Item -LiteralPath $RacPath
    if ($rac.Name -notin @('rac.exe','rac') -or $rac.PSIsContainer) { throw 'Choose the RAC program from your local 1C installation.' }
}
Push-Location $PSScriptRoot
try {
    if ($IsWindows -and (Test-Path -LiteralPath "$toolchain/cargo.exe")) {
        $env:PATH = "$toolchain;$env:PATH"
        $env:CARGO_HOME = Join-Path $cache 'cargo'
        $env:CARGO_TARGET_DIR = Join-Path $cache 'target'
    }
    $env:npm_config_cache = Join-Path $cache 'npm-cache'
    if (!(Test-Path -LiteralPath 'node_modules/.bin/vitest')) {
        Invoke-KraskaNpm @('ci','--ignore-scripts','--no-fund','--no-audit')
    }
    if ($Full) {
        Invoke-KraskaNpm @('run','test:full')
        Invoke-KraskaNpm @('run','build')
        Invoke-KraskaCheck 'cargo' @('test','--locked','--workspace')
        if ($Layout) { Invoke-KraskaCheck 'node' @('testing/layout.mjs') }
    } else {
        Invoke-KraskaNpm @('test')
        Invoke-KraskaCheck 'cargo' @('test','--locked','-p','kraska-core','--test','parity','quick_')
    }
    if ($RacPath) {
        $env:KRASKA_RAC = $rac.FullName
        Invoke-KraskaCheck 'cargo' @('test','--locked','-p','kraska-core','--test','parity','installed_client_help','--','--ignored')
    }
    if ($TestPort) {
        $env:KRASKA_TEST_PORT = "$TestPort"
        Invoke-KraskaCheck 'cargo' @('test','--locked','-p','kraska','--bin','kraska','functional::live_ipc','--','--ignored')
    }
} finally {
    Pop-Location
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
}
