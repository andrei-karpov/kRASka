param([string]$Dotnet='dotnet',[string]$Output,[string]$ArtifactsPath)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$Output){$Output=Join-Path $root 'artifacts\framework-dependent\win-x64'}
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$publishArguments=@('publish',(Join-Path $root 'src\RasConsole.Desktop\RasConsole.Desktop.csproj'),'-c','Release','-r','win-x64','--self-contained','false','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=false','-p:PublishTrimmed=false','-p:DebugType=none','-o',$Output,'--nologo')
if($ArtifactsPath){$publishArguments+=@('--artifacts-path',$ArtifactsPath)}
& $Dotnet @publishArguments
if($LASTEXITCODE -ne 0){throw 'Framework-dependent publish failed'}
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $Output 'README.md')
Copy-Item -LiteralPath (Join-Path $root 'docs') -Destination (Join-Path $Output 'docs') -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root 'licenses') -Destination (Join-Path $Output 'licenses') -Recurse -Force
Write-Output 'Requires .NET 8 Desktop Runtime x64.'
Write-Output (Join-Path $Output 'kRASka.exe')
