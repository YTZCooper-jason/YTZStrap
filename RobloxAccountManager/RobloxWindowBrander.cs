using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// Phase 10 / v1.1 (YTZStrap): Roblox client window &amp; taskbar branding with standard Win32 window
/// APIs only: SendMessageTimeoutW with WM_SETTEXT for the title (title bar, Alt+Tab, taskbar) and
/// with WM_SETICON (ICON_SMALL / ICON_BIG) for the icon, using the YTZ monogram in the active
/// color design. Nothing reads or writes process memory or binaries.
///
/// - Only the main game window of RobloxPlayerBeta.exe (window class WINDOWSCLIENT, or a window
///   titled "Roblox") is branded; dialogs and other windows are left alone.
/// - Title: always "YTZStrap", or "YTZStrap — &lt;account&gt;" for a client launched from an account,
///   whatever color design is active (the color name never goes in the title; the
///   caller masks the name in Streamer Privacy Mode).
/// - Tick() (every couple of seconds, off the UI thread) re-applies the title when Roblox resets
///   it during loading, and brands new windows.
/// - The original title and icons are remembered per window and put back when branding is
///   turned off or the app closes (our icon handles die with this process).
/// - Does nothing at all while LiveClientGuard.BackgroundTuneDisabled (--no-background-tune).
/// - v1.8 (no black-screen flicker): a window is left alone for the first LaunchGraceSeconds after
///   its process starts (Roblox is creating its window and swapchain), its title is sent at most
///   MaxTitleSends times (if Roblox keeps resetting it, Roblox wins instead of a tug of war), the
///   icons are sent once per color design, and WM_SETTEXT goes through SendMessageTimeout so a
///   busy game thread is never waited on.
/// </summary>
public sealed class RobloxWindowBrander : IDisposable
{
    public const string RobloxWindowClass = "WINDOWSCLIENT";
    public const string TitleSeparator = " — ";

    private const uint WM_SETICON = 0x0080;
    private const uint WM_GETICON = 0x007F;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint SMTO_NORMAL = 0x0000;
    private const uint MessageTimeoutMs = WindowArranger.WindowQueryTimeoutMs; // v1.9: 100 ms (was 500)
    private const uint WM_SETTEXT = 0x000C;
    public const int LaunchGraceSeconds = 20;  // v1.8
    public const int MaxTitleSends = 3;        // v1.8

    private sealed class Branded
    {
        public int Pid;
        public string OriginalTitle = "Roblox";
        public IntPtr OriginalSmall;
        public IntPtr OriginalBig;
        public int IconGeneration = -1;
        public int TitleSends;           // v1.8
        public string? LastSentTitle;    // v1.8
    }

    private readonly object _lock = new();
    private readonly Dictionary<IntPtr, Branded> _branded = new();
    private int _enabled = 1;
    private int _ticking;
    private bool _disposed;
    private IntPtr _iconSmall;
    private IntPtr _iconBig;
    private int _iconGeneration;
    private readonly List<IntPtr> _retiredIcons = new();

