@echo off
call "%~dp0..\scripts\%~nx0" %*
exit /b %ERRORLEVEL%
