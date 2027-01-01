Version 4.3.7 - Extract all files to a fresh folder. Start with Check-Masters.cmd on port 9000. Only start Azure sync after checking both master counts against Tally.

MySuccess ERP | Windows x64 | Azure SQL test
Use only the fictional company Bhrama Enterprises (1 Apr 2025 to 31 Mar 2026).
No LocalDB, SQL password, .NET installation or inbound internet port is required.

1. Extract the complete ZIP on the second computer. Do not start the old local pilot.
2. Open ONLY Bhrama Enterprises in TallyPrime with local XML access enabled.
3. Sign in to https://insightful-mediumaquamarine-ibis-94.hostingersite.com/ as Admin.
4. Open Tally sync and select Create test key. Copy the key privately.
5. Double-click Start-Azure-Test.cmd. Type TEST, enter the Tally port (default 9000),
   paste the key into the hidden prompt and press Enter. Keep the console open.
6. Check Tally finance and Tally sync in the hosted ERP. Refresh after the first export.
   Compare source reports. Customer and product changes require admin review.
7. Ctrl+C stops the connector. Revoke the key in Tally sync before switching computers.
   Keys expire after 30 days. Generating a new key immediately invalidates the old key.

Stock and financial snapshots upload to Azure every five minutes. The worker never
writes to Tally. No reminders are sent. Do not connect a client's company or erase
data during testing. Keep the key out of screenshots, source control and chat.

Price review means the suggested selling price is unavailable. An administrator must check and approve the price before accepting a product. Verify stock and customer counts before sync.

Check-ERP.cmd checks public readiness and the expected HTTP 401 without a key. Choose Y to verify the active key privately. A 401 in the key check means the key was rejected. No Tally data is read or uploaded during these checks.

4.3.5 retries a missing closing quantity with a read-only Tally expression. If stock still fails, verify the listed export rows in Tally. Do not assume blank means zero.

4.3.6 stages individual unknown quantities after a full retry. Check the total product count and customer count. If they match Tally, run Start-Azure-Test.cmd. Tally sync lists unknown quantities first. Compare these names with Stock Summary. Never assume blank means zero. Verify corrected balances on the next sync before approving those items.

4.3.7 preserves the native quantity when alternate display text cannot be parsed. Verify counts against Stock Summary before syncing. Items without a reliable quantity remain blocked for review.
