using System.Globalization;

namespace RobloxAccountManager;

/// <summary>Phase 8: what the Anti-AFK loop presses.</summary>
public enum AfkAction
{
    /// <summary>A Space tap (jump).</summary>
    Jump,

    /// <summary>W held ~120 ms, then S held ~120 ms: a tiny step forward and back.</summary>
    MicroMove,

    /// <summary>A key or macro text of your choice (E, F, 1, SPACE, or tokens such as {KEY:E}{WAIT:200}{KEY:Q}).</summary>
    CustomKey
}

/// <summary>Phase 8: which Roblox windows the Anti-AFK loop sends to.</summary>
public enum AfkTarget
{
    All,
    AltsOnly,
    MainOnly
}

/// <summary>
/// Phase 8 (YTZStrap v8.0): Multi-Client Anti-AFK &amp; Key-Tap Macro Loop.
///
/// Every IntervalSeconds (30 to 600 s) ± a random jitter, it sends one short action (Jump, a W/S
/// micro-movement or a custom key) to every RobloxPlayerBeta window in the chosen target (all, alts
/// only, or Main only), which keeps clients clear of Roblox's 20-minute idle kick.
///
/// Input goes through MacroBroadcaster: real SendInput key presses (hardware scan codes) into each
/// window while it is briefly in front, with focus handed back afterwards. Roblox reads raw
/// keyboard input, so a PostMessage'd WM_KEYDOWN is ignored by the game; SendInput is the method
/// that actually reaches it. MacroBroadcaster holds InputCoordinator's input lock, so the loop
/// never collides with a launching client, the per-account Anti-AFK pulse or a manual macro, and
/// clients inside their 25-second boot grace are skipped. Disk/Win32 only: no memory access.
///
/// Drive it from the UI thread: call Tick() once a second (focus switching needs the UI thread).
/// </summary>
public sealed class MacroEngine
{
    public const int MinIntervalSeconds = 30;
    public const int MaxIntervalSeconds = 600;
    public const int MaxJitterSeconds = 120;

    private readonly Func<ISet<int>> _mainPids;
    private readonly Func<IReadOnlyCollection<int>> _robloxPids;
    private readonly Random _random = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private int _intervalSeconds = 300;
    private int _jitterSeconds = 30;

    /// <param name="mainPids">Process ids of the Main client(s).</param>
    /// <param name="robloxPids">Process ids of every running RobloxPlayerBeta.</param>
    public MacroEngine(Func<ISet<int>> mainPids, Func<IReadOnlyCollection<int>> robloxPids)
    {
        _mainPids = mainPids;
        _robloxPids = robloxPids;
    }

    /// <summary>Raised on the UI thread after start, stop and every cycle.</summary>
    public event EventHandler? StateChanged;

    public bool Running { get; private set; }
    public bool Busy => _busy;

    public AfkAction Action { get; set; } = AfkAction.Jump;
    public AfkTarget Target { get; set; } = AfkTarget.All;

    /// <summary>Used by AfkAction.CustomKey.</summary>
    public string CustomKey { get; set; } = "E";

    public int IntervalSeconds
    {
        get => _intervalSeconds;
        set => _intervalSeconds = Math.Clamp(value, MinIntervalSeconds, MaxIntervalSeconds);
    }

    /// <summary>± seconds added to each wait (never more than half the interval).</summary>
    public int JitterSeconds
    {
        get => _jitterSeconds;
        set => _jitterSeconds = Math.Clamp(value, 0, MaxJitterSeconds);
    }

    public DateTime NextRunUtc { get; private set; } = DateTime.MaxValue;
    public DateTime LastRunUtc { get; private set; } = DateTime.MinValue;
    public string LastResult { get; private set; } = "Not run yet.";
    public int Cycles { get; private set; }

    /// <summary>Seconds until the next action, or -1 when stopped.</summary>
    public int SecondsUntilNext =>
        !Running ? -1 : Math.Max(0, (int)Math.Ceiling((NextRunUtc - DateTime.UtcNow).TotalSeconds));

