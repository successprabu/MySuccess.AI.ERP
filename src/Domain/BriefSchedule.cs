namespace MySuccess.Domain;

public record BriefRecipient(Guid Id, string Name, string Role, string Channel, string Email, string Phone,
    bool Enabled, string Morning, string Midday, string Evening, string Frequency, bool Critical);

public record BriefSchedule(bool Enabled, string Zone, int[] Days, DateOnly[] Holidays,
    string Morning, string Midday, string Evening, BriefRecipient[] Recipients)
{
    public static BriefSchedule Default => new(false,"Asia/Kolkata",[1,2,3,4,5,6,0],[],"08:00","","20:00",[]);

    public static bool ValidTime(string? time) => time == "" ||
        TimeOnly.TryParseExact(time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out _);

    public bool Working(DateOnly date) => Days.Contains((int)date.DayOfWeek) && !Holidays.Contains(date);

    public IEnumerable<string> Due(BriefRecipient person, DateTime local)
    {
        var today = DateOnly.FromDateTime(local);
        if (!Enabled || !person.Enabled || !Working(today)) yield break;
        var start = person.Frequency switch {
            "Weekly" => today.AddDays(-((int)today.DayOfWeek + 6) % 7),
            "Monthly" => new DateOnly(today.Year,today.Month,1),
            _ => today
        };
        for (var d = start; d < today; d = d.AddDays(1))
            if (Working(d)) yield break;

        foreach (var (slot,value,standard) in new[] {
            ("Morning",person.Morning,Morning), ("Midday",person.Midday,Midday), ("Evening",person.Evening,Evening) })
        {
            var time = value == "" ? standard : value;
            if (!TimeOnly.TryParseExact(time,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out var at)) continue;
            var delay = local - today.ToDateTime(at);
            if (delay >= TimeSpan.Zero && delay < TimeSpan.FromMinutes(30)) yield return slot;
        }
    }
}
