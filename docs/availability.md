# Tally availability and quotation checks

## Second PC

Keep the installed 4.5.0 service. No reinstall, key rotation or database migration is needed. Open only the fictional Bhrama Enterprises test company on port 9000. Do not run a console connector in parallel.

For optional startup download MySuccess-Tally-Login from the verified GitHub Actions run. Extract the archive. Sign in as the usual Windows user, open the installed TallyPrime, run Tally-Login.cmd without elevation, choose E, check the displayed application path and type YES. It adds MySuccess-TallyPrime.lnk to the current user's Startup folder. Choose D to remove it. This starts only the application at login. It cannot bypass passwords, select a company or start the application before login. Leave this disabled if Tally opens other companies automatically. No Tally configuration changes.

## Status

Dashboard refreshes every minute while visible. Tally sync refreshes every 20 seconds while visible outside review. The last master attempt tells us what the connector observed. Online means the last recent export succeeded. Offline means the connector reported Tally unavailable. Sync error indicates a failed export or validation. No recent report means check the service, network or PC. Disconnected means the company has no active pairing. The ERP does not connect directly to a PC. A status is not a live port probe.

The installed connector normally checks every five minutes. It retries failed reads with backoff up to five minutes. Use Sync now after reopening the company. The last successful timestamps stay visible on failure. Alerts are in the ERP only. After ten minutes without success the stock and finance warnings are separate. Finance alone does not block stock quotations.

## Enquiry to approved quote

1. Use Tally sync to map stock items to ERP products. Admin must confirm each price once after upgrading, including already mapped products. Use Reconfirm price to renew it. Unknown stock cannot be approved.
2. In Enquiries choose the customer and source. Optionally paste item lines copied from a message using the following format.

       M10 | 100 | Nos
       M12 | 20 | Nos

3. Preview matches active company SKUs and units only. Review the editable lines, enter a unique source message reference, save and change Review to Open. No mailbox, WhatsApp or model call occurs. Preview is read-only. The API is POST /api/enquiries/preview/v1 with a JSON text field containing the lines.
4. Open Quotations and select the enquiry. Resolve any reported issue and select Refresh. Enter validity and tax explicitly. Draft and approval each recheck current stock, aggregate requested quantity, source, unit, price approval and ERP price inside the transaction. The same checks apply to future automation using this endpoint. All draft products require a mapping. Manual-only or unpaired companies cannot issue new drafts in this pilot. Historical approved PDFs follow existing revision and expiry rules. No reservations or customer sends.
5. Defaults are Tally:DelayMinutes 10 capped by Tally:FreshMinutes and Tally:PriceDays 30. A material source change also requires mapping review. Price checks use separate company-scoped PriceCheck records in TallyEntries.

## Test

Close Tally and wait for a failed cycle. Verify Offline and unchanged previous successful times. Reopen the test company and verify Online after a successful retry. Stop the connector for over ten minutes to test silence, then restart it. Verify quantity shortage and changed prices block both draft and approval. Sign out and back in to test the optional shortcut. Test with fictional data only.
