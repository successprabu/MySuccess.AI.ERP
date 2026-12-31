# MySuccess AI ERP

Enquiry-to-payment pilot with role-based access, dashboard, customer and product masters, enquiries, versioned quotations, approved PDF downloads and read-only Tally stock import. Customer delivery, purchase orders, dispatch, invoicing and collections are pending.

## Phase 3 · Quotations

1. Add an active customer with a verified email and active products with positive INR prices. Create an enquiry and change Review to Open.
2. In Quotations, choose the enquiry, enter a validity date and the applicable aggregate tax percentage. No tax rate is assumed. Create the draft.
3. Admin or Sales can review the recipient, lines and total. Reject or tick the verification box and approve. Approval marks the enquiry Quoted. No message is sent. The approver can be the drafter.
4. Download the current approved PDF. PDF fields currently require printable ASCII. Stock and dates need separate verification. A changed price or recipient, expired validity or newer revision blocks the old download. Create and approve a new revision to use updated details.
5. For example, 1,000 bolts at ₹10 and 500 nuts at ₹15 give ₹17,500 before tax. Entering 18% gives a ₹20,650 total. Rates come from the product master.

The migration adds QuoteRevisions with an enquiry foreign key and a unique company/enquiry/revision index. Apply the idempotent SQL only to the intended ERP database after authorization. Check /health/ready and the revision list. For rollback, restore the previous API and UI together and keep the added table for reconciliation. Never drop approved documents during a rollback.

## Run locally

Needs .NET 10 SDK, Node 22.12+ and SQL Server (Docker is enough).

~~~sh
export ConnectionStrings__Erp='Server=localhost;Database=erp;User Id=sa;Password=<password>;TrustServerCertificate=true'
export Database__MigrateOnStartup=true
export Seed__AdminEmail=you@example.com
export Seed__AdminPassword='<at least 10 chars, upper, lower, digit, symbol>'
dotnet run --project src/Api          # API docs at http://127.0.0.1:5080/scalar
cd web && npm ci && npm start          # http://localhost:4200
~~~

Or copy `.env.example` to `.env`, fill it in and run `docker compose up -d --build`.

Without a connection string the API still starts and serves `/health` and the sample quotation; other `/api` routes return 503.

## Azure SQL

1. Create the database, then run `db/migrate.sql` against it (Azure portal > Query editor). It is safe to run again.
2. In the App Service, set the SQLAzure connection string named `ERP`. Add `ERP_BOOTSTRAP_KEY` as an application setting with at least 32 random characters. Keep these values out of GitHub and browser storage.
3. Restart after applying the migrations. Check `/health/ready` for database and role readiness. A 503 indicates missing configuration, unavailable SQL, pending migrations or missing roles. The existing `/health` endpoint checks process liveness only.
4. On an empty installation, choose **Set up the first administrator** on the sign-in screen. Enter the key and a separate password. Remove the Azure key after success and sign in. The endpoint refuses further setup after the first user exists. Configuration-based seeding remains available for local tests.

Keep secrets out of the repository. It is public.

## Hostinger automatic deployment

Push changes under `web/` to `main` or run **Deploy Angular to Hostinger** manually on main. GitHub builds Angular, hashes assets and publishes only the browser output to the `hostinger` branch. The build job has read-only access and the publish job uses the GitHub Actions token. No FTP secrets are required.

In Hostinger Git, use `successprabu/MySuccess.AI.ERP`, branch `hostinger`, source `./`, destination `public_html`, automatic deployments enabled. Never connect the source branch directly to public_html. Compare the website's `/version.txt` with the deployed source commit. Roll back by reverting the relevant web change on main. A failed build leaves the last release intact.

If the site address changes, update `Cors__Origins__0` on the API. The API address is set in `web/src/app/api.ts`.

## Tally connector

Off by default. On the computer that can reach Tally, set `Tally__Enabled=true`, `Tally__Url` (for example `http://localhost:9000`), `Tally__Company`, `Erp__Url` and `Erp__ApiKey`, then `dotnet run --project src/TallyConnector`. On the API set `Tally__ApiKey` to the same random value (32 characters or more). It only exports stock items. It has not been verified against a real Tally company: compare the first sync with Tally's stock summary before relying on it.

## Local Tally ledger and voucher pilot

The standalone read-only prototype lives in [tools/TallyPilot](tools/TallyPilot/README.md). It uses .NET 8, exports XML and JSON to local files, and is independent of the existing stock-sync worker. On the Windows Tally test PC, open the official sample company and run the batch file or the commands in the pilot README. Validate the counts against Tally before integrating it with the ERP; voucher extraction and compilation have not yet been verified. Never commit raw responses or exports and do not expose port 9000 publicly.

## Checks

`dotnet run --project tests/Checks` runs the domain checks. `tests/smoke.sh` exercises a running API against an empty SQL Server; CI runs both on every branch other than `main`.
