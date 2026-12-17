using MillPulse.Core.Floor;

namespace MillPulse.Core.Downtime;

/// <summary>
/// Which stops an operator is asked to explain. Planned stops (doffing, count change) are detected reliably by the
/// machine, and a power failure is known from the supply, so neither needs confirming. A breakdown's reason from the
/// controller is only a suggestion ("motor fault" may really be a broken belt), so an operator confirms it, unless
/// the stop was too short to be worth asking about.
/// </summary>
public static class ReasonPolicy
{
    public static bool RequiresReason(MachineState state, StopCode reported, TimeSpan duration, TimeSpan threshold) =>
        state == MachineState.Stopped && reported != StopCode.PowerFailure && duration >= threshold;

    public static bool NeedsReason(
        MachineState state, StopCode reported, StopCode? confirmed, TimeSpan duration, TimeSpan threshold) =>
        confirmed is null && RequiresReason(state, reported, duration, threshold);

    /// <summary>Reasons an operator can pick.</summary>
    public static bool IsSelectable(StopCode code) => code != StopCode.None && Enum.IsDefined(code);
}
