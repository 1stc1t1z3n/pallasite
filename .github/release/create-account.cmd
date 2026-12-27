@echo off
rem Creates a player account. It asks for the name and the password.
cd /d "%~dp0"
set DOTNET_ENVIRONMENT=Production
"%~dp0Pallasite.Single.exe" create-account
pause
