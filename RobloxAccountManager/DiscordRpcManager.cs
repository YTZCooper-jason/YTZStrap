// === PART 1 OF 1: START ===
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>
/// Phase 3: what Discord shows. Sent exactly as given. Privacy rule: callers put no city,
/// country or server region in it unless the user turned on "Show server region in Discord
/// status" (StrapSettings.DiscordShowRegion, off by default); Form1.Sessions.cs builds it.
/// </summary>
public sealed record DiscordActivity(
    string Details,
    string State,
    DateTime? StartUtc,
    string? LargeImage,
    string? LargeText,
    string? ButtonLabel,
    string? ButtonUrl)
{
    public string Signature => string.Join("|", Details, State, StartUtc?.Ticks, LargeImage, LargeText, ButtonLabel, ButtonUrl);
}

/// <summary>
/// Phase 3 (Strap Launcher): Discord Rich Presence over Discord's local IPC, in pure C# (no
/// native DLL). Connects to the first of \\.\pipe\discord-ipc-0 … discord-ipc-9 that answers,
/// performs the handshake with the Discord Application (client) ID, and sends SET_ACTIVITY.
///
/// Frames are [opcode int32 LE][length int32 LE][UTF-8 JSON]: 0 handshake, 1 frame, 2 close,
/// 3 ping, 4 pong. One background loop owns the pipe: it reconnects every 15 seconds while
/// Discord is not running (silently), backs off a minute after Discord rejects the client ID,
/// sends an activity only when it changed and at most every 5 seconds (Discord allows 5 updates
/// per 20 seconds), and answers pings. Nothing here throws to the caller.
/// </summary>
public sealed class DiscordRpcManager : IDisposable
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;
    private const int OpPing = 3;
    private const int OpPong = 4;

    private const int MaxFrameBytes = 64 * 1024;
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RejectedDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MinUpdateGap = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly Task _loop;

    private bool _enabled;
    private string _clientId = string.Empty;
    private DiscordActivity? _wanted;
    private string? _sentSignature;
    private bool _connectionDirty;

    public DiscordRpcManager()
    {
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    // ---------- Status (for the UI) ----------

    public bool IsConnected { get; private set; }
    public string StatusText { get; private set; } = "Off";
    public string? DiscordUser { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>A Discord application ID is a 17 to 20 digit snowflake.</summary>
    public static bool IsValidClientId(string? id)
    {
        return id != null && id.Length is >= 17 and <= 20 && id.All(char.IsAsciiDigit);
    }

    /// <summary>Turns presence on or off and sets the application ID (a change reconnects).</summary>
    public void Configure(bool enabled, string? clientId)
    {
        string id = (clientId ?? string.Empty).Trim();

        lock (_lock)
        {
            if (_enabled == enabled && _clientId == id) return;

            _connectionDirty |= _clientId != id || !enabled;
            _enabled = enabled;
            _clientId = id;
            _sentSignature = null;
        }

        Wake();
    }

    /// <summary>The activity to show, or null to clear it.</summary>
    public void SetActivity(DiscordActivity? activity)
    {
        lock (_lock)
        {
            if (_wanted?.Signature == activity?.Signature) return;
            _wanted = activity;
        }

        Wake();
    }

    /// <summary>Drops the connection and tries again now.</summary>
    public void Reconnect()
    {
        lock (_lock)
        {
            _connectionDirty = true;
            _sentSignature = null;
        }

        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (ObjectDisposedException)
        {
            // Disposed.
        }
    }

    // ---------- Loop ----------

    private async Task RunAsync(CancellationToken ct)
    {
        NamedPipeClientStream? pipe = null;
        Task<(int Op, JsonNode? Body)>? pendingRead = null;
        DateTime lastSendUtc = DateTime.MinValue;
        DateTime nextConnectUtc = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            bool enabled;
            string clientId;
            DiscordActivity? wanted;
            string? sent;
            bool dirty;

            lock (_lock)
            {
                enabled = _enabled;
                clientId = _clientId;
                wanted = _wanted;
                sent = _sentSignature;
                dirty = _connectionDirty;
                _connectionDirty = false;
            }

            try
            {
                if (dirty && pipe != null)
                {
                    await TryClearAndCloseAsync(pipe).ConfigureAwait(false);
                    pipe = null;
                    pendingRead = null;
                    nextConnectUtc = DateTime.MinValue;
                }

                if (!enabled)
                {
                    SetStatus(false, "Off", null);
                    await WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                    continue;
                }

                if (!IsValidClientId(clientId))
                {
                    SetStatus(false, "Enter your Discord Application (client) ID", null);
                    await WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                    continue;
                }

                if (pipe == null)
                {
                    if (DateTime.UtcNow < nextConnectUtc)
                    {
                        await WaitAsync(nextConnectUtc - DateTime.UtcNow, ct).ConfigureAwait(false);
                        continue;
                    }

                    (pipe, string? error, bool rejected) = await ConnectAsync(clientId, ct).ConfigureAwait(false);

                    if (pipe == null)
                    {
                        nextConnectUtc = DateTime.UtcNow + (rejected ? RejectedDelay : ReconnectDelay);
                        SetStatus(false, rejected ? "Discord rejected the Application ID" : "Waiting for Discord…", error);
                        continue;
                    }

                    lock (_lock) _sentSignature = null;
                    sent = null;
                    SetStatus(true, "Connected" + (DiscordUser != null ? " as " + DiscordUser : string.Empty), null);
                }

                // Send the activity when it changed (rate limited).
                if (wanted?.Signature != sent)
                {
                    TimeSpan gap = DateTime.UtcNow - lastSendUtc;
                    if (gap < MinUpdateGap)
                    {
                        await WaitAsync(MinUpdateGap - gap, ct).ConfigureAwait(false);
                        continue;
                    }

                    await WriteFrameAsync(pipe, OpFrame, BuildSetActivity(wanted), ct).ConfigureAwait(false);
                    lastSendUtc = DateTime.UtcNow;
                    lock (_lock) _sentSignature = wanted?.Signature;
                    SetStatus(true, wanted == null
                        ? "Connected (no session to show)"
                        : "Showing: " + wanted.Details, null);
                }

                // Pump incoming frames (pings, close) until woken or 15 s pass.
                pendingRead ??= ReadFrameAsync(pipe, ct);
                Task wake = _wake.WaitAsync(TimeSpan.FromSeconds(15), ct);
                Task done = await Task.WhenAny(pendingRead, wake).ConfigureAwait(false);

                if (done == pendingRead)
                {
                    (int op, JsonNode? body) = await pendingRead.ConfigureAwait(false);
                    pendingRead = null;

                    if (op == OpPing)
                    {
                        await WriteFrameAsync(pipe, OpPong, body?.ToJsonString() ?? "{}", ct).ConfigureAwait(false);
                    }
                    else if (op == OpClose)
                    {
                        throw new IOException("Discord closed the connection: " + (body?["message"]?.ToString() ?? "closed"));
                    }
                    else if (body?["evt"]?.ToString() == "ERROR")
                    {
                        LastError = body["data"]?["message"]?.ToString();
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Discord quit or the pipe broke: reconnect quietly later.
                try { pipe?.Dispose(); } catch { /* ignore */ }
                pipe = null;
                pendingRead = null;
                nextConnectUtc = DateTime.UtcNow + ReconnectDelay;
                SetStatus(false, "Waiting for Discord…", ex.Message);
            }
        }

        if (pipe != null)
        {
            await TryClearAndCloseAsync(pipe).ConfigureAwait(false);
        }
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken ct)
    {
        if (delay < TimeSpan.FromMilliseconds(50)) delay = TimeSpan.FromMilliseconds(50);
        await _wake.WaitAsync(delay, ct).ConfigureAwait(false);
    }

    private void SetStatus(bool connected, string text, string? error)
    {
        IsConnected = connected;
        StatusText = text;
        if (error != null || connected) LastError = error;
        if (!connected) DiscordUser = null;
    }

    /// <summary>Tries discord-ipc-0..9; returns the open pipe after a READY dispatch.</summary>
    private async Task<(NamedPipeClientStream? Pipe, string? Error, bool Rejected)> ConnectAsync(string clientId, CancellationToken ct)
    {
        string? lastError = null;

        for (int i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);

            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(300);
                    await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
                }

                var handshake = new JsonObject { ["v"] = 1, ["client_id"] = clientId };
                await WriteFrameAsync(pipe, OpHandshake, handshake.ToJsonString(), ct).ConfigureAwait(false);

                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                (int op, JsonNode? body) = await ReadFrameAsync(pipe, readTimeout.Token).ConfigureAwait(false);

                if (op == OpFrame && body?["evt"]?.ToString() == "READY")
                {
                    DiscordUser = body["data"]?["user"]?["username"]?.ToString();
                    return (pipe, null, false);
                }

                pipe.Dispose();
                string message = body?["message"]?.ToString() ?? "handshake refused";
                return (null, message, op == OpClose);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                lastError = ex is OperationCanceledException ? "Discord is not running" : ex.Message;
                pipe.Dispose();
            }
        }

        return (null, lastError ?? "Discord is not running", false);
    }

    /// <summary>Phase 5: the default YTZStrap branding for the presence.</summary>
    public const string DefaultState = AppBrand.Credit;
    public const string DefaultLargeText = AppBrand.Name + " · " + AppBrand.Credit;

    private static string BuildSetActivity(DiscordActivity? activity)
    {
        JsonNode? activityNode = null;

        if (activity != null)
        {
            var node = new JsonObject
            {
                ["details"] = Clip(activity.Details),
                ["state"] = Clip(string.IsNullOrWhiteSpace(activity.State) ? DefaultState : activity.State),
                ["instance"] = false
            };

            if (activity.StartUtc.HasValue)
            {
                node["timestamps"] = new JsonObject
                {
                    ["start"] = new DateTimeOffset(DateTime.SpecifyKind(activity.StartUtc.Value, DateTimeKind.Utc)).ToUnixTimeSeconds()
                };
            }

            var assets = new JsonObject();
            if (!string.IsNullOrEmpty(activity.LargeImage)) assets["large_image"] = activity.LargeImage;
            // Phase 5: YTZStrap hover text whenever an image is shown without one.
            string? largeText = !string.IsNullOrEmpty(activity.LargeText)
                ? activity.LargeText
                : !string.IsNullOrEmpty(activity.LargeImage) ? DefaultLargeText : null;
            if (!string.IsNullOrEmpty(largeText)) assets["large_text"] = Clip(largeText);
            if (assets.Count > 0) node["assets"] = assets;

            if (!string.IsNullOrEmpty(activity.ButtonLabel) && !string.IsNullOrEmpty(activity.ButtonUrl))
            {
                node["buttons"] = new JsonArray(new JsonObject
                {
                    ["label"] = activity.ButtonLabel.Length > 32 ? activity.ButtonLabel[..32] : activity.ButtonLabel,
                    ["url"] = activity.ButtonUrl
                });
            }

            activityNode = node;
        }

        var command = new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activityNode
            },
            ["nonce"] = Guid.NewGuid().ToString()
        };

        return command.ToJsonString();
    }

    /// <summary>Discord wants 2 to 128 characters.</summary>
    private static string Clip(string text)
    {
        text = text.Trim();
        if (text.Length > 128) text = text[..127] + "…";
        return text.Length < 2 ? text.PadRight(2) : text;
    }

    private static async Task WriteFrameAsync(Stream pipe, int opcode, string json, CancellationToken ct)
    {
        byte[] payload = Encoding.UTF8.GetBytes(json);
        byte[] frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), payload.Length);
        payload.CopyTo(frame, 8);

        await pipe.WriteAsync(frame, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<(int Op, JsonNode? Body)> ReadFrameAsync(Stream pipe, CancellationToken ct)
    {
        byte[] header = new byte[8];
        await ReadExactlyAsync(pipe, header, ct).ConfigureAwait(false);

        int op = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (length < 0 || length > MaxFrameBytes) throw new InvalidDataException("Bad Discord IPC frame length " + length);

        byte[] body = new byte[length];
        await ReadExactlyAsync(pipe, body, ct).ConfigureAwait(false);

        JsonNode? json = null;
        try
        {
            json = length > 0 ? JsonNode.Parse(body) : null;
        }
        catch
        {
            // Not JSON: ignored.
        }

        return (op, json);
    }

    private static async Task ReadExactlyAsync(Stream pipe, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await pipe.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Discord closed the pipe.");
            total += read;
        }
    }

    private static async Task TryClearAndCloseAsync(NamedPipeClientStream pipe)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await WriteFrameAsync(pipe, OpFrame, BuildSetActivity(null), timeout.Token).ConfigureAwait(false);
            await WriteFrameAsync(pipe, OpClose, "{}", timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            // Already gone.
        }
        finally
        {
            try { pipe.Dispose(); } catch { /* ignore */ }
        }
    }

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;

        _cts.Cancel();
        try
        {
            // Give the loop a moment to clear the presence and close the pipe.
            _loop.Wait(TimeSpan.FromSeconds(1.5));
        }
        catch
        {
            // Ignore.
        }

        _cts.Dispose();
        _wake.Dispose();
    }
}
// === PART 1 OF 1: END ===
