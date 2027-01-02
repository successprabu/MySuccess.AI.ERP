# Phase 5.2B • Customer purchase orders and internal sales orders

## Try the workflow

Use a test company, an active test buyer and a current approved quote. Sales or Admin opens Orders → Purchase orders. Choose manual entry and select the quote. Copy the PO number and order date, compare the suggested buyer, units, rates, GST, address, terms and date with the original. Remove omitted items and enter only ordered quantities. Compare again after any edit. Never treat quoted values as proof of a PO.

For a quotation of 150 bags, enter 100 for TEST-PO-01. Accept the PO and open Sales orders. The pending draft leaves 50 bags available to order. An Admin verifies the record, then approves or rejects. A rejection needs a reason, releases the quantity, reopens the source email if linked and permits correction using the original PO number. Approved orders do not reserve stock or send messages. Remaining quantity here is unconverted quote quantity, not dispatch balance.

A changed price, tax, terms, requested delivery or address requires an Admin exception with an agreed reason. Resolve identity, revision, expiry, SKU, unit and excess quantity errors first. Select the original quotation and verify the actual sender. Manual entry requires the reviewer to check the buyer. Register a new quotation revision where necessary. Prior orders count across revisions of the same enquiry and SKU.

## Gmail and n8n

Existing WF-01 can stay in service. Under Enquiries → Email enquiries, choose Move to Orders as a PO for held customer messages, including attachments. Return a misclassified PO to enquiry review from the same screen.

For automatic subject filtering, import automation/n8n/WF-04-orders.json as an inactive replacement for WF-01 in the company's private test project. Do not activate both. This workflow searches inbound inbox subjects containing purchase order, PO, quotation or RFQ, without requiring ERP-TEST. Only enable it on an authorized dedicated mailbox. Use a single matching Gmail OAuth credential for Test RFQs, Mailbox identity and Original message. Where needed, restrict HTTP credential access to gmail.googleapis.com. Bind an OpenAI credential to Extract RFQ and the matching X-Mail-Key header credential to ERP intake. Check the API hostname and test with synthetic data. Do not pin credentials or messages.

Try a subject of Purchase Order TEST-PO-02 and a plain text body containing the exact quoted customer, reference, SKU, ordered quantity, unit, unit rate, GST, order and delivery dates. Verify the extraction in Orders and compare with the source. Only a unique exact reference is suggested. Ambiguous inputs and attachments require manual review. Gmail attachments are never automatically forwarded to AI. Unrelated and failed classifications go to review. Payment posting and external sending are excluded.

## Optional PDF extraction

Disabled by default. The operator must provision a trusted private clamd scanner on port 3310, with current signatures, limits appropriate for PDFs and no public exposure. Configure OrderPdf__ScannerHost and a separate OrderPdf__Companies__<company GUID without hyphens>__ApiKey in API secret settings only after authorizing processing for that company. The key is for OpenAI Responses. Upload a PDF up to 4 MB from Orders. Only an explicit clean scan allows extraction. A declined scan or failed model response leaves manual entry available. Only submit documents approved for this external processing. The API requests store=false, keeps no PDF file and records the submitted fingerprint with reviewed order data. The fingerprint is a duplicate hint, not an authenticity check.

## Recovery

If Gmail intake returns 401, check the selected company, mailbox, key expiry and UTC clock. Reissue the intake key from Configure Gmail intake retaining existing settings, then replace X-Mail-Key in that company's n8n credentials immediately. Reconnect Google OAuth separately if Gmail fails. Reprocess the same Gmail message ID to check duplicate protection. For rollback deactivate WF-04 and use WF-01 with ERP-TEST again. Do not delete order records or roll back persisted data. Keep handling existing orders on a compatible API.
