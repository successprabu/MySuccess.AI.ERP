MySuccess Tally Connector 4.5.0 | Azure ERP test | Windows x64
Bhrama Enterprises only, 1 April 2025 through 31 March 2026.
The Azure kit is self contained. No local SQL installation or SQL password is needed.

Before installing
1. Stop 4.3.7 with Ctrl+C. Extract the whole 4.5.0 ZIP into a new folder.
2. Open only Bhrama Enterprises in TallyPrime. Keep local XML access on port 9000.
3. Run Check-Masters.cmd. Compare product and customer counts with Tally.
   The last test reported 19 products, 13 verified quantities, 6 unknown and 14 customers.
   Verify current counts even if they have changed. Unknown does not mean zero.
4. In the hosted ERP select Bhrama Enterprises. Open Tally sync as a primary admin.
   Use the current connector key or create a replacement if you no longer have it.
   Replacement immediately invalidates the previous key. Never share the key.
5. Check-ERP.cmd optionally checks the key without uploading. It should report
   HTTP 401 only on the anonymous probe and success on the authenticated probe.

Automatic startup
1. Right-click Install-Service.cmd and choose Run as administrator on the Tally PC.
   Use only the tested release. A trusted administrator must run the installer.
2. Enter TEST, press Enter for port 9000, paste the key at the hidden prompt and press Enter.
   The installer verifies Azure, enrolls the key and starts MySuccessTally.
3. Run Status-Service.cmd as administrator or check MySuccessTally in services.msc.
4. Check Tally sync and Tally finance histories in ERP. The first run is Full.
   A later successful Delta with zero received rows is normal when nothing changed.
5. Restart Windows once to test delayed automatic startup. Open the test company
   in TallyPrime and wait for a successful cycle. The service cannot start or unlock Tally.
   Do not also run Start-Azure-Test.cmd or an older worker.

Maintenance
- Keys expire after 30 days. Run Renew-Service.cmd as administrator with the newest key.
- Remove-Service.cmd stops and unregisters the service and removes the stored credential.
  Revoke its key in ERP. Files and checkpoint fingerprints are retained under Program Files.
- If installation is blocked by local policy, contact your Windows administrator.
  The interactive alternative is Start-Azure-Test.cmd with no installed service.
- Sync checks every five minutes and on ERP request. Full reconciliation occurs on
  first use and at the first cycle after 02:00 IST. Tally must be available.
- A removed source ID blocks the affected snapshot. Verify source company, dates and
  completeness before retrying. No automatic deletion, Tally writes or customer messages.
- Verify prices as admin before approving a product. Items with unknown quantities
  remain on hold. Check both datasets separately. Do not use any client books.
