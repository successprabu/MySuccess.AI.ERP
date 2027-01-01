MySuccess AI ERP | Phase 4.2 | Windows x64 LOCAL TEST ONLY

1. Extract this whole ZIP to a new folder on the Tally test PC. Install
   SQL Server Express LocalDB if missing. The kit includes .NET and Angular.
2. Open only the sample company in TallyPrime. Start-Pilot.cmd prompts
   for the exact company name, port (9000) and first year (2025 for
   1 April 2025 through 31 March 2026). Keep the console open.
3. Browse to http://127.0.0.1:5084/index.html. Use your existing pilot admin
   or set up the first administrator with the key printed in the console.
   Do not share the key. This login is local and separate from Azure.
4. Open Tally finance. Check company and period. Sync finance requests
   another read. Refresh reloads the latest saved report. After correcting
   errors in the source, request another read. The previous snapshot is
   retained on failure. Stock and finance are separate.
5. To review a v0.3 export, choose Preview a v0.3 export and select all three
   original files together (summary.json, ledgers.json and vouchers.json).
   File preview is local, temporary and does not update saved data.
   Back to sync restores the saved dashboard.
6. Compare customers, suppliers, total voucher counts, type totals and all
   Review differences against Tally. Expand voucher numbers for signed lines.
   A blank closing amount stays unknown. Attendance is non-financial.
   Bills depend on available reports. Never use pilot data for reminders.
7. Tally sync handles product and customer master review separately.
   Finance suppliers stay read-only. No accounting entries are created.
8. Press Ctrl+C in the console to stop. Test data stays in the local
   MySuccessPilot_ database. Do not use client data or expose any port.
