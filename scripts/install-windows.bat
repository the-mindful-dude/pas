@echo off
setlocal

cd /d "%~dp0"

set "INSTALL_DIR=%CD%\PAS"
set "REPOSITORY_URL=https://github.com/the-mindful-dude/pas.git"
set "BRANCH=dev"

if exist "%INSTALL_DIR%" (
    echo PAS installation directory already exists:
    echo %INSTALL_DIR%
    echo Choose another location or remove that directory before installing.
    pause
    exit /b 1
)

where git >nul 2>&1
if errorlevel 1 (
    echo Git is not installed. Installing Git with WinGet...
    winget install --id Git.Git -e --source winget --accept-source-agreements --accept-package-agreements
    if errorlevel 1 (
        echo Git installation failed. Install Git manually and retry.
        pause
        exit /b 1
    )
)

where git >nul 2>&1
if errorlevel 1 (
    echo Git is still unavailable. Restart the terminal after installing Git, then retry.
    pause
    exit /b 1
)

set "tempfile=%TEMP%\pas_dotnet_sdklist_%RANDOM%.tmp"
dotnet --list-sdks > "%tempfile%" 2>nul
findstr /r /c:"^10\.0\." "%tempfile%" >nul
if errorlevel 1 (
    echo .NET 10 SDK is not installed. Installing it with WinGet...
    winget install Microsoft.DotNet.SDK.10 --accept-source-agreements --accept-package-agreements
    if errorlevel 1 (
        del "%tempfile%" >nul 2>&1
        echo .NET 10 SDK installation failed. Install the .NET 10 SDK manually and retry.
        pause
        exit /b 1
    )
)

dotnet --list-sdks > "%tempfile%" 2>nul
findstr /r /c:"^10\.0\." "%tempfile%" >nul
if errorlevel 1 (
    del "%tempfile%" >nul 2>&1
    echo .NET 10 SDK is still unavailable. Restart the terminal after installing it, then retry.
    pause
    exit /b 1
)
del "%tempfile%" >nul 2>&1

echo Cloning PAS branch "%BRANCH%"...
rem Keep full Git history and tags because the application uses tags for update notices.
git clone --branch "%BRANCH%" "%REPOSITORY_URL%" "%INSTALL_DIR%"
if errorlevel 1 (
    echo PAS clone failed. Check your network connection and GitHub access.
    pause
    exit /b 1
)

cd /d "%INSTALL_DIR%"
call launch-windows.bat --launch_mode webinstall %*
if errorlevel 1 pause
