#Requires -RunAsAdministrator
[CmdletBinding()]
param([ValidateSet('Install','Renew','Remove','Status')][string]$Action='Status')
$ErrorActionPreference='Stop'
if (![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell.' }
$name='MySuccessTally'
$homeDir=Join-Path $env:ProgramFiles $name
$exe=Join-Path $homeDir 'TallyConnector.exe'
$private=Join-Path $homeDir 'private'
$cache=Join-Path $private 'checkpoints'
function Invoke-ServiceManager {
    & "$env:SystemRoot\System32\sc.exe" @args
    if ($LASTEXITCODE -ne 0) { throw "Service manager returned $LASTEXITCODE" }
}
$service=Get-CimInstance Win32_Service -Filter "Name='$name'"
if ($Action -eq 'Status') {
    if (!$service) { Write-Host 'Service not installed.'; return }
    $service | Select-Object Name,State,StartMode,StartName,PathName
    return
}
if ($service -and $service.PathName -ne ('"'+$exe+'" --service=true')) { throw 'Unexpected service path. No changes.' }
if (Test-Path -LiteralPath $homeDir) {
    foreach ($dir in @($homeDir,$private,$cache)) {
        if ((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected link at $dir"
        }
    }
}
if ($Action -eq 'Remove') {
    if (!$service) { throw 'Service not installed.' }
    Stop-Service -Name $name
    Invoke-ServiceManager delete $name
    $pair=Join-Path $private 'connector.bin'
    if (Test-Path -LiteralPath $pair) { Remove-Item -LiteralPath $pair }
    Write-Host "Revoke the key in ERP. Program files and checkpoint hashes remain at $homeDir. Archive or rename this folder before reinstalling."
    return
}
if ($Action -eq 'Renew') {
    if (!$service) { throw 'Install the service first.' }
    & $exe --enroll=true
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment failed. Original settings preserved.' }
    Restart-Service -Name $name
    return
}
if ($service -or (Test-Path -LiteralPath $homeDir)) { throw 'Service or installation directory already exists. Use Renew for key rotation.' }
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'TallyConnector.exe'))) { throw 'Extract the full package before installing.' }
if (Get-Process -Name TallyConnector -ErrorAction SilentlyContinue) { throw 'Stop the interactive connector first.' }
# Verify credentials before creating the service. No keys in arguments, output or environment.
New-Item -ItemType Directory -Path $homeDir | Out-Null
$created=$false
try {
    Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object { $_.Extension -in '.dll','.json','.exe' } |
        Copy-Item -Destination $homeDir
    New-Item -ItemType Directory -Path $private | Out-Null
    & icacls.exe $private /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot protect enrollment folder.' }
    & $exe --enroll=true
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment failed.' }
    New-Service -Name $name -BinaryPathName ('"'+$exe+'" --service=true') -DisplayName 'MySuccess Tally Connector (Azure test)' -StartupType Disabled | Out-Null
    $created=$true
    Invoke-ServiceManager sidtype $name unrestricted
    Invoke-ServiceManager config $name obj= 'NT AUTHORITY\LocalService' start= delayed-auto
    & icacls.exe $private /grant:r "NT SERVICE\$($name):(OI)(CI)RX" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot grant service read access.' }
    New-Item -ItemType Directory -Path $cache | Out-Null
    & icacls.exe $cache /grant:r "NT SERVICE\$($name):(OI)(CI)M" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot grant checkpoint access.' }
    Invoke-ServiceManager failure $name reset= 86400 actions= restart/60000/restart/120000/restart/300000
    Start-Service -Name $name
    Get-Service -Name $name
    Write-Host 'Service started. Check both sync histories in ERP. Do not also start the console connector.'
} catch {
    if ($created) {
        Stop-Service -Name $name -ErrorAction SilentlyContinue
        Invoke-ServiceManager delete $name
    }
    $pair=Join-Path $private 'connector.bin'
    if (Test-Path -LiteralPath $pair) { Remove-Item -LiteralPath $pair }
    Rename-Item -LiteralPath $homeDir -NewName ("MySuccessTally-failed-"+[guid]::NewGuid().ToString('N'))
    throw
}
