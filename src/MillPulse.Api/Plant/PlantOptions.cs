namespace MillPulse.Api.Plant;

public sealed class PlantOptions
{
    public const string Section = "Plant";

    public string Name { get; set; } = "Demo Spinning Mill";

    /// <summary>IANA time zone the shifts are defined in.</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";

    /// <summary>
    /// For load testing: every section this many times as long when an empty database is seeded (10 gives 2,100
    /// machines). It has no effect on a database that already has a floor.
    /// </summary>
    public int Scale { get; set; } = 1;
}
