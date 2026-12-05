param([string]$Dotnet='dotnet',[switch]$Integration,[switch]$Ui)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$arguments=@('run','--project',(Join-Path $root 'tests\RasConsole.Tests'),'--configuration','Release','--',$root)
if($Integration){$arguments+='--integration';$arguments+='--admin-integration'}
& $Dotnet @arguments
if($LASTEXITCODE -ne 0){throw 'Tests failed'}

if($Ui){
    & $Dotnet run --project (Join-Path $root 'tests\RasConsole.UiTests') --configuration Release -- $root
    if($LASTEXITCODE -ne 0){throw 'UI component tests failed'}
}