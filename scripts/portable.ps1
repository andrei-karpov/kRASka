param([string]$Dotnet='dotnet',[string]$Output)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$Output){$Output=Join-Path $root 'artifacts\portable\win-x64'}
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
& $Dotnet publish (Join-Path $root 'src\RasConsole.Desktop\RasConsole.Desktop.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -p:DebugType=none -o $Output --nologo
if($LASTEXITCODE -ne 0){throw 'Portable publish failed'}
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $Output 'README.md')
Write-Output (Join-Path $Output 'RasConsole.exe')
