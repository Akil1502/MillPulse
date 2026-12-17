namespace MillPulse.Core.Floor;

/// <summary>How often a machine stops for one reason, and for how long on average.</summary>
public sealed record StopProfile(StopCode Code, double Weight, double MeanMinutes);

/// <summary>
/// Material a machine turns into waste instead of good output: a steady share of what it produces, plus some for
/// every break (for example the fibre a ring frame's suction collects while an end is down). Waste is what the
/// quality factor of OEE measures.
/// </summary>
public sealed record WasteProfile(double Fraction, double KgPerBreak);

/// <summary>
/// Rated figures and typical behaviour for one kind of machine. The ratings are plausible for a mill spinning
/// 40s Ne cotton yarn; the stop rates are compressed so that a demo floor visibly changes every few seconds.
/// </summary>
public sealed record MachineProfile(
    MachineKind Kind,
    string Label,
    string SpeedLabel,
    string SpeedUnit,
    double RatedSpeed,
    double RatedOutputKgPerHour,
    string BreaksLabel,
    double BreaksPerHour,
    double MeanMinutesBetweenStops,
    IReadOnlyList<StopProfile> Stops,
    double TargetHumidityPct,
    double RunningTemperatureC)
{
    public WasteProfile Waste { get; init; } = new(0, 0);

    public static MachineProfile For(MachineKind kind) => kind switch
    {
        MachineKind.BlowRoom => BlowRoom,
        MachineKind.Card => Card,
        MachineKind.DrawFrame => DrawFrame,
        MachineKind.SpeedFrame => SpeedFrame,
        MachineKind.RingFrame => RingFrame,
        MachineKind.Autoconer => Autoconer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown machine kind."),
    };

    private static readonly MachineProfile BlowRoom = new(
        MachineKind.BlowRoom, "Blow room line", "Beater speed", "rpm", 850, 1_700,
        "Chokes", 0.2, 90,
        [new(StopCode.MaterialShortage, 0.4, 4), new(StopCode.Mechanical, 0.4, 6), new(StopCode.Electrical, 0.2, 5)],
        55, 40)
    {
        Waste = new(0.012, 0.5),
    };

    private static readonly MachineProfile Card = new(
        MachineKind.Card, "Card", "Delivery speed", "m/min", 220, 165,
        "Sliver breaks", 0.5, 60,
        [new(StopCode.MaterialShortage, 0.3, 2), new(StopCode.Mechanical, 0.4, 7), new(StopCode.Electrical, 0.15, 5), new(StopCode.QualityStop, 0.15, 3)],
        55, 42)
    {
        Waste = new(0.02, 0.3),
    };

    private static readonly MachineProfile DrawFrame = new(
        MachineKind.DrawFrame, "Draw frame", "Delivery speed", "m/min", 800, 280,
        "Sliver breaks", 2, 35,
        [new(StopCode.MaterialShortage, 0.45, 1.5), new(StopCode.Mechanical, 0.3, 6), new(StopCode.QualityStop, 0.25, 2)],
        55, 40)
    {
        Waste = new(0.004, 0.05),
    };

    private static readonly MachineProfile SpeedFrame = new(
        MachineKind.SpeedFrame, "Speed frame", "Flyer speed", "rpm", 1_300, 200,
        "Roving breaks", 6, 50,
        [new(StopCode.Doffing, 0.55, 4), new(StopCode.Mechanical, 0.25, 7), new(StopCode.Electrical, 0.1, 5), new(StopCode.MaterialShortage, 0.1, 3)],
        56, 38)
    {
        Waste = new(0.004, 0.02),
    };

    private static readonly MachineProfile RingFrame = new(
        MachineKind.RingFrame, "Ring frame", "Spindle speed", "rpm", 19_000, 26,
        "End breaks", 45, 35,
        [new(StopCode.Doffing, 0.55, 3.5), new(StopCode.Mechanical, 0.2, 8), new(StopCode.Electrical, 0.1, 5), new(StopCode.MaterialShortage, 0.15, 2.5)],
        55, 45)
    {
        Waste = new(0.006, 0.006),
    };

    private static readonly MachineProfile Autoconer = new(
        MachineKind.Autoconer, "Autoconer", "Winding speed", "m/min", 1_500, 78,
        "Clearer cuts", 90, 45,
        [new(StopCode.MaterialShortage, 0.45, 2), new(StopCode.QualityStop, 0.3, 2.5), new(StopCode.Mechanical, 0.25, 6)],
        65, 36)
    {
        Waste = new(0.003, 0.0015),
    };

    // Declared after the profiles: static fields initialize in textual order, so earlier it would see nulls.
    public static IReadOnlyList<MachineProfile> All { get; } =
        Enum.GetValues<MachineKind>().Select(For).ToArray();
}
