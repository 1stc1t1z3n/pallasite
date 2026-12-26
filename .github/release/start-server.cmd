@echo off
rem Starts the server. Stop it with Ctrl+C in this window, not by closing the window.
cd /d "%~dp0"
set DOTNET_ENVIRONMENT=Production
"%~dp0Pallasite.Single.exe"
echo.
echo The server has stopped. O servidor parou.
pause
