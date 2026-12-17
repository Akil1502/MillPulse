namespace MillPulse.Core.Floor;

/// <summary>The machine types of a ring-spun yarn mill, in process order.</summary>
public enum MachineKind
{
    BlowRoom = 1,
    Card = 2,
    DrawFrame = 3,
    SpeedFrame = 4,
    RingFrame = 5,
    Autoconer = 6,
}

/// <summary>What a machine is doing right now.</summary>
public enum MachineState
{
    /// <summary>No telemetry for longer than the stale timeout.</summary>
    Offline = 0,
    Running = 1,
    /// <summary>A planned stop, such as doffing or a count change. Not counted as a breakdown.</summary>
    Idle = 2,
    /// <summary>An unplanned stop: a fault, a power failure or no material.</summary>
    Stopped = 3,
}

/// <summary>The reason code a machine's controller reports when it stops.</summary>
public enum StopCode
{
    None = 0,
    Doffing = 1,
    CountChange = 2,
    Mechanical = 3,
    Electrical = 4,
    MaterialShortage = 5,
    QualityStop = 6,
    PowerFailure = 7,
}

public static class StopCodes
{
    /// <summary>Planned stops are part of normal production and do not count against availability as breakdowns.</summary>
    public static bool IsPlanned(StopCode code) => code is StopCode.Doffing or StopCode.CountChange;

    public static MachineState StateFor(StopCode code) => code switch
    {
        StopCode.None => MachineState.Running,
        _ when IsPlanned(code) => MachineState.Idle,
        _ => MachineState.Stopped,
    };
}
