namespace MillPulse.Api.Plant;

public sealed class PlantOptions
{
    public const string Section = "Plant";

    public string Name { get; set; } = "Demo Spinning Mill";

    /// <summary>IANA time zone the shifts are defined in.</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";
}
