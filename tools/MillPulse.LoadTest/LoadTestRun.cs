using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace MillPulse.LoadTest;

public sealed record Totals(DateTimeOffset At);

/// <summary>An update as the dashboards see it; the machines are only counted, not read, to keep the client cheap.</summary>
public sealed record Delta([property: JsonConverter(typeof(ArrayLengthConverter))] int Machines, Totals Totals);

public sealed class ArrayLengthConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var count = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            reader.Skip();
            count++;
        }

        return count;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

public sealed record BroadcastTotals(long Updates, long Machines, long Bytes);

public sealed record Diagnostics(
    string Instance, bool Leader, int Machines, int ConnectedClients, IngestionTotals Telemetry, BroadcastTotals Broadcast,
    long WorkingSetBytes, long ManagedHeapBytes, double ProcessorTimeMs);

public sealed record IngestionTotals(long Received, long Written, long Dropped, long NotStored, long Duplicates, int QueueDepth);

/// <summary>One run: connects the dashboards, measures for the duration, and writes a Markdown report.</summary>
public sealed class LoadTestRun(LoadTestOptions options)
{
    private static readonly CultureInfo Text = CultureInfo.InvariantCulture;
    private static readonly TimeSpan GapThreshold = TimeSpan.FromSeconds(2);

    private readonly Histogram _latency = new();
    private Histogram _window = new();
    private long _deltas;
    private long _machinesInDeltas;
    private long _gaps;
    private long _reconnects;
    private long _connectFailures;
    private readonly Histogram _reconnectTimes = new();
    private double _clientCores;
    private readonly List<DashboardClient> _clients = [];

    /// <summary>One sign-in, shared by every dashboard and every instance (a cookie is not tied to a port).</summary>
    private readonly CookieContainer _cookies = new();
    private readonly Dictionary<string, List<(DateTimeOffset At, Diagnostics Value)>> _instances = [];

