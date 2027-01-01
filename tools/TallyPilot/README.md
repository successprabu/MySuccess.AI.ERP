# MySuccess Tally Connector — local pilot v0.3

A standalone .NET 10 console proof of concept. It sends only Export collection requests
to TallyPrime at http://127.0.0.1:9000. No cloud upload, data writes, or firewall changes.
No third-party NuGet packages. Tally must be open on this same Windows computer.

## Quick start
1. Extract this ZIP into a new folder.
2. Open TallyPrime and select Bhrama Enterprises. Ensure the HTTP server is running.
3. Install the .NET 10 **SDK** if needed (not only the runtime). Run `dotnet --list-sdks`.
4. Double-click Run-Connector.bat, or open PowerShell in this folder and run:
   `dotnet run -- "Bhrama Enterprises" 2025-04-01 2026-03-31`
5. Inspect the new exports/<timestamp>-<random> directory. Share summary.json to verify counts.
   If the run fails, share the error and, if needed, the sample-company raw response.
   Keep real client data and raw exports private.

Outputs: ledgers.raw.xml, ledgers.json, vouchers.raw.xml, vouchers.json, summary.json.
A partial failure may leave the raw XML or ledger JSON but will not generate a success summary.
Empty amount = null, not zero; signed amounts are preserved. Date period is explicit.
Do not derive outstanding invoice balances just from signed ledger balances.
The connector removes XML 1.0-invalid control references for parsing but retains raw data.

## Retrying a v0.2 export
Extract v0.3 into a fresh folder. Keep the existing exports folder private.
Run Run-Connector.bat with the sample company open to produce a fresh export.
To check an existing voucher XML locally without Tally or writing any files, run
`dotnet run -- --parse-vouchers "C:\path\vouchers.raw.xml"`.
The XML reader supplies a fallback namespace for undeclared UDF fields only.
Custom fields stay separate from standard accounting fields. Raw XML stays unchanged.

## Tests
`dotnet run -- --self-test` executes synthetic tests for ledger parsing, missing balances,
signs, XML sanitization, XML escaping, voucher mapping and error status.
To test your prior downloaded ledger XML without Tally:
`dotnet run -- --parse-ledgers "C:\\path\\ledger-response.xml"`
This prints JSON and the parsed count. The previously shared ledger response contained 53 ledgers,
including 12 blank closing balance fields and one unsupported control reference.

## Scope & limitations
- The ledger export pattern was confirmed through your Postman response.
- Voucher extraction and the new ID fields still require live validation.
- Run the offline self-test before connecting to the sample company.
- The request dates scope the export; out-of-range voucher dates are rejected.
- Voucher entries with missing GUIDs or absent accounting detail are reported in the summary.
- No inventory, company discovery, persistence, automatic sync, Windows Service, or remote ERP
  endpoint yet. Do not deploy this pilot to a client. Production requires authentication,
  company identity checks, reconciled totals, tenant isolation, retries and incremental sync.
- Never forward port 9000 to the public internet. Use a locally installed connector with
  authenticated outbound HTTPS in the next phase.
