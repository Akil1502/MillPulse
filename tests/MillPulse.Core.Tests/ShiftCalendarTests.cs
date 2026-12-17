using MillPulse.Core.Shifts;

namespace MillPulse.Core.Tests;

public sealed class ShiftCalendarTests
{
    private static readonly TimeZoneInfo India = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    private static readonly ShiftCalendar Calendar = new(India);
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);

    [Theory]
    [InlineData(6, 0, "A", 6)]
    [InlineData(13, 59, "A", 6)]
    [InlineData(14, 0, "B", 14)]
    [InlineData(21, 59, "B", 14)]
    [InlineData(22, 0, "C", 22)]
    [InlineData(23, 30, "C", 22)]
    public void Shift_follows_the_plant_clock(int hour, int minute, string expectedShift, int expectedStartHour)
    {
        var instant = new DateTimeOffset(2026, 12, 17, hour, minute, 0, Ist);

        var shift = Calendar.ShiftAt(instant);

        Assert.Equal(expectedShift, shift.Name);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, expectedStartHour, 0, 0, Ist), shift.Start);
        Assert.Equal(TimeSpan.FromHours(8), shift.End - shift.Start);
        Assert.True(shift.Contains(instant));
    }

    [Fact]
    public void Early_morning_belongs_to_shift_C_that_started_the_evening_before()
    {
        var instant = new DateTimeOffset(2026, 12, 18, 3, 15, 0, Ist);

        var shift = Calendar.ShiftAt(instant);

        Assert.Equal("C", shift.Name);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 22, 0, 0, Ist), shift.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 6, 0, 0, Ist), shift.End);
    }

    [Fact]
    public void Works_from_UTC_instants()
    {
        // 08:45 UTC is 14:15 in India: shift B.
        var shift = Calendar.ShiftAt(new DateTimeOffset(2026, 12, 17, 8, 45, 0, TimeSpan.Zero));

        Assert.Equal("B", shift.Name);
    }

    [Theory]
    [InlineData("A", 6, 0)]
    [InlineData("B", 14, 0)]
    [InlineData("C", 22, 0)]
    public void Shift_on_a_production_date(string name, int startHour, int dayOffset)
    {
        var shift = Calendar.Shift(new DateOnly(2026, 12, 17), name);

        Assert.Equal(new DateTimeOffset(2026, 12, 17 + dayOffset, startHour, 0, 0, Ist), shift.Start);
        Assert.Equal(new DateOnly(2026, 12, 17), Calendar.ProductionDate(shift));
    }

    [Fact]
    public void Shift_C_runs_into_the_next_morning_but_belongs_to_the_day_it_started()
    {
        var shift = Calendar.ShiftAt(new DateTimeOffset(2026, 12, 18, 2, 0, 0, Ist));

        Assert.Equal(new DateOnly(2026, 12, 17), Calendar.ProductionDate(shift));
        Assert.Equal(Calendar.Shift(new DateOnly(2026, 12, 17), "C"), shift);
    }

    [Fact]
    public void Previous_shift_wraps_across_days()
    {
        var a = Calendar.Shift(new DateOnly(2026, 12, 18), "A");

        Assert.Equal(Calendar.Shift(new DateOnly(2026, 12, 17), "C"), Calendar.Previous(a));
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("C", true)]
    [InlineData("a", false)]
    [InlineData("D", false)]
    [InlineData(null, false)]
    public void Only_A_B_and_C_are_shift_names(string? name, bool expected) =>
        Assert.Equal(expected, ShiftCalendar.IsShiftName(name));
}
