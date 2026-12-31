using MySuccess.Domain;

static void Check(bool passes, string name)
{
    if (!passes) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
static bool Rejects(Action action)
{
    try { action(); return false; }
    catch (ArgumentOutOfRangeException) { return true; }
}
var quote = Demo.Calculate(new(1000, 500));
Check(quote.Subtotal == 17500 && quote.Tax == 3150 && quote.Total == 20650, "Quote total");
Check(quote.Lines[0].CanPack == 600 && quote.Lines[0].Shortage == 400, "Stock shortage");
Check(Demo.Open(1000, 0, 0) == 1000, "Packing alone leaves balance unchanged");
Check(Demo.Open(1000, 600, 0) == 400, "Partial dispatch");
Check(Demo.Open(1000, 1000, 0) == 0, "Final dispatch");
Check(Rejects(() => Demo.Open(1000, 1000, 1)), "Over-allocation rejected");
Check(Rejects(() => Demo.Calculate(new(-1, 500))), "Negative input rejected");
Check(Rejects(() => Demo.Calculate(new(0, 0))), "Empty quote rejected");
