$scriptDirectory=Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDirectory=Split-Path -Parent $scriptDirectory
Set-Location $rootDirectory
if(Test-Path "src/Properties/launchSettings.json"){Remove-Item "src/Properties/launchSettings.json" -Force}
if(Test-Path "src/bin/"){Remove-Item "src/bin/" -Recurse -Force}
if(Test-Path "src/obj/"){Remove-Item "src/obj/" -Recurse -Force}
dotnet build src/Studio.Server.csproj --configuration Debug -o src/bin/live_release
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
$Env:ASPNETCORE_ENVIRONMENT="Development"; $Env:ASPNETCORE_URLS="http://*:7801"; $Env:DOTNET_CLI_UI_LANGUAGE="en"
& ".\src\bin\live_release\SwarmUI.exe" --environment dev @args
if($LASTEXITCODE -eq 42){& "$scriptDirectory\launch-windows-dev.ps1" @args}
exit $LASTEXITCODE
