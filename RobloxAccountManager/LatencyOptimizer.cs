// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>v2.0: one live ping reading for the game server.</summary>
public sealed record PingReading(string Ip, int Port, int? Milliseconds, string Method, DateTime AtUtc)
{
    public bool Measured => Milliseconds.HasValue;
}

/// <summary>
/// v2.0: Live Client-to-Server RTT. While a session is known (ServerTracker reads the UDMUX
/// address and port from Roblox's own log), a TCP handshake to that address is timed every 5 s on
/// a worker thread (TcpClient.ConnectAsync, 1500 ms timeout). An accepted connection or an
/// immediate refusal both took one round trip, so either counts. When the server filters TCP the
/// ICMP echo is tried once per pass; when that is filtered too, Form1 shows Roblox's server-list
/// average instead. Nothing is sent to the Roblox process and no game traffic is touched.
/// </summary>
public sealed class LivePingMonitor : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    public const int TimeoutMs = 1500;

    private readonly System.Threading.Timer _timer;
    private readonly object _lock = new();
    private (string Ip, int Port)? _target;
    private PingReading? _latest;
    private int _running;
    private bool _disposed;

    /// <summary>v2.7: readings kept for Latency Analysis (the last 5 minutes at one per 5 s).</summary>
    public const int RecentCapacity = 60;

    private readonly Queue<PingReading> _recent = new();

    public LivePingMonitor()
    {
        _timer = new System.Threading.Timer(_ => _ = MeasureAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The server to measure (null stops). A new server measures at once.</summary>
    public void SetTarget(string? ip, int port)
    {
        if (_disposed) return;
        (string, int)? next = string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip, out _) ? null : (ip!, port);

        lock (_lock)
        {
            if (Nullable.Equals(next, _target)) return;
            _target = next;
            _latest = null;
            _recent.Clear(); // v2.7: a new server starts a new series.
        }

        _timer.Change(next == null ? Timeout.Infinite : 0, next == null ? Timeout.Infinite : (int)Interval.TotalMilliseconds);
    }

    /// <summary>The latest reading for the current target, or null.</summary>
    public PingReading? Latest
    {
        get { lock (_lock) return _latest; }
    }

    /// <summary>v2.7: the recent readings for the current server, oldest first (filtered ones included, as losses).</summary>
    public IReadOnlyList<PingReading> Recent
    {
        get { lock (_lock) return _recent.ToList(); }
    }

    private async Task MeasureAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            (string Ip, int Port)? target;
            lock (_lock) target = _target;
            if (target == null) return;

            PingReading reading = await MeasureOnceAsync(target.Value.Ip, target.Value.Port).ConfigureAwait(false);
            lock (_lock)
            {
                if (Nullable.Equals(_target, target))
                {
                    _latest = reading;
                    _recent.Enqueue(reading);
                    while (_recent.Count > RecentCapacity) _recent.Dequeue();
                }
            }
        }
        catch
        {
            // Next pass.
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    /// <summary>TCP handshake RTT (the UDMUX port, then 443), then one ICMP echo.</summary>
    public static async Task<PingReading> MeasureOnceAsync(string ip, int port)
    {
        DataAccessLog.Note("ping"); // v3.0 Data Access Viewer
        foreach (int p in new[] { port, 443 }.Where(p => p > 0 && p < 65536).Distinct())
        {
            int? ms = await TcpHandshakeAsync(ip, p).ConfigureAwait(false);
            if (ms.HasValue) return new PingReading(ip, p, ms, "TCP", DateTime.UtcNow);
        }

        try
        {
            using var ping = new Ping();
            PingReply reply = await ping.SendPingAsync(IPAddress.Parse(ip), TimeoutMs).ConfigureAwait(false);
            if (reply.Status == IPStatus.Success) return new PingReading(ip, port, (int)Math.Max(1, reply.RoundtripTime), "ICMP", DateTime.UtcNow);
        }
        catch
        {
            // Filtered.
        }

        return new PingReading(ip, port, null, "filtered", DateTime.UtcNow);
    }

    private static async Task<int?> TcpHandshakeAsync(string ip, int port)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        using var cts = new CancellationTokenSource(TimeoutMs);
        var watch = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(IPAddress.Parse(ip), port, cts.Token).ConfigureAwait(false);
            return (int)Math.Max(1, watch.ElapsedMilliseconds);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused && watch.ElapsedMilliseconds < TimeoutMs)
        {
            // A RST is one round trip as well. Windows retries a refused SYN a few times before it
            // reports it, so only a quick refusal is a clean measurement.
            return watch.ElapsedMilliseconds <= 400 ? (int)Math.Max(1, watch.ElapsedMilliseconds) : null;
        }
        catch
        {
            return null; // timeout or filtered
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }
}

