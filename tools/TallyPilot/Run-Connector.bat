@echo off
cd /d "%~dp0"
dotnet --version >nul 2>&1
if errorlevel 1 (
 echo Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0
 pause
 exit /b 1
)
dotnet run -- "Bhrama Enterprises" 2025-04-01 2026-03-31
set "RESULT=%ERRORLEVEL%"
echo Exit code: %RESULT%
pause
exit /b %RESULT%