    public async Task<string> RunAsync(CancellationToken cancellationToken)
    {
        using var http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies }) { Timeout = TimeSpan.FromSeconds(5) };
        var signIn = await http.PostAsJsonAsync(new Uri(options.ApiBases[0], "api/auth/demo"), new { role = options.Role }, Json, cancellationToken);
        if (!signIn.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Could not sign in as the demo {options.Role} ({(int)signIn.StatusCode}). Are demo accounts on (Auth:Demo)?");
        }

        var started = DateTimeOffset.UtcNow;
        var self = System.Diagnostics.Process.GetCurrentProcess();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var poller = PollDiagnosticsAsync(http, stop.Token);

        // Ramp up so connection storms do not dominate the numbers.
        for (var i = 0; i < options.Clients && !stop.IsCancellationRequested; i++)
        {
            var client = new DashboardClient(this, options.ApiBases, i, _cookies);
            _clients.Add(client);
            _ = client.StartAsync(stop.Token);
            if ((i + 1) % options.RampPerSecond == 0)
            {
                await Task.Delay(1000, stop.Token).ConfigureAwait(false);
            }
        }

        var slow = new List<ClientWebSocket>();
        for (var i = 0; i < options.SlowClients; i++)
        {
            slow.Add(await ConnectSlowClientAsync(options.ApiBases[i % options.ApiBases.Count], _cookies, stop.Token));
        }

        var measureFrom = DateTimeOffset.UtcNow;
        self.Refresh();
        var cpuFrom = self.TotalProcessorTime;
        var end = measureFrom + options.Duration;
        while (DateTimeOffset.UtcNow < end && !stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), stop.Token).ContinueWith(_ => { }, TaskScheduler.Default);
            PrintProgress(DateTimeOffset.UtcNow - measureFrom);
        }

        var measured = DateTimeOffset.UtcNow - measureFrom;
        self.Refresh();
        _clientCores = (self.TotalProcessorTime - cpuFrom).TotalSeconds / measured.TotalSeconds;
        await stop.CancelAsync();
        await poller.ContinueWith(_ => { }, TaskScheduler.Default);
        foreach (var socket in slow)
        {
            socket.Abort();
        }

        await Task.WhenAll(_clients.Select(c => c.DisposeAsync().AsTask()));
        return Report(measured, DateTimeOffset.UtcNow - started);
    }

    internal void OnDelta(Delta delta, DateTimeOffset received, DateTimeOffset? previous)
    {
        var latency = (received - delta.Totals.At).TotalMilliseconds;
        _latency.Record(latency);
        _window.Record(latency);
        Interlocked.Increment(ref _deltas);
        Interlocked.Add(ref _machinesInDeltas, delta.Machines);
        if (previous is { } last && received - last > GapThreshold)
        {
            Interlocked.Increment(ref _gaps);
        }
    }

    internal void OnReconnected(TimeSpan took)
    {
        Interlocked.Increment(ref _reconnects);
        _reconnectTimes.Record(took.TotalMilliseconds);
    }

    internal void OnConnectFailure() => Interlocked.Increment(ref _connectFailures);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task PollDiagnosticsAsync(HttpClient http, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var api in options.ApiBases)
            {
                try
                {
                    var value = await http.GetFromJsonAsync<Diagnostics>(new Uri(api, "api/diagnostics"), Json, cancellationToken);
                    if (value is not null)
                    {
                        lock (_instances)
                        {
                            if (!_instances.TryGetValue(value.Instance, out var samples))
                            {
                                _instances[value.Instance] = samples = [];
                            }

                            samples.Add((DateTimeOffset.UtcNow, value));
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
                {
                    // An instance that is down for a drill simply has no samples meanwhile.
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private static async Task<ClientWebSocket> ConnectSlowClientAsync(Uri api, CookieContainer cookies, CancellationToken cancellationToken)
    {
        // A dashboard that completes the SignalR handshake and then never reads, but keeps sending pings so the
        // server does not time it out: what a stuck tab or a client on a dead-slow link looks like to the server.
        var socket = new ClientWebSocket();
        socket.Options.Cookies = cookies;
        var ws = new UriBuilder(new Uri(api, "hubs/floor")) { Scheme = api.Scheme == "https" ? "wss" : "ws" }.Uri;
        await socket.ConnectAsync(ws, cancellationToken);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text, true, cancellationToken);
        _ = Task.Run(async () =>
        {
            var ping = Encoding.UTF8.GetBytes("{\"type\":6}\u001e");
            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                try
                {
                    await socket.SendAsync(ping, WebSocketMessageType.Text, true, cancellationToken);
                    await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested || socket.State != WebSocketState.Open)
                {
                    return;
                }
            }
        }, cancellationToken);
        return socket;
    }

    private void PrintProgress(TimeSpan elapsed)
    {
        var window = Interlocked.Exchange(ref _window, new Histogram());
        var connected = _clients.Count(c => c.Connected);
        var line = new StringBuilder(FormattableString.Invariant(
            $"{elapsed.TotalSeconds,4:0} s  {connected}/{_clients.Count} connected  {window.Count / 10.0,7:0} deltas/s  latency p50 {window.Percentile(50),5:0.0} p95 {window.Percentile(95),6:0.0} p99 {window.Percentile(99),6:0.0} ms"));
        lock (_instances)
        {
            foreach (var (name, samples) in _instances)
            {
                var last = samples[^1].Value;
                line.Append(string.Create(Text,
                    $"  | {name}{(last.Leader ? " (leader)" : "")}: {last.ConnectedClients} clients, {last.WorkingSetBytes / 1_048_576} MB"));
            }
        }

        Console.WriteLine(line);
    }

    private string Report(TimeSpan measured, TimeSpan total)
    {
        var expected = _clients.Sum(c => c.ConnectedSeconds) * 2;
        var avgMachines = _deltas > 0 ? (double)_machinesInDeltas / _deltas : 0;
        double avgBytes;
        lock (_instances)
        {
            var sent = _instances.Values.Where(s => s.Count > 1).Select(s => (Updates: s[^1].Value.Broadcast.Updates - s[0].Value.Broadcast.Updates, Bytes: s[^1].Value.Broadcast.Bytes - s[0].Value.Broadcast.Bytes)).ToList();
            avgBytes = sent.Sum(s => s.Updates) > 0 ? (double)sent.Sum(s => s.Bytes) / sent.Sum(s => s.Updates) : 0;
        }
        var sb = new StringBuilder();
        sb.AppendLine(Text, $"### {options.Title}");
        sb.AppendLine();
        var slowNote = options.SlowClients > 0 ? $", with {options.SlowClients} dashboard(s) that never read." : ".";
        sb.AppendLine(Text, $"{options.Clients} dashboards across {options.ApiBases.Count} API instance(s), measured for {measured.TotalSeconds:0} s{slowNote} The load tool itself used {_clientCores:0.00} cores.");
        sb.AppendLine();
        sb.AppendLine("| Updates received | Of expected | Push to dashboard p50 | p95 | p99 | Max | Gaps over 2 s | Reconnects | Machines per update | Update size |");
        sb.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        sb.AppendLine(Text, $"| {_deltas:N0} | {(expected > 0 ? _deltas / expected : 0):P1} | {_latency.Percentile(50):0.0} ms | {_latency.Percentile(95):0.0} ms | {_latency.Percentile(99):0.0} ms | {_latency.Max:0} ms | {_gaps:N0} | {_reconnects:N0} | {avgMachines:0} | {avgBytes / 1024:0.0} KB |");
        if (_reconnects > 0)
        {
            sb.AppendLine();
            sb.AppendLine(Text, $"Reconnecting took {_reconnectTimes.Percentile(50) / 1000:0.0} s at the median and {_reconnectTimes.Max / 1000:0.0} s at worst; {_connectFailures:N0} connection attempts failed on the way.");
        }

        sb.AppendLine();
        sb.AppendLine("| Instance | Leader | Dashboards | CPU (cores) | Memory | Readings received | Stored | Dropped |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|");
        lock (_instances)
        {
            foreach (var (name, samples) in _instances.OrderBy(i => i.Key, StringComparer.Ordinal))
            {
                var (firstAt, first) = samples[0];
                var (lastAt, last) = samples[^1];
                var seconds = Math.Max(1, (lastAt - firstAt).TotalSeconds);
                var cores = (last.ProcessorTimeMs - first.ProcessorTimeMs) / 1000 / seconds;
                sb.AppendLine(Text,
                    $"| {name} | {(samples.Any(s => s.Value.Leader) ? (samples.All(s => s.Value.Leader) ? "yes" : "part of the time") : "no")} | {samples.Max(s => s.Value.ConnectedClients)} | {cores:0.00} | {samples.Max(s => s.Value.WorkingSetBytes) / 1_048_576} MB | " +
                    $"{(last.Telemetry.Received - first.Telemetry.Received) / seconds:N0}/s | {(last.Telemetry.Written - first.Telemetry.Written) / seconds:N0}/s | {last.Telemetry.Dropped - first.Telemetry.Dropped:N0} |");
            }
        }

        return sb.ToString();
    }

    /// <summary>One dashboard: connects like the browser does, and moves to another instance if its own goes away.</summary>
    private sealed class DashboardClient(LoadTestRun run, IReadOnlyList<Uri> apis, int index, CookieContainer cookies) : IAsyncDisposable
    {
        private HubConnection? _connection;
        private DateTimeOffset? _lastDelta;
        private DateTimeOffset? _connectedAt;
        private double _connectedSeconds;
        private int _api = index % apis.Count;
        private CancellationToken _stopping;

        public bool Connected => _connection?.State == HubConnectionState.Connected;

        public double ConnectedSeconds => _connectedSeconds + (_connectedAt is { } at ? (DateTimeOffset.UtcNow - at).TotalSeconds : 0);

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _stopping = cancellationToken;
            await ConnectAsync(firstTime: true);
        }

        private async Task ConnectAsync(bool firstTime)
        {
            var lost = DateTimeOffset.UtcNow;
            for (var attempt = 0; !_stopping.IsCancellationRequested; attempt++)
            {
                var connection = new HubConnectionBuilder()
                    .WithUrl(new Uri(apis[_api], "hubs/floor"), o =>
                    {
                        o.SkipNegotiation = true;
                        o.Transports = HttpTransportType.WebSockets;
                        o.Cookies = cookies;
                    })
                    .Build();
                connection.On<Delta>("FloorDelta", delta =>
                {
                    var now = DateTimeOffset.UtcNow;
                    run.OnDelta(delta, now, _lastDelta);
                    _lastDelta = now;
                });
                connection.Closed += _ => OnClosedAsync();
                try
                {
                    await connection.StartAsync(_stopping);
                    await connection.InvokeAsync<JsonElement>("GetSnapshot", _stopping);
                    _connection = connection;
                    _connectedAt = DateTimeOffset.UtcNow;
                    _lastDelta = null;
                    if (!firstTime)
                    {
                        run.OnReconnected(DateTimeOffset.UtcNow - lost);
                    }

                    return;
                }
                catch (Exception) when (!_stopping.IsCancellationRequested)
                {
                    run.OnConnectFailure();
                    await connection.DisposeAsync();
                    _api = (_api + 1) % apis.Count;
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(2000, 250 * (attempt + 1))), _stopping)
                        .ContinueWith(_ => { }, TaskScheduler.Default);
                }
            }
        }

        private async Task OnClosedAsync()
        {
            if (_connectedAt is { } at)
            {
                _connectedSeconds += (DateTimeOffset.UtcNow - at).TotalSeconds;
                _connectedAt = null;
            }

            if (!_stopping.IsCancellationRequested)
            {
                _api = (_api + 1) % apis.Count;
                await ConnectAsync(firstTime: false);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_connectedAt is { } at)
            {
                _connectedSeconds += (DateTimeOffset.UtcNow - at).TotalSeconds;
                _connectedAt = null;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }
        }
    }
}
