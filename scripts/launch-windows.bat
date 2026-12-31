@echo off
setlocal ENABLEDELAYEDEXPANSION
cd /D "%~dp0.."
set "ROOT_DIR=%CD%"
set PATH=C:\Program Files\dotnet;%PATH%
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_CLI_UI_LANGUAGE=en
if exist ".\src\bin\always_pull" (echo Pulling latest changes... & git pull)
if exist ".git" (
 for /f "delims=" %%i in ('git rev-parse HEAD') do set CUR_HEAD=%%i
 if exist "src\bin\last_build" (set /p BUILT_HEAD=<src/bin/last_build) else (set BUILT_HEAD=)
 if not "!CUR_HEAD!"=="!BUILT_HEAD!" echo. 2> ".\src\bin\must_rebuild"
) else (echo WARNING: PAS should be cloned from Git.)
if exist ".\src\bin\must_rebuild" (
 echo Rebuilding...
 if exist ".\src\bin\live_release" (rmdir /s /q ".\src\bin\live_release_backup" 2>nul & move ".\src\bin\live_release" ".\src\bin\live_release_backup")
 rmdir /s /q ".\src\bin\extensions" 2>nul
 del ".\src\bin\must_rebuild"
)
if not exist "src\bin\live_release\SwarmUI.exe" (
 dotnet nuget add source https://api.nuget.org/v3/index.json --name "NuGet official package source" >nul 2>&1
 dotnet build src/Studio.Server.csproj --configuration Release -o src/bin/live_release
 if errorlevel 1 goto build_failed
 for /f "delims=" %%i in ('git rev-parse HEAD') do set CUR_HEAD2=%%i
 echo !CUR_HEAD2!> src/bin/last_build
)
if not exist "src\bin\live_release\SwarmUI.exe" if exist "src\bin\live_release_backup\SwarmUI.exe" (rmdir /s /q "src\bin\live_release" 2>nul & move "src\bin\live_release_backup" "src\bin\live_release")
set ASPNETCORE_ENVIRONMENT=Production
set ASPNETCORE_URLS=http://*:7801
set DOTNET_CLI_UI_LANGUAGE=en
".\src\bin\live_release\SwarmUI.exe" %*
if %ERRORLEVEL% EQU 42 (echo Restarting... & call "%ROOT_DIR%\scripts\launch-windows.bat" %*)
if %ERRORLEVEL% NEQ 0 pause
exit /b %ERRORLEVEL%
:build_failed
echo PAS build failed.
if exist "src\bin\live_release_backup\SwarmUI.exe" (
  rmdir /s /q "src\bin\live_release" 2>nul
  move "src\bin\live_release_backup" "src\bin\live_release"
  echo Previous working release restored.
)
exit /b 1
