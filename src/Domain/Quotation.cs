namespace MySuccess.Domain;

public record Request(int Bolts, int Nuts);
public record Line(string Sku, int Ordered, decimal Rate, int Available)
{
    public int CanPack => Math.Min(Ordered, Available);
    public int Shortage => Ordered - CanPack;
    public decimal Amount => Rate * Ordered;
}

public static class Demo
{
    public static object Status => new { mode = "demo", tally = "offline", sendingEnabled = false };

    public static Quote Calculate(Request input)
    {
        if (input.Bolts is < 0 or > 100000 || input.Nuts is < 0 or > 100000 ||
            input.Bolts + input.Nuts == 0)
            throw new ArgumentOutOfRangeException(nameof(input));

        Line[] lines = [new("M10 bolt", input.Bolts, 10m, 600), new("M12 nut", input.Nuts, 15m, 500)];
        decimal subtotal = lines.Sum(x => x.Amount);
        return new(lines, subtotal, decimal.Round(subtotal * 0.18m, 2, MidpointRounding.AwayFromZero));
    }

    public static int Open(int ordered, int dispatched, int cancelled)
    {
        if (ordered < 0 || dispatched < 0 || cancelled < 0 || (long)dispatched + cancelled > ordered)
            throw new ArgumentOutOfRangeException(nameof(dispatched));
        return ordered - dispatched - cancelled;
    }
}

public record Quote(Line[] Lines, decimal Subtotal, decimal Tax)
{
    public decimal Total => Subtotal + Tax;
}
