@echo off
echo Open only Bhrama Enterprises in TallyPrime on port 9000. Local check only.
if not exist "%~dp0TallyConnector.exe" (
  echo Extract the entire ZIP before running this check.
  pause
  exit /b 1
)
"%~dp0TallyConnector.exe" --check-masters=true
pause
