# Phases 4.4 and 4.5

Use the [Windows test installation checklist](../azure-test/README.txt). Only the Bhrama Enterprises test profile is enabled. A Windows host, one active connector per company and an interactive TallyPrime session with its local XML server are required. The service starts independently of user login and retries when the source or Azure is offline.

## What changes on each cycle

The first successful export per dataset builds a baseline. The connector reads products, customer ledgers, financial ledgers and bill balances locally. Current quantities and balances can change even when master IDs and versions stay the same. When all voucher versions exist it requests a smaller list of IDs, dates, versions and cancellation flags first. With an unchanged index it skips voucher details. Otherwise it reads full voucher details and compares individual records. Missing versions fall back to the detailed read. This is incremental network sync with local reconciliation, not a Tally change feed.

Only changed products, customers, ledgers and vouchers travel to Azure on a delta. Bills use a collection replacement on change because no verified stable bill ID exists. Unavailable is distinct from a paid or empty account. The existing finance book is still a single period JSON document in SQL. The API reconstructs and validates it in memory. A change can rewrite that document. The stock table updates by name inside company scope and the staged master identity remains the source GUID. A verified name change can replace a derived stock row. Unknown quantities never enter the numeric stock projection. A heartbeat records a successful check even with no changed rows.

## Consistency and recovery

The server reads the company from the authorized connector profile. The master and finance checkpoints are independent TallyEntries with provider validation and finance period keys. The server merges changes under a serializable transaction, validates the complete result and compares the full content fingerprint. The fingerprint is a consistency check, not authentication. Duplicate run IDs are idempotent. Missing source IDs, conflicting quantities, older versions and incomplete exports block replacement. Cancellations remain visible and excluded from balanced totals. A deletion requires operator reconciliation, never remove prior business data automatically.

The local cache contains fingerprints only, scoped by endpoint, credential, company, dataset and dates. It is replaced after API acceptance. Missing or unreadable cache, changed key, stale base, removed IDs or a new business day force a full read. The day rolls over at 02:00 IST and a missed run catches up on the next cycle. Each worker can retry independently. Check the last successful time and history in both screens. Compare Tally totals and review discrepancies before approval.

## Service operations

The Windows service uses delayed automatic start, LocalService with a service SID, a restricted enrollment directory, Windows DPAPI machine protection and a writable checkpoint subdirectory. Only enroll on the test PC. Never put a key in a command, an environment variable for the service, a log or the repository. The service retries initial pairing without accessing Tally until verification succeeds. A replacement key needs local renewal. Check Windows Application event warnings, the service state and ERP histories independently. No installer starts Tally or changes the firewall.

## Acceptance and rollback

1. Compare 19 products, 14 customers, 53 ledgers and 44 vouchers with the current test books. Record six previously unknown quantities separately. No customer sends.
2. Wait for a second cycle. Verify zero received rows on an unchanged source and unchanged totals. Change one test item, check only that item is received. Check an amended or cancelled voucher and sales totals.
3. Close Tally and verify retained data plus stale status. Restore it and verify recovery. Restart Windows, reopen only the test company and verify both histories advance. Verify a different client cannot see either dataset.
4. To roll back, stop and remove the service, revoke its key, issue a fresh test key and start the 4.3.7 console kit. The API still accepts complete legacy exports. No new migration is required. If reverting the API, stop new workers first and force a full sync with the old kit. Keep all SQL data and backups.
