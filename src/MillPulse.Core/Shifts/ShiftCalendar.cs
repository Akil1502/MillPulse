namespace MillPulse.Core.Shifts;

public sealed record ShiftWindow(string Name, DateTimeOffset Start, DateTimeOffset End)
{
    public bool Contains(DateTimeOffset instant) => instant >= Start && instant < End;
}

/// <summary>
/// The three eight-hour shifts most Indian spinning mills run: A 06:00–14:00, B 14:00–22:00 and C 22:00–06:00,
/// in the plant's local time. Shift C crosses midnight.
/// </summary>
public sealed class ShiftCalendar(TimeZoneInfo plantTimeZone)
{
    private static readonly (string Name, TimeSpan Start)[] Shifts =
    [
        ("A", TimeSpan.FromHours(6)),
        ("B", TimeSpan.FromHours(14)),
        ("C", TimeSpan.FromHours(22)),
    ];

    private static readonly TimeSpan Length = TimeSpan.FromHours(8);

    public TimeZoneInfo TimeZone { get; } = plantTimeZone;

    public static IReadOnlyList<string> Names { get; } = Shifts.Select(s => s.Name).ToArray();

    public static bool IsShiftName(string? name) => name is not null && Names.Contains(name, StringComparer.Ordinal);

    /// <summary>
    /// The shift with this name on a production date. A production date's shift C starts at 22:00 that day and ends
    /// at 06:00 the next morning.
    /// </summary>
    public ShiftWindow Shift(DateOnly productionDate, string name)
    {
        var index = Array.FindIndex(Shifts, s => s.Name == name);
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(name), name, "Shifts are named A, B and C.");
        }

        var start = productionDate.ToDateTime(TimeOnly.MinValue) + Shifts[index].Start;
        var startOffset = new DateTimeOffset(start, TimeZone.GetUtcOffset(start));
        return new ShiftWindow(name, startOffset, startOffset + Length);
    }

    /// <summary>The production date a shift belongs to: the plant-local date it started on.</summary>
    public DateOnly ProductionDate(ShiftWindow shift) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(shift.Start, TimeZone).DateTime);

    /// <summary>The shift before this one.</summary>
    public ShiftWindow Previous(ShiftWindow shift) => ShiftAt(shift.Start - TimeSpan.FromMinutes(1));

    public ShiftWindow ShiftAt(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZone);
        var date = local.Date;
        var timeOfDay = local.TimeOfDay;

        string name;
        DateTime start;
        if (timeOfDay < Shifts[0].Start)
        {
            // Before 06:00 belongs to shift C, which started at 22:00 the previous day.
            (name, start) = (Shifts[^1].Name, date.AddDays(-1) + Shifts[^1].Start);
        }
        else
        {
            var shift = Shifts.Last(s => timeOfDay >= s.Start);
            (name, start) = (shift.Name, date + shift.Start);
        }

        var startOffset = new DateTimeOffset(start, TimeZone.GetUtcOffset(start));
        return new ShiftWindow(name, startOffset, startOffset + Length);
    }
}