/// <summary>v2.0: one DNS server's benchmark result.</summary>
public sealed record DnsBenchmarkResult(string Name, string Address, int? MedianMs, int Answered, int Sent)
{
    public string Describe() => MedianMs.HasValue
        ? Name + " (" + Address + "): " + MedianMs + " ms" + (Answered < Sent ? "  (" + (Sent - Answered) + " lost)" : string.Empty)
        : Name + " (" + Address + "): no answer";
}

/// <summary>
/// v2.0: 1-Click DNS Latency Benchmark and a read-only Windows network check.
/// The benchmark sends standard DNS queries (A records for Roblox's own host names) over UDP 53
/// straight to each resolver and times the answers; nothing on the PC is changed. Which resolver
/// Windows uses stays the user's choice (instructions are shown).
/// </summary>
public static class LatencyOptimizer
{
    public static readonly IReadOnlyList<(string Name, string Address)> PublicResolvers = new[]
    {
        ("Cloudflare", "1.1.1.1"),
        ("Google", "8.8.8.8"),
        ("Quad9", "9.9.9.9")
    };

    private static readonly string[] QueryNames = { "www.roblox.com", "apis.roblox.com", "gamejoin.roblox.com" };

    /// <summary>The current Windows resolver(s) first ("Your current DNS"), then the public ones.</summary>
    public static async Task<List<DnsBenchmarkResult>> BenchmarkDnsAsync(CancellationToken ct = default)
    {
        var targets = new List<(string Name, string Address)>();
        string? current = CurrentDnsServer();
        if (current != null && PublicResolvers.All(r => r.Address != current)) targets.Add(("Your current DNS", current));
        // v3.0 Privacy Mode: only the resolver Windows already uses is asked (no public resolver is contacted).
        if (!PrivacyMode.Active) targets.AddRange(PublicResolvers);

        var results = new List<DnsBenchmarkResult>();
        foreach ((string name, string address) in targets)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await BenchmarkOneAsync(name, address, ct).ConfigureAwait(false));
        }

        return results;
    }

    private static async Task<DnsBenchmarkResult> BenchmarkOneAsync(string name, string address, CancellationToken ct)
    {
        var times = new List<int>();
        int sent = 0;
        foreach (string host in QueryNames)
        {
            for (int round = 0; round < 2; round++) // the 2nd round is the resolver's cached speed
            {
                sent++;
                var started = DateTime.UtcNow;
                int? ms = await QueryAsync(address, host, ct).ConfigureAwait(false);
                NetworkActivityLog.Add(new NetworkActivityRecord // v3.0 Network Activity (a standard DNS query; no data of yours)
                {
                    TimeUtc = started, Host = name.EndsWith("DNS", StringComparison.Ordinal) ? name : name + " DNS", Feature = TrustCatalog.FeatureDns, Method = "DNS",
                    Outcome = ms.HasValue ? NetworkActivityLog.OutcomeOk : NetworkActivityLog.OutcomeFailed, DurationMs = ms ?? 1500, Bytes = -1
                });
                if (ms.HasValue) times.Add(ms.Value);
            }
        }

        times.Sort();
        int? median = times.Count == 0 ? null : times[times.Count / 2];
        return new DnsBenchmarkResult(name, address, median, times.Count, sent);
    }

    /// <summary>One A query over UDP 53; the round trip in ms, or null (timeout / bad answer).</summary>
    private static async Task<int?> QueryAsync(string server, string host, CancellationToken ct)
    {
        byte[] query = BuildQuery(host, out ushort id);
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(1500);

        var watch = Stopwatch.StartNew();
        try
        {
            await udp.SendAsync(query, new IPEndPoint(IPAddress.Parse(server), 53), cts.Token).ConfigureAwait(false);
            while (true)
            {
                UdpReceiveResult answer = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                byte[] b = answer.Buffer;
                if (b.Length >= 12 && b[0] == (byte)(id >> 8) && b[1] == (byte)id && (b[2] & 0x80) != 0)
                {
                    return (int)Math.Max(1, watch.ElapsedMilliseconds);
                }
            }
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildQuery(string host, out ushort id)
    {
        id = (ushort)Random.Shared.Next(1, 0xFFFF);
        var bytes = new List<byte>
        {
            (byte)(id >> 8), (byte)id,
            0x01, 0x00, // standard query, recursion desired
            0x00, 0x01, // 1 question
            0, 0, 0, 0, 0, 0
        };

        foreach (string label in host.Split('.'))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(label));
        }

        bytes.AddRange(new byte[] { 0, 0x00, 0x01, 0x00, 0x01 }); // root, type A, class IN
        return bytes.ToArray();
    }

    /// <summary>The active adapter (default route, up, not loopback / tunnel), or null.</summary>
    public static NetworkInterface? ActiveAdapter()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                            n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .OrderByDescending(n => n.Speed)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static string? CurrentDnsServer()
    {
        try
        {
            return ActiveAdapter()?.GetIPProperties().DnsAddresses
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))?.ToString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.0: read-only Windows network check (nothing is written): the connection type and link
    /// speed, the Multimedia Class Scheduler's NetworkThrottlingIndex and SystemResponsiveness, and
    /// Nagle (TcpAckFrequency / TCPNoDelay) on the active adapter. Returns (line, ok) pairs.
    /// </summary>
    public static List<(string Text, bool Ok)> CheckNetwork()
    {
        var lines = new List<(string, bool)>();

        NetworkInterface? adapter = ActiveAdapter();
        if (adapter == null)
        {
            lines.Add(("No active network connection found.", false));
            return lines;
        }

        bool wifi = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        string speed = adapter.Speed > 0 ? (adapter.Speed >= 1_000_000_000 ? (adapter.Speed / 1_000_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps" : adapter.Speed / 1_000_000 + " Mbps") : "unknown speed";
        lines.Add(((wifi ? "Wi-Fi" : "Wired") + " connection, " + speed +
                   (wifi ? ". Wi-Fi adds jitter: a cable gives the steadiest ping." : "."), !wifi));

        try
        {
            using RegistryKey? mm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile");
            object? throttle = mm?.GetValue("NetworkThrottlingIndex");
            uint index = throttle is int i ? unchecked((uint)i) : 10;
            bool throttled = index != 0xFFFFFFFF;
            lines.Add((throttled
                ? "NetworkThrottlingIndex = " + (throttle == null ? "10 (Windows default)" : index.ToString(CultureInfo.InvariantCulture)) +
                  ": Windows limits non-multimedia network packets while media plays. To turn it off (admin): regedit > HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile > NetworkThrottlingIndex = ffffffff (hex), then restart."
                : "NetworkThrottlingIndex = off (ffffffff): no network throttling.", !throttled));

            object? resp = mm?.GetValue("SystemResponsiveness");
            int responsiveness = resp is int r ? r : 20;
            lines.Add(("SystemResponsiveness = " + responsiveness + "% reserved for background tasks" +
                       (responsiveness > 10 ? " (Windows default 20; games may use the rest)." : "."), true));
        }
        catch
        {
            lines.Add(("Multimedia scheduler settings could not be read.", true));
        }

        try
        {
            using RegistryKey? nic = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + adapter.Id);
            bool ackOff = nic?.GetValue("TcpAckFrequency") is int ack && ack == 1;
            bool noDelay = nic?.GetValue("TCPNoDelay") is int nd && nd == 1;
            lines.Add((ackOff && noDelay
                ? "Nagle off on this adapter (TcpAckFrequency = 1, TCPNoDelay = 1)."
                : "Nagle is on (Windows default). Roblox gameplay uses UDP, so this does not change in-game ping; it only affects TCP (web, asset downloads).", true));
        }
        catch
        {
            lines.Add(("Adapter TCP settings could not be read.", true));
        }

        return lines;
    }
}
