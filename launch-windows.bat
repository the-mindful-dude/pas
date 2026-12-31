@echo off
call "%~dp0scripts\%~nx0" %*
exit /b %ERRORLEVEL%
