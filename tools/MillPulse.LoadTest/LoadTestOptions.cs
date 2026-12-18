using System.Globalization;

namespace MillPulse.LoadTest;

public sealed record LoadTestOptions(
    IReadOnlyList<Uri> ApiBases,
    int Clients,
    TimeSpan Duration,
    int RampPerSecond,
    int SlowClients,
    string? ReportPath,
    string Title,
    string Role)
{
    public static LoadTestOptions Parse(string[] args)
    {
        string Get(string name, string fallback)
        {
            var i = Array.IndexOf(args, $"--{name}");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        int Int(string name, int fallback) => int.Parse(Get(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

        return new LoadTestOptions(
            Get("api", "http://localhost:5180").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(u => new Uri(u.TrimEnd('/') + "/")).ToList(),
            Int("clients", 100),
            TimeSpan.FromSeconds(Int("duration", 60)),
            Int("ramp", 50),
            Int("slow", 0),
            Get("report", "") is { Length: > 0 } report ? report : null,
            Get("title", "Load test"),
            Get("role", "manager"));
    }
}
