using Garnet;

namespace MillPulse.Cache;

public sealed class CacheOptions
{
    public const string Section = "Cache";

    /// <summary>Redis protocol port. 6380 rather than 6379, so it does not clash with a Redis already installed.</summary>
    public int Port { get; set; } = 6380;

    /// <summary>Memory for keys and values. The API only uses publish/subscribe, so this stays small.</summary>
    public string Memory { get; set; } = "64m";
}

/// <summary>
/// Runs Garnet, a Redis-compatible server, on localhost. Nothing is written to disk: the API instances use it only
/// to tell each other about changes, so there is nothing to keep across a restart.
/// </summary>
public sealed partial class CacheServerService(
    IConfiguration configuration, ILoggerFactory loggerFactory, ILogger<CacheServerService> logger) : IHostedService, IDisposable
{
    private GarnetServer? _server;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var options = configuration.GetSection(CacheOptions.Section).Get<CacheOptions>() ?? new CacheOptions();
        _server = new GarnetServer(
            ["--bind", "127.0.0.1", "--port", options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
             "--memory", options.Memory, "--page", "1m", "--index", "1m"],
            loggerFactory);
        _server.Start();
        LogStarted(logger, options.Port);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _server?.Dispose();
        _server = null;
        return Task.CompletedTask;
    }

    public void Dispose() => _server?.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Redis-compatible cache (Garnet) listening on 127.0.0.1:{Port}")]
    private static partial void LogStarted(ILogger logger, int port);
}
