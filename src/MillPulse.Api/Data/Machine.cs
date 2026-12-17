using MillPulse.Core.Floor;

namespace MillPulse.Api.Data;

public sealed class Machine
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public int SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public MachineKind Kind { get; set; }

    /// <summary>1-based place in the section, left to right then top to bottom.</summary>
    public int Position { get; set; }

    public double RatedSpeed { get; set; }
    public double RatedOutputKgPerHour { get; set; }
}
