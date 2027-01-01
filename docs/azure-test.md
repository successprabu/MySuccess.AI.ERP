# Azure test and customer isolation

Use the [Windows instructions](../azure-test/README.txt). Azure App Service holds the SQL connection. Only the test site mysuccesserpapi enables the Bhrama Enterprises profile for FY 2025–26. Its default company ID belongs exclusively to the test tenant. No client onboarding is authorized.

## Company boundaries

Configure Clients:{client}:Primary with the primary company GUID and Clients:{client}:Companies:{company GUID without hyphens} with each display name, including the primary company. Duplicate ownership fails startup. Unlisted companies are isolated. GET /api/auth/companies lists permitted choices. X-Erp-Company selects one authorized company per request. The hosted test admin can switch between Bhrama Enterprises and an empty second company without an accounting connection. All primary company admins have group access, so assign that role only to client-wide administrators. Other users stay in their home company. Company selection reloads the UI and discards unsaved edits.

Messaging is pending. Bind each mailbox, WhatsApp business number, conversation, attachment, queue item and delivery log to a verified client and company. Reject ambiguous routing and test replay and cross-client access before enabling any delivery.

Each company needs a distinct immutable CompanyId, its own users and an independently revocable connector key. A customer master is a buyer within that business. Tenant admins create users only in their own company. Never move a user between companies while tokens are active. User emails are globally unique in this pilot.

The server resolves the signed-in company for staff. For connectors it looks up the SHA-256 verifier, checks the tenant and active provider, and rejects expired or revoked keys. Never send the key in a URL. The test installer checks the provider, name and period before sending. Don't share devices or keys across tenants.

Additional profiles use Accounting:Sources:{company GUID without hyphens}:Provider, Company, From, To and Finance in server configuration. Provisioning the company's first admin is still an operator task. The CI sample profile is synthetic. Do not enable it on Azure. One source is supported per company. Existing tables and screen labels retain Tally names.

## Accounting adapter contract

Use HTTPS and X-Connector-Key. GET /api/accounting/v1/connection returns provider, company, from and to. GET poll and finance/poll under the same prefix return requested flags. POST sync accepts TallyAttempt (normalized products, customers, quantities and source IDs). POST finance accepts FinancePush (signed ledger and voucher snapshots). See tests/smoke.sh for JSON examples and /scalar for equivalent /api/tally schemas. Preserve run IDs on replay and keep source identifiers stable. Missing amounts remain unknown. Map source-specific fields in the adapter. Add fixture reconciliation and tenant isolation checks for each provider before activation. A different accounting system still requires its own adapter and testing.

## Acceptance and later cutover

Compare 53 ledgers and 44 vouchers with the previous export. Verify 12 unknown balances, Attendance, sales, receipts, stock units, optional bill allocations and totals separately. Repeat a sync, disconnect Tally, check stale status, restore and retry. Review master mappings before accepting them. No automatic accounting writes or customer messages.

Before client testing stop the worker, revoke its key, verify a restorable backup and inventory test records and dependencies. Obtain separate approval for any cleanup with precise tenant scope. Preserve schema, roles and unrelated records. Prefer a fresh tenant with new credentials. Confirm empty lists, cross-tenant denials, customer sign-off and source identity before connecting real books. For rollback stop ingestion and revert the app builds, retaining the additive table and all data.
