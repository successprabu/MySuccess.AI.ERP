@echo off
setlocal
echo Optional TallyPrime startup for your Windows login only.
echo E enables, D disables and Q exits. The connector service is unchanged.
choice /C EDQ /M "Choose"
if errorlevel 3 exit /b
set "TALLY_LOGIN=Enable"
if errorlevel 2 set "TALLY_LOGIN=Disable"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "$ErrorActionPreference='Stop'; $folder=[Environment]::GetFolderPath('Startup'); if(!$folder){throw 'No Startup folder'}; $path=Join-Path $folder 'MySuccess-TallyPrime.lnk'; $shell=New-Object -ComObject WScript.Shell; $link=$shell.CreateShortcut($path); $tag='MySuccess ERP - open TallyPrime at login'; if(Test-Path -LiteralPath $path){if($link.Description -ne $tag){throw 'Unrecognized shortcut. No changes.'}; if($env:TALLY_LOGIN -eq 'Disable'){Remove-Item -LiteralPath $path; Write-Host 'Login startup disabled.'; exit 0}; Write-Host 'Already enabled:' $link.TargetPath; exit 0}; if($env:TALLY_LOGIN -eq 'Disable'){Write-Host 'Already disabled.'; exit 0}; $session=(Get-Process -Id $PID).SessionId; $paths=@(Get-Process -Name tally,tallyprime -ErrorAction SilentlyContinue | Where-Object {$_.SessionId -eq $session -and $_.Path} | Select-Object -ExpandProperty Path -Unique); if($paths.Count -ne 1){throw 'Open only your installed TallyPrime and try again.'}; $exe=Get-Item -LiteralPath $paths[0]; if($exe.VersionInfo.ProductName -notmatch 'Tally' -or $exe.Name -notin 'tally.exe','tallyprime.exe'){throw 'Check your TallyPrime installation.'}; Write-Host 'Open at Windows login:' $exe.FullName; if((Read-Host 'Type YES to confirm') -cne 'YES'){exit 0}; $link.TargetPath=$exe.FullName; $link.WorkingDirectory=$exe.DirectoryName; $link.Description=$tag; $link.Save(); Write-Host 'Enabled. Open the correct company after login. No passwords stored.'"
pause
