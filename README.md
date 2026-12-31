# MySuccess AI ERP

Enquiry-to-payment pilot. Working now: sign-in with roles (Admin, Sales, Viewer), dashboard, customers, products, enquiries, a sample quotation preview and a read-only Tally stock sync. Quotations from real data, PDFs, purchase orders, dispatch, invoices and collections are not built yet. Nothing is sent to anyone.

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

Add repository secrets `HOSTINGER_FTP_HOST`, `HOSTINGER_FTP_USER` and `HOSTINGER_FTP_PASSWORD`. Set the repository variable `HOSTINGER_FTP_DIR` if the site is not in `public_html` (an FTP account rooted in the site folder needs `.`). Pushes to `main` that change `web/` then upload the site.

If the site address changes, update `Cors__Origins__0` on the API. The API address is set in `web/src/app/api.ts`.

## Tally connector

Off by default. On the computer that can reach Tally, set `Tally__Enabled=true`, `Tally__Url` (for example `http://localhost:9000`), `Tally__Company`, `Erp__Url` and `Erp__ApiKey`, then `dotnet run --project src/TallyConnector`. On the API set `Tally__ApiKey` to the same random value (32 characters or more). It only exports stock items. It has not been verified against a real Tally company: compare the first sync with Tally's stock summary before relying on it.

## Checks

`dotnet run --project tests/Checks` runs the domain checks. `tests/smoke.sh` exercises a running API against an empty SQL Server; CI runs both on every branch other than `main`.
