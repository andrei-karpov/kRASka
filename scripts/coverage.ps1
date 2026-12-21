param([string]$Dotnet='dotnet',[switch]$Full)
$ErrorActionPreference='Stop'
if (!$Full) { throw 'Coverage requires the full suite. Run scripts/coverage.ps1 -Full explicitly.' }
$Dotnet=(Get-Command $Dotnet -ErrorAction Stop).Source
$root=Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$output=Join-Path $root 'artifacts/coverage'
New-Item -ItemType Directory -Force -Path $output | Out-Null
Push-Location $root
try {
    & $Dotnet build tests/RasConsole.Tests/RasConsole.Tests.csproj --configuration Release --nologo
    if($LASTEXITCODE -ne 0){throw 'Test build failed'}
    & $Dotnet tool restore
    if($LASTEXITCODE -ne 0){throw 'Coverage tool restore failed'}
    $assembly=Join-Path $root 'tests/RasConsole.Tests/bin/Release/net8.0/RasConsole.Tests.dll'
    $runner=Join-Path (Split-Path $assembly -Parent) $(if([OperatingSystem]::IsWindows()){'RasConsole.Tests.exe'}else{'RasConsole.Tests'})
    $targetArguments='"'+$root+'" --full'
    & $Dotnet tool run coverlet $assembly --target $runner --targetargs $targetArguments --include '[RasConsole.Core]*' --format cobertura --output (Join-Path $output 'core.cobertura.xml')
    if($LASTEXITCODE -ne 0){throw 'Tests or coverage collection failed'}
    if(!(Test-Path -LiteralPath (Join-Path $output 'core.cobertura.xml'))){throw 'Coverage report is missing'}
}
finally { Pop-Location }
