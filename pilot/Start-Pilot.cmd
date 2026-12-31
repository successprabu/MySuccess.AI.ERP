@echo off
cd /d "%~dp0"
where SqlLocalDB.exe >nul 2>&1
if errorlevel 1 (
  echo Install SQL Server Express LocalDB and open a fresh terminal before testing.
  pause
  exit /b 1
)
Api.exe --local-pilot=true
pause
