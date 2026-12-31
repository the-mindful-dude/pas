@echo off
cd /D "%~dp0.."
set PATH=C:\Program Files\dotnet;%PATH%
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_CLI_UI_LANGUAGE=en
python scripts\audit_repository_names.py
if errorlevel 1 exit /b %ERRORLEVEL%
dotnet test Tests/Tests.csproj --configuration Release
if %ERRORLEVEL% NEQ 0 pause
exit /b %ERRORLEVEL%
