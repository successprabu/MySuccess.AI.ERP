using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain.Finance;
using MySuccess.Domain;

namespace MySuccess.Api;

public record VoucherNote(string Guid, [System.ComponentModel.DataAnnotations.StringLength(2000)] string? Extra);
public record SavedTerms(string Guid, string Terms, string Extra);
public record PilotFiles(string Summary, string Ledgers, string Vouchers);
public record PilotSummary(string Company, DateOnly From, DateOnly To, int LedgerCount, int VoucherCount);

public static partial class TallyPilotRoutes
{
    private static void MapFinance(IEndpointRouteBuilder app, RouteGroupBuilder admin)
    {
        static bool Enabled(AccountingProfile settings, Guid company) =>
            company != Guid.Empty && company == settings.GetValue<Guid>("CompanyId")
            && settings.GetValue<bool>("Tally:Finance") && !string.IsNullOrWhiteSpace(settings["Tally:Company"]);
        static IQueryable<TallyEntry> Scope(ErpDb db, Guid company) =>
            db.TallyEntries.Where(x => x.CompanyId == company);
        static string Period(AccountingProfile settings) =>
            settings["Tally:From"] + "_" + settings["Tally:To"];

        app.MapGet("/api/tally/finance/poll", async Task<IResult> (HttpRequest request, AccountingProfile config, ErpDb db) =>
        {
            var company = config.GetValue<Guid>("CompanyId");
            if (!Enabled(config, company) || !await Authorized(request,config,db)) return Results.Unauthorized();
            var period = Period(config);
            return Results.Ok(new { requested = await Scope(db,company).AnyAsync(x =>
                x.Kind == "FinanceRequest" && x.SourceKey == period && x.Payload == "Pending") });
        });

        admin.MapPost("/finance/request", (ClaimsPrincipal user, AccountingProfile config, ErpDb db) => Atomic(db, async () =>
        {
            var company = user.CompanyId();
            if (!Enabled(config, company) || !await Paired(db,company,config)) return Results.Conflict(new { error = "Create a connector key under Tally sync first." });
            var period = Period(config);
            var item = await Scope(db,company).SingleOrDefaultAsync(x => x.Kind == "FinanceRequest" && x.SourceKey == period);
            if (item == null) db.Add(item = new TallyEntry { CompanyId = company, Kind = "FinanceRequest", SourceKey = period, Payload = "" });
            item.Payload = "Pending";
            item.Stamp = DateTime.UtcNow;
            return Results.NoContent();
        }));

        app.MapPost("/api/tally/finance", async Task<IResult> (HttpRequest request, AccountingProfile config, ErpDb db, FinancePush input) =>
        {
            var company = config.GetValue<Guid>("CompanyId");
            if (!Enabled(config,company) || !await Authorized(request,config,db)) return Results.Unauthorized();
            if (input.Company != config["Tally:Company"] || input.Run == Guid.Empty)
                return Results.BadRequest();
            return await Atomic(db, async () =>
            {
                var now = DateTime.UtcNow;
                var stamp = input.Captured.UtcDateTime;
                var period = Period(config);
                var rows = Scope(db,company);
                var key = input.Run.ToString("N");
                var prior = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceRun" && x.SourceKey == key);
                if (prior != null) return prior.Payload.StartsWith("OK ") ? Results.NoContent() : Results.Conflict();
                var pending = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceRequest" && x.SourceKey == period);
                if (pending != null && pending.Stamp <= stamp) pending.Payload = "Done";
                IResult Log(string message, bool ok = false)
                {
                    db.Add(new TallyEntry { CompanyId = company, Kind = "FinanceRun", SourceKey = key, Payload = message,
                        Stamp = now, Accepted = period });
                    return ok || input.Book == null ? Results.NoContent() : Results.Conflict(new { error = message });
                }
                if (stamp < now.AddMinutes(-10) || stamp > now.AddMinutes(1)) return Log("Check connector clock or export duration");
                if (input.Book is not {} book) return Log(input.Failure switch
                {
                    "Offline" => "Tally unavailable",
                    "Ledger" => "Check ledger collection and XML",
                    "Voucher" => "Check voucher collection, dates and amounts",
                    _ => "Invalid finance export"
                });
                if (book.Company != input.Company || $"{book.From:yyyy-MM-dd}_{book.To:yyyy-MM-dd}" != period)
                    return Log("Company or period mismatch");
                var saved = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceBook" && x.SourceKey == period);
                if (saved != null && (saved.Stamp >= stamp || saved.Accepted != input.Company))
                    return Log("Stale snapshot or company changed");
                var mark = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceCursor" && x.SourceKey == period);
                if (mark != null && mark.Accepted != config.Provider) return Log("Source change requires review");
                if (book.Ledgers == null || book.Vouchers == null) return Log("Missing collections");
                var priorBook = saved == null ? null : JsonSerializer.Deserialize<FinanceBook>(saved.Payload);
                var mode = input.Proof?.Basis == null ? "Full" : "Delta";
                var sentLedgers = book.Ledgers.Length;
                var sentVouchers = book.Vouchers.Length;
                Reconciliation report;
                string result;
                try
                {
                    if (input.Proof?.Basis is {} basis)
                    {
                        if (mark == null || mark.Payload != basis || priorBook == null)
                            return Log("Checkpoint mismatch. Full reconciliation required.");
                        if (input.Proof.KeepBills && book.Bills != null) return Log("Ambiguous bills");
                        book = book with {
                            Ledgers = SyncIndex.Merge(priorBook.Ledgers,book.Ledgers,x => x.Guid),
                            Vouchers = SyncIndex.Merge(priorBook.Vouchers,book.Vouchers,x => x.Guid),
                            Bills = input.Proof.KeepBills ? priorBook.Bills : book.Bills
                        };
                    }
                    else if (input.Proof?.KeepBills == true) return Log("Full export needs bill status");
                    report = Reconcile.Check(book,priorBook);
                    result = SyncIndex.Finance(book).Root();
                    if (input.Proof != null && input.Proof.Result != result)
                        return Log("Incomplete changes. Full reconciliation required.");
                }
                catch (InvalidDataException e) { return Log(e.Message); }
                if (mark == null) db.Add(mark = new TallyEntry { CompanyId = company, Kind = "FinanceCursor",
                    SourceKey = period, Payload = "" });
                mark.Stamp = stamp;
                mark.Accepted = config.Provider;
                mark.Payload = result;
                if (saved == null) db.Add(saved = new TallyEntry { CompanyId = company, Kind = "FinanceBook",
                    SourceKey = period, Payload = "" });
                saved.Stamp = stamp;
                saved.Accepted = input.Company;
                saved.Payload = JsonSerializer.Serialize(book);
                return Log($"OK · {mode} received {sentLedgers} ledgers, {sentVouchers} vouchers · {book.Ledgers.Length} ledgers · {book.Vouchers.Length} vouchers · Bills {report.BillStatus}", true);
            });
        });

        // Preview is stateless and available only in the loopback Windows kit.
        admin.MapPost("/finance/preview", (ClaimsPrincipal user, AccountingProfile config, HttpContext context, PilotFiles input) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            if (!Enabled(config,user.CompanyId()) || !config.GetValue<bool>("Tally:LocalPreview") ||
                context.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
                return Results.Forbid();
            try
            {
                if (input.Summary == null || input.Ledgers == null || input.Vouchers == null) return Results.BadRequest();
                var options = JsonSerializerOptions.Web;
                var header = JsonSerializer.Deserialize<PilotSummary>(input.Summary,options);
                if (header == null || header.Company != config["Tally:Company"] ||
                    $"{header.From:yyyy-MM-dd}_{header.To:yyyy-MM-dd}" != Period(config))
                    return Results.BadRequest(new { error = "The export company or dates differ from the local pilot." });
                var ledgers = JsonSerializer.Deserialize<Ledger[]>(input.Ledgers,options);
                var vouchers = JsonSerializer.Deserialize<Voucher[]>(input.Vouchers,options);
                if (ledgers == null || vouchers == null || header.LedgerCount != ledgers.Length || header.VoucherCount != vouchers.Length)
                    return Results.BadRequest(new { error = "Export counts differ from the summary." });
                var report = Reconcile.Check(new(header.Company,header.From,header.To,ledgers,vouchers,null));
                return Results.Ok(new { header.Company, header.From, header.To, report, preview = true,
                    totals = report.Transactions.Where(x => x.Status == "Balanced").GroupBy(x => x.Voucher.VoucherType)
                        .Select(g => new {type=g.Key,count=g.Count(),value=g.Sum(x => x.Value)}) });
            }
            catch (JsonException) { return Results.BadRequest(new { error = "Select the three original JSON files from the same export." }); }
            catch (InvalidDataException e) { return Results.BadRequest(new { error = e.Message }); }
        });

        static string NoteKey(AccountingProfile config, string guid) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new[] { config.Provider, config["Tally:Company"], guid }))));

        admin.MapPut("/finance/terms", (VoucherNote input, ClaimsPrincipal user, AccountingProfile config, ErpDb db) =>
            Atomic(db, async () =>
            {
                var company = user.CompanyId();
                if (!Enabled(config,company) || string.IsNullOrWhiteSpace(input.Guid)) return Results.Forbid();
                var rows = Scope(db,company);
                var period = Period(config);
                var saved = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceBook" && x.SourceKey == period &&
                    x.Accepted == config["Tally:Company"]);
                var voucher = saved == null ? null : JsonSerializer.Deserialize<FinanceBook>(saved.Payload)!
                    .Vouchers.FirstOrDefault(v => v.Guid == input.Guid);
                var kind = voucher?.VoucherType switch {
                    "Purchase Order" => "PO", "Sales Order" => "SO",
                    "Sales" or "Purchase" or "Invoice" or "Sales Invoice" or "Purchase Invoice" => "Invoice",
                    _ => null
                };
                if (kind == null) return Results.NotFound();
                var key = NoteKey(config,input.Guid);
                var row = await rows.SingleOrDefaultAsync(x => x.Kind == "VoucherTerms" && x.SourceKey == key);
                var terms = row == null ? (await DocumentSettings.Get(db,company,config)).For(kind)
                    : JsonSerializer.Deserialize<SavedTerms>(row.Payload)!.Terms;
                if (row == null) db.Add(row = new TallyEntry { CompanyId=company, Kind="VoucherTerms", SourceKey=key, Payload="" });
                var note = new SavedTerms(input.Guid,terms,input.Extra?.Trim() ?? "");
                row.Payload = JsonSerializer.Serialize(note);
                row.Stamp = DateTime.UtcNow;
                return Results.Ok(note);
            }));

        admin.MapGet("/finance", async Task<IResult> (ClaimsPrincipal user, AccountingProfile config, ErpDb db, HttpResponse response) =>
        {
            response.Headers.CacheControl = "private, no-store";
            var company = user.CompanyId();
            if (!Enabled(config,company)) return Results.Forbid();
            var rows = Scope(db,company).AsNoTracking();
            var period = Period(config);
            var saved = await rows.SingleOrDefaultAsync(x => x.Kind == "FinanceBook" && x.SourceKey == period &&
                x.Accepted == config["Tally:Company"]);
            var pending = await rows.AnyAsync(x => x.Kind == "FinanceRequest" && x.SourceKey == period && x.Payload == "Pending");
            var history = await rows.Where(x => x.Kind == "FinanceRun" && x.Accepted == period)
                .OrderByDescending(x => x.Id).Take(10).Select(x => new { x.Id,x.Stamp,x.Payload }).ToListAsync();
            var book = saved == null ? null : JsonSerializer.Deserialize<FinanceBook>(saved.Payload);
            var report = book == null ? null : Reconcile.Check(book);
            var totals = report?.Transactions.Where(x => x.Status == "Balanced").GroupBy(x => x.Voucher.VoucherType)
                .Select(g => new { type = g.Key, count = g.Count(), value = g.Sum(x => x.Value) });
            var settings = await DocumentSettings.Get(db,company,config);
            var links = await (from link in rows
                join customer in db.Customers on link.TargetId equals (int?)customer.Id
                where link.Kind == "Customer" && link.Accepted != null && customer.CompanyId == company
                select new { link.SourceKey, customer }).ToListAsync();
            var addresses = await DocumentSettings.Addresses(db, company, links.Select(x => x.customer.Id).ToArray());
            var contacts = links.Select(x => new { guid=x.SourceKey, party=DocumentSettings.Buyer(x.customer,addresses) });
            var keys = book?.Vouchers.Where(v => !string.IsNullOrEmpty(v.Guid)).Select(v => NoteKey(config,v.Guid!)).ToHashSet();
            var notes = await rows.Where(x => x.Kind == "VoucherTerms").ToListAsync();
            var savedTerms = notes.Where(x => keys?.Contains(x.SourceKey) == true)
                .Select(x => JsonSerializer.Deserialize<SavedTerms>(x.Payload));
            return Results.Ok(new { seller=settings.Seller, contacts, savedTerms,
                defaults=new { po=settings.For("PO"), so=settings.For("SO"), invoice=settings.For("Invoice") },
                company = config["Tally:Company"], from = config["Tally:From"], to = config["Tally:To"],
                history, pending, last = saved?.Stamp, stale = saved == null || saved.Stamp < DateTime.UtcNow.AddMinutes(-Age(config))
                    || history.FirstOrDefault()?.Payload.StartsWith("OK ") != true, report, totals });
        });
    }
}
