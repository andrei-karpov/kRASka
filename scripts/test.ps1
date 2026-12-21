param([string]$Dotnet='dotnet',[switch]$Full,[switch]$CoreOnly,[switch]$Integration,[switch]$Ui,[switch]$Layout)
$ErrorActionPreference='Stop'
if (($Integration -or $Ui -or $Layout) -and !$Full) { throw 'Use -Full to opt in to additional checks.' }
if ($CoreOnly -and ($Ui -or $Layout)) { throw '-CoreOnly cannot include interface checks.' }
$root=Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$project=Join-Path $root 'tests/RasConsole.Tests'
$arguments=@($root)
if ($Full) { $arguments+='--full' }
if($Integration){$arguments+='--integration';$arguments+='--admin-integration'}
& $Dotnet build $project --configuration Release --nologo
if($LASTEXITCODE -ne 0){throw 'Test build failed'}
$runner=Join-Path $project ('bin/Release/net8.0/' + $(if($IsWindows){'RasConsole.Tests.exe'}else{'RasConsole.Tests'}))
& $runner @arguments
if($LASTEXITCODE -ne 0){throw 'Tests failed'}

$desktop=Join-Path $root 'rust/check.ps1'
if (!$CoreOnly -and (Test-Path -LiteralPath $desktop)) {
    & $desktop -Full:$Full -Layout:$Layout
}

if($Ui){
    & $Dotnet run --project (Join-Path $root 'tests\RasConsole.UiTests') --configuration Release -- $root
    if($LASTEXITCODE -ne 0){throw 'UI component tests failed'}
}
