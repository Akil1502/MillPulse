using MillPulse.LoadTest;

// dotnet run --project tools/MillPulse.LoadTest -- --api http://localhost:5180,http://localhost:5181 --clients 500 --duration 120
var options = LoadTestOptions.Parse(args);
Console.WriteLine(
    FormattableString.Invariant($"{options.Clients} dashboards across {options.ApiBases.Count} API instance(s) for {options.Duration.TotalSeconds:0} s") +
    (options.SlowClients > 0 ? FormattableString.Invariant($", plus {options.SlowClients} that never read") : ""));

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

var run = new LoadTestRun(options);
var report = await run.RunAsync(cancel.Token);
Console.WriteLine();
Console.WriteLine(report);
if (options.ReportPath is { } path)
{
    await File.WriteAllTextAsync(path, report, cancel.Token);
    Console.WriteLine($"Report written to {path}");
}
