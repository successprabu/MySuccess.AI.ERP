namespace MySuccess.Domain.Finance;

public record Bill(string LedgerName, string Name, string BillDate, decimal? ClosingBalance);
public record FinanceBook(string Company, DateOnly From, DateOnly To, Ledger[] Ledgers, Voucher[] Vouchers, Bill[]? Bills);
public record FinancePush(Guid Run, string Company, DateTimeOffset Captured, FinanceBook? Book, string? Failure, SyncProof? Proof = null);
public record LedgerCheck(Ledger Ledger, string Role, decimal Movement, decimal? Difference);
public record VoucherCheck(Voucher Voucher, string Status, decimal? Value);
public record Reconciliation(LedgerCheck[] Accounts, VoucherCheck[] Transactions, string BillStatus, Bill[] Bills);

public static class Reconcile
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    static bool Money(decimal? value) => value is > -1000000000000000m and < 1000000000000000m;
    static bool Named(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 450;
    static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    static void Versions(IEnumerable<(string? Id, long? Version)> incoming,
        IEnumerable<(string? Id, long? Version)> previous)
    {
        var versions = new Dictionary<string,long?>(Comparer);
        foreach (var row in incoming)
            Require(Named(row.Id) && versions.TryAdd(row.Id!, row.Version), "Missing or duplicate GUID");
        foreach (var row in previous)
            Require(versions.TryGetValue(row.Id!, out var v) && (row.Version == null || v >= row.Version),
                "Source GUID missing or older AlterID. Review the export.");
    }

    public static Reconciliation Check(FinanceBook book, FinanceBook? previous = null)
    {
        Require(Named(book.Company) && book.From.Year >= 1900 && book.From <= book.To &&
            book.To.DayNumber - book.From.DayNumber <= 365, "Invalid export period");
        Require(book.Ledgers is { Length: > 0 and <= 20000 } && book.Vouchers is { Length: <= 50000 } &&
            book.Ledgers.All(x => x != null) && book.Vouchers.All(x => x != null), "Incomplete collection");
        Versions(book.Ledgers.Select(x => (x.Guid, x.AlterId)), previous?.Ledgers.Select(x => (x.Guid, x.AlterId)) ?? []);
        Versions(book.Vouchers.Select(x => (x.Guid, x.AlterId)), previous?.Vouchers.Select(x => (x.Guid, x.AlterId)) ?? []);
        var moves = new Dictionary<string,decimal>(Comparer);
        foreach (var l in book.Ledgers)
            Require(Named(l.Name) && moves.TryAdd(l.Name, 0) && (l.OpeningBalance == null || Money(l.OpeningBalance))
                && (l.ClosingBalance == null || Money(l.ClosingBalance)), "Invalid or duplicate ledger");

        var transactions = new List<VoucherCheck>();
        foreach (var v in book.Vouchers)
        {
            Require(v.Date >= book.From && v.Date <= book.To && Named(v.VoucherType), "Check voucher type and date");
            var excluded = v.Cancelled ? "Cancelled" : v.Optional ? "Optional" :
                Comparer.Equals(v.VoucherType,"Attendance") ? "Attendance" : null;
            if (excluded != null)
            {
                transactions.Add(new(v,excluded,null));
                continue;
            }
            if (v.Entries == null || v.Entries.Count < 2) throw new InvalidDataException("Missing financial entries");
            decimal total = 0, positive = 0;
            foreach (var line in v.Entries)
            {
                if (line == null || !Named(line.LedgerName) || !moves.ContainsKey(line.LedgerName) || !Money(line.Amount))
                    throw new InvalidDataException("Unknown ledger or missing financial amount");
                var amount = line.Amount!.Value;
                moves[line.LedgerName] += amount;
                total += amount;
                if (amount > 0) positive += amount;
            }
            Require(total == 0, "Unbalanced voucher");
            transactions.Add(new(v,"Balanced",positive));
        }
        var accounts = book.Ledgers.Select(l => new LedgerCheck(l, l.Parent?.Trim().ToUpperInvariant() switch
        {
            "SUNDRY DEBTORS" => "Customer", "SUNDRY CREDITORS" => "Supplier", _ => "Other"
        }, moves[l.Name], l.ClosingBalance - l.OpeningBalance - moves[l.Name])).ToArray();

        var bills = book.Bills ?? [];
        var parties = accounts.Where(x => x.Role != "Other").ToDictionary(x => x.Ledger.Name, Comparer);
        var sums = new Dictionary<string,decimal>(Comparer);
        var keys = new HashSet<(string,string)>();
        var status = bills.Length == 0 ? "Unavailable" : "Matches ledger balances";
        foreach (var b in bills)
        {
            if (b == null || !Named(b.Name) || !Named(b.LedgerName) || !parties.ContainsKey(b.LedgerName)
                || !Money(b.ClosingBalance) || !keys.Add((b.LedgerName.ToUpperInvariant(),b.Name.ToUpperInvariant())))
                return new(accounts,transactions.ToArray(),"Unverified bill lines",[]);
            sums[b.LedgerName] = sums.GetValueOrDefault(b.LedgerName) + b.ClosingBalance!.Value;
        }
        if (bills.Length > 0 && parties.Values.Any(x => x.Ledger.ClosingBalance is decimal balance
            ? balance != sums.GetValueOrDefault(x.Ledger.Name) : sums.ContainsKey(x.Ledger.Name) || x.Movement != 0))
            status = "Difference from ledgers";
        return new(accounts,transactions.ToArray(),status,bills);
    }
}
