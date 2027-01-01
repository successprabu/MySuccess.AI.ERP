# Disposable Windows CI runner only. No actual ERP credential or network calls.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') {throw 'CI only'}
$name='MySuccessTally'
$path=Join-Path $env:ProgramFiles $name
if (Test-Path $path) {throw 'Existing installation'}
# Run the real lifecycle script with just the interactive enrollment and network replaced.
$script = Get-Content -Raw -LiteralPath azure-test/Manage-Service.ps1
$fake = @'
$test=[Text.Encoding]::UTF8.GetBytes((@{Port=19000;Key=('0'*64)} | ConvertTo-Json))
[IO.File]::WriteAllBytes((Join-Path $private 'connector.bin'),[Security.Cryptography.ProtectedData]::Protect($test,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine))
$LASTEXITCODE=0
'@
if (!$script.Contains('& $exe --enroll=true') -or !$script.Contains('--service=true')) {throw 'Update offline fixture'}
$runner = Join-Path (Resolve-Path kit/connector) 'Manage-Service.ps1'
$script.Replace('& $exe --enroll=true',$fake).Replace('--service=true','--service=true --offline-test=true') | Set-Content -LiteralPath $runner
& $runner -Action Install
try {
    & $runner -Action Renew
    & $runner -Action Status
    Start-Sleep -Seconds 2
    $svc=Get-CimInstance Win32_Service -Filter "Name='$name'"
    if ($svc.State -ne 'Running' -or $svc.StartMode -ne 'Auto' -or $svc.StartName -notmatch 'LocalService') {throw 'Service verification failed'}
} finally {
    & $runner -Action Remove
}
if (Test-Path (Join-Path $path 'private/connector.bin')) {throw 'Credential not removed'}
Write-Output 'PASS Windows service install, renewal, restart, status, restricted identity and removal'
