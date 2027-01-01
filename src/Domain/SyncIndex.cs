using System.Security.Cryptography;
using System.Text.Json;
using MySuccess.Domain.Finance;

namespace MySuccess.Domain;

// Proof of the complete source state, including rows omitted from an incremental upload.
// Null proof is the legacy full-snapshot contract. Never infer deletion from absence.
public record SyncProof(string? Basis, string Result, bool KeepBills = false);
public record SyncIndex(Dictionary<string,string> Rows, string Bills, string Versions)
{
    // Roll over at 02:00 IST (20:30 UTC).
    public static DateTime Day(DateTimeOffset time) => time.UtcDateTime.AddMinutes(210).Date;
    public static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    public static string Key(string kind, string? id) => kind + Hash(kind + "/" + id);
    public string Root() => Hash(new { Items = Rows.OrderBy(x => x.Key,StringComparer.Ordinal).ToArray(), Bills });
    public bool Covers(SyncIndex prior) => prior.Rows.Keys.All(Rows.ContainsKey);
    public bool Changed(string kind, string? id, SyncIndex prior) =>
        !prior.Rows.TryGetValue(Key(kind,id),out var old) || Rows[Key(kind,id)] != old;

    static void Add<T>(Dictionary<string,string> rows, string kind, string? id, T row)
    {
        if (string.IsNullOrWhiteSpace(id) || !rows.TryAdd(Key(kind,id),Hash(row)))
            throw new InvalidDataException("Missing or duplicate source ID");
    }
    public static SyncIndex Masters(TallyBatch batch)
    {
        var rows = new Dictionary<string,string>();
        foreach (var x in batch.Products) Add(rows,"P",x.Key,x);
        foreach (var x in batch.Customers) Add(rows,"C",x.Key,x);
        return new(rows,"","");
    }
    public static SyncIndex Finance(FinanceBook book, SyncIndex? unchangedVouchers = null)
    {
        var rows = new Dictionary<string,string>();
        foreach (var x in book.Ledgers) Add(rows,"L",x.Guid,x);
        if (unchangedVouchers == null)
        {
            foreach (var x in book.Vouchers) Add(rows,"V",x.Guid,x);
        }
        else foreach (var x in unchangedVouchers.Rows.Where(x => x.Key.StartsWith('V'))) rows.Add(x.Key,x.Value);
        return new(rows,Hash(book.Bills),unchangedVouchers?.Versions ?? VoucherVersions(book.Vouchers));
    }

    // A version-only pass is usable only when all voucher identities and versions are available.
    public static string VoucherVersions(Voucher[] rows)
    {
        if (rows.Length == 0 || rows.Any(x => string.IsNullOrWhiteSpace(x.Guid) || x.AlterId is null or <= 0)
            || rows.Select(x => x.Guid).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Length) return "";
        return Hash(rows.OrderBy(x => x.Guid,StringComparer.Ordinal)
            .Select(x => new { x.Guid, x.AlterId, x.Cancelled, x.Optional }).ToArray());
    }

    public static T[] Merge<T>(IEnumerable<T> saved,T[] changes,Func<T,string?> id) where T:class
    {
        var result = saved.ToDictionary(x => id(x)!,StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in changes)
        {
            if (x == null || string.IsNullOrWhiteSpace(id(x)) || !seen.Add(id(x)!))
                throw new InvalidDataException("Missing or duplicate change ID");
            result[id(x)!] = x;
        }
        return result.Values.ToArray();
    }
}
