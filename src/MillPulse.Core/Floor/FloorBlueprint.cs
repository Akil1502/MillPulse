namespace MillPulse.Core.Floor;

public sealed record SectionBlueprint(string Code, string Name, MachineKind Kind, int MachineCount, int Columns);

public sealed record MachineBlueprint(string Code, string SectionCode, MachineKind Kind, int Position);

/// <summary>
/// The demo mill: about 200 machines laid out in process order, from opening the cotton bales to winding the
/// finished yarn onto cones. Used to seed an empty database.
/// </summary>
public static class FloorBlueprint
{
    public static IReadOnlyList<SectionBlueprint> Sections { get; } =
    [
        new("BR", "Blow Room", MachineKind.BlowRoom, 2, 2),
        new("CD", "Carding", MachineKind.Card, 20, 5),
        new("DF", "Drawing", MachineKind.DrawFrame, 12, 4),
        new("SF", "Speed Frames", MachineKind.SpeedFrame, 16, 4),
        new("RA", "Ring Spinning A", MachineKind.RingFrame, 60, 10),
        new("RB", "Ring Spinning B", MachineKind.RingFrame, 60, 10),
        new("AC", "Winding", MachineKind.Autoconer, 40, 8),
    ];

    /// <summary>
    /// The same mill with every section <paramref name="scale"/> times as long, for load testing: 10 gives 2,100
    /// machines. Scale 1 is the normal floor.
    /// </summary>
    public static IReadOnlyList<SectionBlueprint> Scaled(int scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        return scale == 1 ? Sections : Sections.Select(s => s with { MachineCount = s.MachineCount * scale }).ToList();
    }

    public static IEnumerable<MachineBlueprint> MachinesOf(SectionBlueprint section) =>
        Enumerable.Range(1, section.MachineCount)
            .Select(n => new MachineBlueprint(
                MachineCode(section.Code, n, section.MachineCount), section.Code, section.Kind, n));

    /// <summary>"RA-07"; three digits ("RA-007") in a section of 100 machines or more.</summary>
    public static string MachineCode(string sectionCode, int position, int machinesInSection = 99) =>
        machinesInSection >= 100 ? $"{sectionCode}-{position:000}" : $"{sectionCode}-{position:00}";
}
