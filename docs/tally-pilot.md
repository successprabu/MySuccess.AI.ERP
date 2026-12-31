# Phase 4 — Tally read-only pilot

## Scope

Run the [second PC checklist](../pilot/README.txt) with a fictional company. Use a successful CI run on the phase-4/tally-pilot branch. Download MySuccess-Tally-Pilot-win-x64 from the run summary. Keep the entire extracted folder together. The separate windows-pilot job exercises the packaged worker and API against a synthetic HTTP XML responder. It cannot certify a Tally installation.

The launcher uses the current Windows account, local SQL Server Express LocalDB and http://127.0.0.1:5084. The database name starts with MySuccessPilot_ and uses a suffix derived from the exact company name. A change of name opens another test database. The first admin key appears only in the local console on an empty database. Ctrl+C stops the pilot. Use the same company and login when restarting. The polling worker runs while this session is open. This is a portable test application, not a Windows service.

## Manual source configuration

Without settings the worker does nothing. To check extraction without uploading, set Tally__Enabled=true, Tally__Company to the exact open test company and Tally__Url to its loopback HTTP XML endpoint such as http://127.0.0.1:9000. Run dotnet run --project src/TallyConnector. Preview defaults to true and exits after reporting counts. Close other Tally companies. Keep the HTTP endpoint local. Never send passwords or keys in chat.

For an isolated API test only, set Tally__Preview=false, Erp__Url and Erp__ApiKey on the worker. Configure the paired API with the same Tally__Company, a matching Tally__ApiKey of at least 32 random characters, and a nonempty CompanyId GUID. Use independent secrets per environment. Remote ERP destinations require HTTPS. Do not route test data into production.

The standard interval is Tally__Minutes=15, with five minutes in the kit. One complete snapshot covers items and customers. The worker polls /api/tally/poll every 15 seconds between exports for administrator requests. Tally__FreshMinutes defaults to 30 on the API. Stale or failed syncs block mapping. A disconnected worker cannot report an error until it reconnects. The UI shows the latest 20 attempts plus the last accepted source time in IST. The pilot does not purge history automatically.

## Source and destination

| Input | Treatment |
| --- | --- |
| Company | Explicit SVCURRENTCOMPANY and exact API binding. No company discovery. Confirm selected company against the source report. |
| StockItem | GUID, name, parent group, base units and closing quantity. Missing quantities are blocked. Explicit zero is valid. |
| Ledger | Sundry Debtors and children, GUID, name, group, mobile or phone, email, GSTIN and address. Verify group names and aliases against the installation. |
| STANDARDPRICELIST.LIST | Latest unambiguous effective standard price, yyyymmdd date and numeric INR rate per base unit. Admin must confirm the price. No customer-specific tiers, foreign currencies or discounts. |
| GODOWNDETAILS.LIST | Optional named closing balances must add up to total stock. No location breakdown means unknown. Never infer availability by warehouse. |

Group, address, optional warehouse breakdown and rate dates are available in staged records. The existing ERP customer form stores name, email, phone and GSTIN. Missing optional fields do not clear existing contact details. Product updates keep the existing SKU and unit. Approval writes the selected price to the product master. Normal changes in stock quantity do not require remapping. Source changes wait for renewed admin review. ERP fields remain editable. The existing ERP selector returns up to 500 masters. Verify matching records before creating new ones.

## Failure handling and acceptance

1. Compare quantities, units, rates and customer counts to a dated Tally report. Inspect a representative XML export locally for actual field names and formats. No automatic reconciliation of the first snapshot is possible without a baseline.
2. Replay a sync, confirm stable mappings, and change 600 to 590. Confirm no duplicate customers or products. Repeat after disconnect and restart.
3. Invalid rows, unknown units in quantity text, duplicate keys or names, missing previously seen IDs and older snapshots are blocked. Conflicting deletions require manual reconciliation. Check source changes and correct the report before requesting a retry. Do not clear the last good database.
4. Confirm a Viewer cannot approve mappings. Check an existing mapping and an effective price change. Validate the result against a new quotation. The quotation uses the approved ERP price. This release makes no warehouse or stock promise.
5. Stop the connector to roll back. Retain the pilot database for review. Do not drop records. The additive TallyPilot migration is part of db/migrate.sql. Live SQL changes, deployment and external messaging need separate explicit authorization after reconciliation.

Reference for the export envelope and collections: [Tally XML integration](https://help.tallysolutions.com/xml-integration/).
