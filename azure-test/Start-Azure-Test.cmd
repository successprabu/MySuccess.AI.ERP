@echo off
if not exist "%~dp0TallyConnector.exe" (
  echo Extract the entire ZIP before starting the connector.
  pause
  exit /b 1
)
cd /d "%~dp0"
"%~dp0TallyConnector.exe" --azure-test=true
pause
