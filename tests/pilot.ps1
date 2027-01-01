$ErrorActionPreference = "Stop"
SqlLocalDB.exe start MSSQLLocalDB
if ($LASTEXITCODE -ne 0) { throw "LocalDB required" }
$mock = Start-Process python -ArgumentList "tests/mock-tally.py" -WindowStyle Hidden -PassThru
$pilot = $null
try {
    Set-Content -LiteralPath company.txt -Value @("Fictional Pilot","19000","2025")
    $pilot = Start-Process -FilePath (Resolve-Path kit/Api.exe) -ArgumentList "--local-pilot=true" -WorkingDirectory (Resolve-Path kit) -WindowStyle Hidden -PassThru -RedirectStandardInput company.txt -RedirectStandardOutput pilot.log -RedirectStandardError pilot.err
    $base = 'http://127.0.0.1:5084'
    for ($i = 0; $i -lt 60; $i++) {
        if ($pilot.HasExited) { throw "Local pilot exited" }
        try { if ((Invoke-RestMethod "$base/health/ready").database -eq 'ready') { break } } catch {}
        Start-Sleep -Seconds 2
    }
    if ((Invoke-WebRequest "$base/index.html").Content -notmatch 'erp-root') { throw 'UI missing' }
    $key = [regex]::Match((Get-Content pilot.log -Raw),'local test only\): ([0-9A-F]+)').Groups[1].Value
    if (!$key) { throw "Local test setup key missing" }
    $login = @{email="pilot@example.com";password="Test-$([guid]::NewGuid())aA1!"}
    Invoke-RestMethod "$base/api/auth/setup" -Method Post -ContentType application/json -Body (($login + @{key=$key}) | ConvertTo-Json)
    $auth = Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType application/json -Body ($login | ConvertTo-Json)
    $headers = @{Authorization="Bearer $($auth.accessToken)"}
    for ($i=0; $i -lt 30; $i++) {
        $status = Invoke-RestMethod "$base/api/tally/pilot/status" -Headers $headers
        if ($status.last -and !$status.stale) { break }
        Start-Sleep -Seconds 2
    }
    if (!$status.last -or $status.stale) { throw 'Worker failed to import' }
    $stock = Invoke-RestMethod "$base/api/tally/stock" -Headers $headers
    if ($stock.Count -ne 4 -or !$stock[0].balanceMissing -or $null -ne $stock[0].quantity -or $stock[1].name -ne 'Bolt' -or $stock[1].quantity -ne 600 -or $stock[3].quantity -ne 600) { throw 'Wrong stock' }
    $buyers = Invoke-RestMethod "$base/api/tally/pilot/masters?kind=Customer&page=0" -Headers $headers
    if ($buyers.rows[0].row.name -ne 'Buyer') { throw 'Wrong customer' }
    for ($i=0; $i -lt 25; $i++) {
        $finance = Invoke-RestMethod "$base/api/tally/pilot/finance" -Headers $headers
        if ($finance.last -and !$finance.stale) { break }
        Start-Sleep -Seconds 2
    }
    if ($finance.report.accounts.Count -ne 3 -or $finance.totals[0].value -ne 50 -or $finance.report.bills[0].closingBalance -ne -50) {
        throw "Finance import failed $($finance.history[0].payload)"
    }
    function Request-Cycle([string]$masterMatch,[string]$financeMatch) {
        Invoke-RestMethod "$base/api/tally/pilot/request" -Method Post -Headers $headers
        Invoke-RestMethod "$base/api/tally/pilot/finance/request" -Method Post -Headers $headers
        for ($wait=0; $wait -lt 35; $wait++) {
            Start-Sleep -Seconds 2
            $m=Invoke-RestMethod "$base/api/tally/pilot/status" -Headers $headers
            $f=Invoke-RestMethod "$base/api/tally/pilot/finance" -Headers $headers
            if (!$m.pending -and !$f.pending -and $m.history[0].result -match $masterMatch -and $f.history[0].payload -match $financeMatch) {return}
        }
        throw "Unexpected delta: $($m.history[0].result) / $($f.history[0].payload)"
    }
    Request-Cycle 'Delta received 0 products, 0 customers' 'Delta received 0 ledgers, 0 vouchers'
    Set-Content change.fixture 'changed'
    Request-Cycle 'Delta received 1 products, 0 customers' 'Delta received 0 ledgers, 1 vouchers'
    $changedStock = Invoke-RestMethod "$base/api/tally/stock" -Headers $headers
    $changedFinance = Invoke-RestMethod "$base/api/tally/pilot/finance" -Headers $headers
    if ($changedStock.Count -ne 4 -or $changedStock[1].quantity -ne 575 -or $changedFinance.report.transactions[0].status -ne 'Cancelled') {
        throw 'Delta was not applied correctly'
    }
    Write-Output 'PASS unchanged heartbeat, single stock change and cancelled voucher delta'
    $preview = @{
        summary = '{"company":"Fictional Pilot","from":"2025-04-01","to":"2026-03-31","ledgerCount":1,"voucherCount":1}'
        ledgers = '[{"name":"Example","parent":"Sundry Creditors","guid":"test","openingBalance":0,"closingBalance":null}]'
        vouchers = '[{"voucherType":"Attendance","guid":"testV","date":"2025-04-01","entries":[{"ledgerName":"","amount":null}]}]'
    }
    $result = Invoke-RestMethod "$base/api/tally/pilot/finance/preview" -Method Post -ContentType application/json -Headers $headers -Body ($preview | ConvertTo-Json)
    if (!$result.preview -or $result.report.transactions[0].status -ne "Attendance") { throw "Preview failed" }
    $saved = Invoke-RestMethod "$base/api/tally/pilot/finance" -Headers $headers
    if ($saved.report.accounts.Count -ne 3) { throw "Preview modified saved snapshot" }
    Write-Output "PASS local v0.3 preview isolation"
    Write-Output "PASS Windows finance ledger, voucher and bill imports"
    Write-Output "PASS Windows LocalDB UI and connector import"
} finally {
    if ($pilot -and !$pilot.HasExited) { $pilot.Kill($true) }
    if (!$mock.HasExited) { $mock.Kill() }
}
