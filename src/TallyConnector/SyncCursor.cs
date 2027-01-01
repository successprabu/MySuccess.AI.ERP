using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MySuccess.Domain;
using MySuccess.Domain.Finance;

// No raw ledger names, vouchers, key or source identifiers on disk.
sealed class SyncCursor
{
    sealed record Checkpoint(DateTimeOffset Full,SyncIndex Index);
    readonly string path;
    readonly ILogger log;
    Checkpoint? saved;
    SyncIndex? pending;
    bool full;
    public SyncCursor(IConfiguration config,string dataset,ILogger logger)
    {
        log = logger;
        var directory = config["Sync:Directory"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MySuccess","Tally","v45");
        var scope = SyncIndex.Hash(new[] { config["Erp:Url"],config["Erp:ApiKey"],config["Tally:Company"],
            config["Tally:From"],config["Tally:To"],"tally",dataset });
        path = Path.Combine(directory,scope + ".json");
        try
        {
            if (File.Exists(path))
            {
                var candidate = JsonSerializer.Deserialize<Checkpoint>(File.ReadAllBytes(path));
                if (candidate?.Index?.Rows != null && candidate.Index.Bills != null && candidate.Index.Versions != null)
                    saved = candidate;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { log.LogWarning("Checkpoint unavailable. Full reconciliation required."); }
    }

    // 02:00 India time. A missed night runs on the next successful export.
    static DateTime Day(DateTimeOffset time) => time.UtcDateTime.AddMinutes(210).Date;
    public SyncIndex? Prior(DateTimeOffset now) => saved != null && saved.Full <= now &&
        Day(saved.Full) == Day(now) ? saved.Index : null;

    public TallyAttempt Prepare(TallyAttempt input)
    {
        if (input.Batch is not {} batch) return input;
        pending = SyncIndex.Masters(batch);
        var old = Prior(batch.Captured);
        full = old == null || !pending.Covers(old);
        if (full) return input with { Proof = new(null,pending.Root()) };
        var changed = batch with {
            Products = batch.Products.Where(x => pending.Changed("P",x.Key,old!)).ToArray(),
            Customers = batch.Customers.Where(x => pending.Changed("C",x.Key,old!)).ToArray()
        };
        log.LogInformation("Master delta: {Products} products, {Customers} customers.",changed.Products.Length,changed.Customers.Length);
        return input with { Batch = changed, Proof = new(old!.Root(),pending.Root()) };
    }

    public FinancePush Prepare(FinancePush input,bool sameVouchers)
    {
        if (input.Book is not {} book) return input;
        var old = Prior(input.Captured);
        if (sameVouchers && old == null) throw new InvalidDataException();
        pending = SyncIndex.Finance(book,sameVouchers ? old : null);
        full = old == null || !pending.Covers(old);
        if (full)
        {
            if (sameVouchers) throw new InvalidDataException("Full export needed");
            return input with { Proof = new(null,pending.Root()) };
        }
        var keep = pending.Bills == old!.Bills;
        var changed = book with {
            Ledgers = book.Ledgers.Where(x => pending.Changed("L",x.Guid,old)).ToArray(),
            Vouchers = book.Vouchers.Where(x => pending.Changed("V",x.Guid,old)).ToArray(),
            Bills = keep ? null : book.Bills
        };
        log.LogInformation("Finance delta: {Ledgers} ledgers, {Vouchers} vouchers, bills changed: {Bills}.",
            changed.Ledgers.Length,changed.Vouchers.Length,!keep);
        return input with { Book = changed, Proof = new(old.Root(),pending.Root(),keep) };
    }

    public void Reset() { saved = null; pending = null; }
    public void Commit(DateTimeOffset captured)
    {
        if (pending == null) throw new InvalidOperationException();
        saved = new(full ? captured : saved!.Full,pending);
        pending = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(saved));
            File.Move(temp,path,true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { log.LogWarning("Checkpoint is memory-only. Verify local folder permissions."); }
        if (full) log.LogInformation("Full reconciliation accepted.");
    }
}