    /// <summary>"Brand Roblox Window as YTZStrap" (on by default).</summary>
    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) == 1;
        set => Volatile.Write(ref _enabled, value ? 1 : 0);
    }

    /// <summary>The (already privacy-masked) account name for a process id, or null.</summary>
    public Func<int, string?>? ResolveAccountName { get; set; }

    /// <summary>Windows currently branded.</summary>
    public int BrandedCount
    {
        get
        {
            lock (_lock) return _branded.Count;
        }
    }

    public string LastNote { get; private set; } = "No Roblox window branded yet.";

    /// <summary>The title for a client: "YTZStrap" or "YTZStrap — name".</summary>
    public static string TitleFor(string? accountName) =>
        string.IsNullOrWhiteSpace(accountName) ? AppBrand.Name : AppBrand.Name + TitleSeparator + accountName.Trim();

    /// <summary>New icons in the color design; windows pick them up on the next Tick.</summary>
    public void SetAccent(Color accent)
    {
        IntPtr small = YtzEmblem.CreateHIcon(GetSystemMetrics(SM_CXSMICON) is > 0 and var s ? Math.Max(16, s) : 16, accent);
        IntPtr big = YtzEmblem.CreateHIcon(GetSystemMetrics(SM_CXICON) is > 0 and var b ? Math.Max(32, b) : 32, accent);

        lock (_lock)
        {
            // Old handles stay alive until no window can still be showing them (Dispose / RevertAll).
            if (_iconSmall != IntPtr.Zero) _retiredIcons.Add(_iconSmall);
            if (_iconBig != IntPtr.Zero) _retiredIcons.Add(_iconBig);
            _iconSmall = small;
            _iconBig = big;
            _iconGeneration++;
        }
    }

    /// <summary>One pass: brand every Roblox game window (or revert them when turned off).</summary>
    public void Tick()
    {
        if (_disposed || LiveClientGuard.BackgroundTuneDisabled) return;
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;

        try
        {
            if (!Enabled)
            {
                RevertAll();
                return;
            }

            Dictionary<int, DateTime> started = RobloxPidsWithStart();
            HashSet<int> pids = started.Keys.ToHashSet();
            if (pids.Count == 0)
            {
                lock (_lock) _branded.Clear();
                return;
            }

            List<(IntPtr Hwnd, int Pid)> windows = FindGameWindows(pids);
            int branded = 0;

            lock (_lock)
            {
                foreach (IntPtr dead in _branded.Keys.Where(h => !IsWindow(h) || !windows.Any(w => w.Hwnd == h)).ToList())
                {
                    _branded.Remove(dead);
                }
            }

            int waiting = 0;
            foreach ((IntPtr hwnd, int pid) in windows)
            {
                if (IsHungAppWindow(hwnd)) continue;

                // v1.8: hands off while the client is still starting (window + swapchain creation).
                if (started.TryGetValue(pid, out DateTime startUtc) && (DateTime.UtcNow - startUtc).TotalSeconds < LaunchGraceSeconds)
                {
                    waiting++;
                    continue;
                }

                string current = GetTitle(hwnd);
                string desired = TitleFor(SafeResolve(pid));
                Branded state;

                lock (_lock)
                {
                    if (!_branded.TryGetValue(hwnd, out state!))
                    {
                        state = new Branded
                        {
                            Pid = pid,
                            OriginalTitle = IsOurTitle(current) || current.Length == 0 ? "Roblox" : current,
                            OriginalSmall = GetIcon(hwnd, ICON_SMALL),
                            OriginalBig = GetIcon(hwnd, ICON_BIG)
                        };
                        _branded[hwnd] = state;
                    }
                }

                // Roblox may set its own title while loading: keep the original up to date and re-brand.
                if (!IsOurTitle(current) && current.Length > 0) state.OriginalTitle = current;
                // v1.8: only a real change is sent, and at most MaxTitleSends times per window (a new
                // account name for the same window resets the count).
                if (!string.Equals(current, desired, StringComparison.Ordinal))
                {
                    if (!string.Equals(state.LastSentTitle, desired, StringComparison.Ordinal)) state.TitleSends = 0;
                    if (state.TitleSends < MaxTitleSends)
                    {
                        state.TitleSends++;
                        state.LastSentTitle = desired;
                        SendTitle(hwnd, desired);
                    }
                }

                IntPtr small, big;
                int generation;
                lock (_lock)
                {
                    small = _iconSmall;
                    big = _iconBig;
                    generation = _iconGeneration;
                }

                if (state.IconGeneration != generation && small != IntPtr.Zero)
                {
                    SendIcon(hwnd, ICON_SMALL, small);
                    SendIcon(hwnd, ICON_BIG, big);
                    state.IconGeneration = generation;
                }

                branded++;
            }

            LastNote = branded == 0
                ? (waiting > 0 ? "Waiting for Roblox to finish starting before branding its window." : "No Roblox window open.")
                : branded + " Roblox window(s) branded as " + AppBrand.Name + ".";
        }
        catch (Exception ex)
        {
            LastNote = "Window branding paused: " + ex.Message;
        }
        finally
        {
            Volatile.Write(ref _ticking, 0);
        }
    }

    /// <summary>Puts the original title and icons back on every window this branded.</summary>
    public void RevertAll()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return;

        List<KeyValuePair<IntPtr, Branded>> windows;
        lock (_lock)
        {
            windows = _branded.ToList();
            _branded.Clear();
        }

        foreach ((IntPtr hwnd, Branded state) in windows)
        {
            try
            {
                if (!IsWindow(hwnd) || IsHungAppWindow(hwnd)) continue;
                if (IsOurTitle(GetTitle(hwnd))) SendTitle(hwnd, state.OriginalTitle);
                if (state.IconGeneration >= 0)
                {
                    SendIcon(hwnd, ICON_SMALL, state.OriginalSmall);
                    SendIcon(hwnd, ICON_BIG, state.OriginalBig);
                }
            }
            catch
            {
                // Best effort.
            }
        }

        if (windows.Count > 0) LastNote = "Roblox window titles and icons restored.";
    }

    public void Dispose()
    {
        if (_disposed) return;
        RevertAll();
        _disposed = true;

        lock (_lock)
        {
            foreach (IntPtr icon in _retiredIcons) YtzEmblem.DestroyHIcon(icon);
            _retiredIcons.Clear();
            YtzEmblem.DestroyHIcon(_iconSmall);
            YtzEmblem.DestroyHIcon(_iconBig);
            _iconSmall = _iconBig = IntPtr.Zero;
        }
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private string? SafeResolve(int pid)
    {
        try
        {
            return ResolveAccountName?.Invoke(pid);
        }
        catch
        {
            return null;
        }
    }

    // v1.1: a window an older build titled "YTZ Gold" also counts as ours, so it is re-titled
    // "YTZStrap" (and its real title, not the old brand, is what comes back on revert).
    private static bool IsOurTitle(string title) =>
        IsBrandTitle(title, AppBrand.Name) || IsBrandTitle(title, AppBrand.PreviousName);

    private static bool IsBrandTitle(string title, string brand) =>
        title.Equals(brand, StringComparison.Ordinal) ||
        title.StartsWith(brand + TitleSeparator, StringComparison.Ordinal);

    /// <summary>Running RobloxPlayerBeta ids with their start time (UTC; MinValue when unreadable).</summary>
    private static Dictionary<int, DateTime> RobloxPidsWithStart()
    {
        var pids = new Dictionary<int, DateTime>();
        foreach (Process process in RobloxProcessIdentity.GetGameProcesses())
        {
            using (process)
            {
                // v3.0: a RobloxPlayerBeta Launch client (either mode) keeps Roblox's own title and icon.
                if (ProcessTuner.IsStockClient(process.Id)) continue;

                DateTime start;
                try
                {
                    start = process.StartTime.ToUniversalTime();
                }
                catch
                {
                    start = DateTime.MinValue;
                }

                pids[process.Id] = start;
            }
        }

        return pids;
    }

    /// <summary>v1.8: WM_SETTEXT with a timeout (never blocks on a busy or hung game thread).</summary>
    private static void SendTitle(IntPtr hwnd, string title)
    {
        IntPtr text = Marshal.StringToHGlobalUni(title);
        try
        {
            SendMessageTimeoutW(hwnd, WM_SETTEXT, IntPtr.Zero, text, SMTO_ABORTIFHUNG | SMTO_NORMAL, MessageTimeoutMs, out _);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    private static List<(IntPtr, int)> FindGameWindows(HashSet<int> pids)
    {
        var found = new List<(IntPtr, int)>();
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (!pids.Contains((int)pid)) return true;
                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true; // owned dialogs

                var cls = new StringBuilder(64);
                GetClassNameW(hwnd, cls, cls.Capacity);
                string title = GetTitle(hwnd);

                if (string.Equals(cls.ToString(), RobloxWindowClass, StringComparison.Ordinal) ||
                    title.Equals("Roblox", StringComparison.Ordinal) || IsOurTitle(title))
                {
                    found.Add((hwnd, (int)pid));
                }
            }
            catch
            {
                // Skip this window.
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static string GetTitle(IntPtr hwnd)
    {
        int length = GetWindowTextLengthW(hwnd);
        if (length <= 0) return string.Empty;
        var text = new StringBuilder(length + 1);
        GetWindowTextW(hwnd, text, text.Capacity);
        return text.ToString();
    }

    private static IntPtr GetIcon(IntPtr hwnd, int which)
    {
        SendMessageTimeoutW(hwnd, WM_GETICON, (IntPtr)which, IntPtr.Zero, SMTO_ABORTIFHUNG | SMTO_NORMAL, MessageTimeoutMs, out IntPtr result);
        return result;
    }

    private static void SendIcon(IntPtr hwnd, int which, IntPtr icon) =>
        SendMessageTimeoutW(hwnd, WM_SETICON, (IntPtr)which, icon, SMTO_ABORTIFHUNG | SMTO_NORMAL, MessageTimeoutMs, out _);

    private const int SM_CXICON = 11;
    private const int SM_CXSMICON = 49;
    private const uint GW_OWNER = 4;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsHungAppWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
