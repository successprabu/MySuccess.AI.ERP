@echo off
if not exist "%~dp0TallyConnector.exe" (
  echo Extract the full ZIP first.
  pause
  exit /b 1
)
"%~dp0TallyConnector.exe" --check-erp=true
if errorlevel 1 goto done
choice /C YN /M "Verify your connector key without uploading anything"
if errorlevel 2 goto done
if errorlevel 1 "%~dp0TallyConnector.exe" --check-key=true
:done
pause
