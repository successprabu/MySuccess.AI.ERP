# MySuccess AI ERP

Enquiry-to-payment pilot with role-based access, dashboard, customer and product masters, enquiries, versioned quotations, approved PDF downloads and read-only Tally stock import. Customer delivery, purchase orders, dispatch, invoicing and collections are pending.

## Phase 4.6 and 5.0

See [availability, optional startup and reviewed enquiry import](docs/availability.md). Drafting now requires fresh synced stock and current admin price confirmation for all lines. Use Tally sync to reconfirm existing mappings.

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

## Phase 4.4 and 4.5 · Incremental sync and automatic startup

Use MySuccess-Tally-Azure-Test-4.5.0-win-x64. See [installation](azure-test/README.txt) and [sync and recovery](docs/incremental-service.md). SQL uses the existing TallyEntries table. This release is for the Azure test company.

## Phase 4.3 · Azure SQL test

Use [the Azure connector checklist](azure-test/README.txt) and [tenant and adapter guide](docs/azure-test.md). The second PC runs only TallyPrime and the extracted Windows connector. No SQL installation is needed.

## Optional developer fallback · Local Tally finance

Download MySuccess-Tally-Finance-4.2-win-x64 from a successful CI run on phase-4/finance-pilot. Follow [the test kit instructions](pilot/README.txt) and [finance reconciliation guide](docs/finance-pilot.md). The local Windows pilot supports customer and supplier views, signed ledger reconciliation, a voucher register, optional bill balances and a temporary v0.3 file preview. No Azure deployment is required.

## Optional local connector

Phase 4 is an isolated, read-only pilot. Download the Windows x64 artifact from a successful CI run, extract it and follow [the second-PC checklist](pilot/README.txt). Use a fictional company and SQL Server Express LocalDB. Run Start-Pilot.cmd and open http://127.0.0.1:5084/index.html. The live website is separate. The Admin-only Tally sync page shows staged records, sync history, retry requests and mappings. No changes are sent to Tally.

See [Tally pilot operations](docs/tally-pilot.md) for the source configuration, field limitations and acceptance tests. A real installation and company-specific mapping still require validation.

## Checks

`dotnet run --project tests/Checks` runs the domain checks. `tests/smoke.sh` exercises a running API against an empty SQL Server; CI runs both on feature branches and pull requests.
