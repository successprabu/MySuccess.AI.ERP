# Tally availability and quotation checks

## When the Tally PC is off

Continue in ERP with an internet connection. The dashboard and quotation review show the last successful sync time when available. Check the saved selling price and the recipient. Acknowledge any known shortage. If stock is uncertain the approved PDF makes availability and delivery conditional. Tally can be reopened later. The next successful sync updates the saved balances. Refresh to see the new status. A failed or partial sync cannot overwrite the previous snapshot.

## Second PC

Keep the installed 4.5.0 service. No reinstall, key rotation or database migration is needed. Open only the fictional Bhrama Enterprises test company on port 9000. Do not run a console connector in parallel.

For optional startup download MySuccess-Tally-Login from the verified GitHub Actions run. Extract the archive. Sign in as the usual Windows user, open the installed TallyPrime, run Tally-Login.cmd without elevation, choose E, check the displayed application path and type YES. It adds MySuccess-TallyPrime.lnk to the current user's Startup folder. Choose D to remove it. This starts only the application at login. It cannot bypass passwords, select a company or start the application before login. Leave this disabled if Tally opens other companies automatically. No Tally configuration changes.

## Status

Dashboard refreshes every minute while visible. Tally sync refreshes every 20 seconds while visible outside review. The last master attempt tells us what the connector observed. Online means the last recent export succeeded. Offline means the connector reported Tally unavailable. Sync error indicates a failed export or validation. No recent report means check the service, network or PC. Disconnected means the company has no active pairing. The ERP does not connect directly to a PC. A status is not a live port probe.

The installed connector normally checks every five minutes. It retries failed reads with backoff up to five minutes. Use Sync now after reopening the company. The last successful timestamps stay visible on failure. Alerts are in the ERP only. After ten minutes without success the stock and finance warnings are separate. Finance alone does not block stock quotations.

## Enquiry to approved quote

1. Use Tally sync to map stock items to ERP products. Admin must confirm each price once after upgrading, including already mapped products. Use Reconfirm price to renew it. Unknown stock can be linked and quoted with an availability warning.
2. In Enquiries choose the customer and source. Optionally paste item lines copied from a message using the following format.

       M10 | 100 | Nos
       M12 | 20 | Nos

3. Preview matches active company SKUs and units only. Review the editable lines, enter a unique source message reference, save and change Review to Open. No mailbox, WhatsApp or model call occurs. Preview is read-only. The API is POST /api/enquiries/preview/v1 with a JSON text field containing the lines.
4. Open Quotations and select the enquiry. Resolve any reported issue and select Refresh. Enter validity and tax explicitly. Draft and approval each recheck current stock, aggregate requested quantity, source, unit, price approval and ERP price inside the transaction. The same checks apply to future automation using this endpoint. Unlinked products use the saved ERP price without a stock estimate. Manual-only and unpaired companies can also quote. Historical approved PDFs follow existing revision and expiry rules. No reservations or customer sends.
5. Defaults are Tally:DelayMinutes 10 capped by Tally:FreshMinutes and Tally:PriceDays 30. These are advisory intervals. Review changes to linked products before relying on stock. Price checks use separate company-scoped PriceCheck records in TallyEntries.

## Test

Close Tally and wait for a failed cycle. Verify Offline and unchanged previous successful times. Reopen the test company and verify Online after a successful retry. Stop the connector for over ten minutes to test silence, then restart it. Verify shortages require acknowledgement at approval and a change to the ERP price requires a fresh revision before approval. Sign out and back in to test the optional shortcut. Test with fictional data only.

## Link a product and quote with a stock shortage

1. In the correct company, check the ERP link and SKU in Tally stock. For example, a Tally item Cement with unit Bag needs an ERP product with exactly that unit.
2. An admin opens Tally sync, selects Products and stock, searches by Tally name and selects Review. Choose the existing ERP record, or Create a new record and enter a unique SKU. Confirm the approved price and select Apply to ERP. This updates the ERP product name and price. It does not edit Tally.
3. Reopen Enquiries to reload the product list. Match products shows the last observed balances. Unlinked Tally items are informational until approved. Never substitute a similarly named item or assume a unit conversion.
4. All verified numeric balances allow quotations. If the total requested for a product exceeds its balance, including zero or negative stock, a warning appears. In Quotations, review the warning, confirm the recipient and acknowledge the balance before approval. Refresh if stock changes. The PDF includes a replenishment condition without exposing internal quantities. Share the approved PDF manually with the verified recipient. No automatic mail is sent.
5. Record receipts in Tally, then sync. Refresh the quotation to see the current balance. The existing approved PDF retains its original terms. A new revision requires approval. Unknown and stale balances warn without blocking approval.

## Working from one email enquiry

1. Check the company and sender. For each requested line, an admin can select Find & link Tally item. Search by Tally name. Clear the search to see all items. Sales users can use existing links.
2. For Cement, choose the existing CEM100 with unit Bag, check the pack size and selling price and select Link product. If there is no ERP record, choose Create a new product and enter a unique SKU. A matching name alone never saves a link. If the Tally item is absent, select the ERP product and link it later.
3. Check quantities and date, confirm and prepare the draft. Review the quote below the email. Acknowledge any shortage, verify the recipient, rates, tax and validity, then approve.
4. Prepare email with PDF downloads an unsent .eml with the approved attachment. Use a compatible desktop client. For Gmail in a browser, download the approved PDF, open Compose in Gmail and attach the PDF manually. Check the sending account, recipient and revision before sending. ERP does not send or track delivery.
5. For several products use Product mapping. Filter by status, select rows or select page suggestions, then verify the list before applying up to 50 at once. Each row saves independently. Review failed names before retrying. Remap by choosing another eligible SKU. Unlink removes only the link and price approval. Link history shows the latest 20 changes per item.

## Company information and terms
Open General as an administrator. Check the business name and enter GSTIN, contact details and address. Enter shared terms once and optional defaults by document type. New quotations include both, plus any additional terms entered under Prepare draft or Change terms. Create a revision to update older quotes. Use printable English for PDFs.

Customers use the last approved Tally address unless you enter a billing address in ERP. Clear that field to follow Tally again. In Tally finance, open Vouchers and expand a purchase order, sales order or invoice to save additional conditions locally. The first save retains the defaults. No entry is posted to Tally.
