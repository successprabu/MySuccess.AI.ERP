$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true') {throw 'CI only'}
# Exercise the shortcut creation/removal against an isolated folder and a stand-in process.
$line = Get-Content azure-test/Tally-Login.cmd | Where-Object { $_.Contains(' -Command "') }
$body = ($line -split ' -Command "',2)[1].TrimEnd('"')
[void][scriptblock]::Create($body)
$dir = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString()))
$body = $body.Replace("[Environment]::GetFolderPath('Startup')",'$dir.FullName')
if ($body.Contains("GetFolderPath('Startup')") -or !$body.Contains('$dir.FullName')) {throw 'Test isolation failed'}
$body = $body.Substring(0,$body.IndexOf('$session=')) + '$exe=Get-Item -LiteralPath "$env:SystemRoot\System32\notepad.exe"; ' + $body.Substring($body.IndexOf('$link.TargetPath='))
# Return from test scope instead of exiting the test runner.
$test = [scriptblock]::Create($body.Replace('exit 0','return'))
$file = Join-Path $dir.FullName 'MySuccess-TallyPrime.lnk'
$env:TALLY_LOGIN='Enable'
& $test
if (!(Test-Path -LiteralPath $file)) {throw 'No shortcut'}
& $test
$env:TALLY_LOGIN='Disable'
& $test
if (Test-Path -LiteralPath $file) {throw 'Shortcut remains'}
Write-Output 'PASS Windows login shortcut creation, repeat enable and removal'
