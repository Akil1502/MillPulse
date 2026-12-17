using MillPulse.Core.Floor;

namespace MillPulse.Api.Data;

/// <summary>A department of the mill, such as Carding or Ring Spinning A. All its machines are the same kind.</summary>
public sealed class Section
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public MachineKind Kind { get; set; }
    public int DisplayOrder { get; set; }

    /// <summary>How many machines wide the section is drawn on the floor map.</summary>
    public int Columns { get; set; }

    public List<Machine> Machines { get; } = [];
}
