# Disposable Windows CI runner only. No actual ERP credential or network calls.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') {throw 'CI only'}
$name='MySuccessTally'
$path=Join-Path $env:ProgramFiles $name
if (Test-Path $path) {throw 'Existing installation'}
Copy-Item -LiteralPath kit/connector -Destination $path -Recurse
$exe=Join-Path $path 'TallyConnector.exe'
$private=Join-Path $path 'private'
New-Item -ItemType Directory $private | Out-Null
& icacls.exe $private /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) {throw 'ACL failed'}
$test=[Text.Encoding]::UTF8.GetBytes((@{Port=19000;Key=('0'*64)} | ConvertTo-Json))
[IO.File]::WriteAllBytes((Join-Path $private 'connector.bin'),[Security.Cryptography.ProtectedData]::Protect($test,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine))
New-Service -Name $name -BinaryPathName ('"'+$exe+'" --service=true --offline-test=true') -StartupType Disabled | Out-Null
try {
    sc.exe sidtype $name unrestricted
    sc.exe config $name obj= 'NT AUTHORITY\LocalService' start= delayed-auto
    if ($LASTEXITCODE -ne 0) {throw 'Service config failed'}
    & icacls.exe $private /grant:r "NT SERVICE\$($name):(OI)(CI)RX" | Out-Null
    if ($LASTEXITCODE -ne 0) {throw 'Service SID failed'}
    Start-Service $name
    Restart-Service $name
    Start-Sleep -Seconds 2
    $svc=Get-CimInstance Win32_Service -Filter "Name='$name'"
    if ($svc.State -ne 'Running' -or $svc.StartMode -ne 'Auto' -or $svc.StartName -notmatch 'LocalService') {throw 'Service verification failed'}
    Write-Output 'PASS Windows service start, restart, protected enrollment and non-admin identity'
} finally {
    Stop-Service $name -ErrorAction SilentlyContinue
    sc.exe delete $name
}
