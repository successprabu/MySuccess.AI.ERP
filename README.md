# MySuccess AI ERP

Local starter for the enquiry-to-payment pilot. Only the **sample quotation preview** is implemented. It uses fictional ABC Industries quantities and fixed illustrative rates in memory. No credentials, AI calls, customer data, accounting writes or live messages are needed.

## Run the demo locally

Install .NET 10 SDK and Node 22.12+ within the Node 22 line. From the repository root:

~~~sh
dotnet build MySuccess.slnx -m:1
dotnet run --project tests/Checks
dotnet run --project src/Api
~~~

Check http://127.0.0.1:5080/health. In another terminal:

~~~sh
cd web
npm install
npm start
~~~

Open http://localhost:4200 and click **Preview quotation**. Angular proxies /api to port 5080. Keep the first generated package-lock.json for reproducible installs. Run npm run build to verify the frontend.

POST /api/demo/quotation accepts {"bolts":1000,"nuts":500}. Expect ₹17,500 subtotal, ₹3,150 illustrative tax, ₹20,650 total and 400 bolts short. This is a packing estimate. Dispatch requires separate confirmation.

## Optional Docker Compose demo

Stop the local API first because Compose also binds 5080. Copy .env.example to .env. Supply two separate random 32-byte hex values and keep the encryption key stable. Never commit .env.

~~~sh
docker compose config --quiet
docker compose up -d --build
docker compose ps
~~~

Open http://localhost:5678, create a local owner, import automation/n8n/WF-02-demo.json and execute manually. It calls the API via the Compose network and returns the same quote. Leave the workflow inactive. Run Angular separately as above. Use docker compose down to stop without deleting volumes.

PostgreSQL initializes db/001.sql on first startup with a new volume. The demo does not persist requests yet. n8n stores its own state in a separate local volume. Pin tested images before deploying. Keep this unauthenticated demo local.

## Next work

AGENTS.md describes the target architecture and acceptance tests. The TallyConnector worker is deliberately offline. Confirm Tally version, stock units, company identity, approved pricing, bill allocations and invoice PDF access against a test company before adding read-only sync. Add authentication, company isolation, durable storage and approval history before connecting an inbox or AI model.
