MySuccess AI ERP | Phase 4 | Windows x64 test kit

1. Use the second Windows PC. Install SQL Server Express LocalDB and Tally.
   The .NET runtime and Angular site are included in this package.
2. Create a fictional company, for example ABC Industries Test. Close other
   companies. Use a demo customer under Sundry Debtors and stock items with
   base unit Nos, M10 bolts (600) and M12 nuts (500). Enable local XML HTTP
   access in Tally on the configured port. Do not expose this port to the internet.
3. Extract the entire ZIP. Run Start-Pilot.cmd. Enter the exact company
   name and local Tally port. Leave the console open.
4. Open http://127.0.0.1:5084/index.html on that PC. For first use choose
   Set up the first administrator. Copy the temporary key from the local
   console, choose a test login and a new password. Never share that key.
5. Sign in and open Tally sync. Review items, customers, units, contacts,
   warehouse totals and any standard selling rates before approving. Use a
   unique SKU and a verified INR price or select an existing matching record.
   The ERP never writes back to Tally. No customer messages are sent.
6. Repeat Sync now. Confirm no duplicates. Reduce bolts to 590 in test Tally.
   Request another sync and compare the ERP with the dated stock report.
   Stop Tally and request another sync. The last good stock must remain and
   the failure must appear in history. Restart Tally and retry.
7. Ctrl+C stops the local pilot. The per-company MySuccessPilot_ database
   remains under your local Windows account in MSSQLLocalDB. Reuse the exact
   company name. Never enter client data, an Azure connection string or a
   production connector key. Test results require client-side reconciliation
   before any client rollout.

The worker checks every five minutes and polls for manual requests every
15 seconds. An offline ERP cannot record attempts. Review console messages.
The XML adapter expects standard field names. Missing prices or godown details
stay unverified. See docs/tally-pilot.md in the repository for limitations.