    public void Start()
    {
        if (Running) return;

        Running = true;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        ScheduleNext(firstRun: true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the loop and aborts a cycle that is sending right now (between windows).</summary>
    public void Stop(string? reason = null)
    {
        bool was = Running;
        Running = false;
        NextRunUtc = DateTime.MaxValue;

        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }

        if (reason != null) LastResult = reason;
        if (was || reason != null) StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Once a second from the UI thread: runs the cycle when it is due.</summary>
    public void Tick()
    {
        if (!Running || _busy || DateTime.UtcNow < NextRunUtc) return;

        // Phase 9: --no-background-tune: the loop never sends anything.
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            ScheduleNext(firstRun: false);
            LastResult = "Cycle " + LiveClientGuard.SkippedNote + ".";
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _ = RunCycleAsync();
    }

    /// <summary>One cycle now (also while stopped), then the loop continues from now.</summary>
    public Task RunNowAsync()
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            LastResult = "Run Now " + LiveClientGuard.SkippedNote + ".";
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        return _busy ? Task.CompletedTask : RunCycleAsync();
    }

    /// <summary>The MacroBroadcaster text for the current action.</summary>
    public string BuildMacroText()
    {
        switch (Action)
        {
            case AfkAction.Jump:
                return "{SPACE}";
            case AfkAction.MicroMove:
                return "{HOLD:W:120}{WAIT:120}{HOLD:S:120}";
        }

        string key = (CustomKey ?? string.Empty).Trim();
        if (key.Length == 0) return "{SPACE}";

        // Already macro text with tokens: use it as typed.
        if (key.Contains('{')) return key;

        string upper = key.ToUpperInvariant();
        if (upper is "SPACE" or "ENTER" or "TAB" or "ESC") return "{" + upper + "}";
        if (upper.Length == 1 && char.IsLetterOrDigit(upper[0])) return "{KEY:" + upper + "}";
        if (upper.Length is 2 or 3 && upper[0] == 'F' && int.TryParse(upper.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int f) && f is >= 1 and <= 12)
        {
            return "{KEY:" + upper + "}";
        }

        // Anything else is typed as text (for example "/e wave").
        return key;
    }

    public static string DescribeAction(AfkAction action) => action switch
    {
        AfkAction.Jump => "Jump (Space)",
        AfkAction.MicroMove => "Micro-move (W/S tap)",
        _ => "Custom key"
    };

    public static string DescribeTarget(AfkTarget target) => target switch
    {
        AfkTarget.AltsOnly => "alts only",
        AfkTarget.MainOnly => "Main only",
        _ => "all Roblox clients"
    };

    private void ScheduleNext(bool firstRun = false)
    {
        if (!Running)
        {
            NextRunUtc = DateTime.MaxValue;
            return;
        }

        int jitter = Math.Min(JitterSeconds, IntervalSeconds / 2);
        int wait = IntervalSeconds + (jitter > 0 ? _random.Next(-jitter, jitter + 1) : 0);

        // The first action comes quickly after Start, so you can see it working.
        if (firstRun) wait = Math.Min(wait, 10);

        NextRunUtc = DateTime.UtcNow.AddSeconds(Math.Max(5, wait));
    }

    private async Task RunCycleAsync()
    {
        _busy = true;
        CancellationToken token = _cts?.Token ?? CancellationToken.None;

        try
        {
            ISet<int> main;
            IReadOnlyCollection<int> all;
            try
            {
                main = _mainPids();
                all = _robloxPids();
            }
            catch
            {
                main = new HashSet<int>();
                all = Array.Empty<int>();
            }

            HashSet<int>? exclude = null;
            switch (Target)
            {
                case AfkTarget.AltsOnly:
                    exclude = new HashSet<int>(main);
                    break;
                case AfkTarget.MainOnly:
                    if (main.Count == 0)
                    {
                        LastResult = "Skipped: no Main client is running (set a Main account and launch it).";
                        return;
                    }

                    exclude = new HashSet<int>(all.Where(pid => !main.Contains(pid)));
                    break;
            }

            MacroResult result = await MacroBroadcaster.BroadcastKeySequenceAsync(
                BuildMacroText(), false, 40, exclude, () => token.IsCancellationRequested, true, token);

            Cycles++;
            LastRunUtc = DateTime.UtcNow;
            string time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

            if (result.SkippedBusy)
            {
                LastResult = time + ": skipped (a client is launching or another macro is running); retrying soon.";
                if (Running) NextRunUtc = DateTime.UtcNow.AddSeconds(15);
                return;
            }

            LastResult = result.WindowCount == 0
                ? time + ": no Roblox windows in the target" + (result.SkippedBooting > 0 ? $" ({result.SkippedBooting} still booting)." : ".")
                : result.Aborted
                    ? $"{time}: stopped after {result.Succeeded} of {result.WindowCount} window(s)."
                    : $"{time}: {DescribeAction(Action)} sent to {result.Succeeded} of {result.WindowCount} window(s).";

            ScheduleNext();
        }
        catch (ArgumentException ex)
        {
            LastResult = "Custom key not valid: " + ex.Message;
            Stop();
        }
        catch (OperationCanceledException)
        {
            LastResult = "Stopped.";
        }
        catch (Exception ex)
        {
            LastResult = "Cycle failed: " + ex.Message;
            ScheduleNext();
        }
        finally
        {
            _busy = false;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
