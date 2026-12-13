using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>Phase 6: the window layouts WindowArranger can apply.</summary>
public enum WindowLayout
{
    Grid2x2,
    Grid3x2,
    MainSideAlts,
    Cascade
}

/// <summary>
/// Phase 6 (YTZStrap v6.0): Multi-Account Window Grid Arranger.
///
/// Finds every visible top-level RobloxPlayerBeta window with EnumWindows and moves it with
/// SetWindowPos (no activation, so the window you are using keeps focus). Only window positions
/// and sizes change; Roblox itself is never touched. Windows 10/11's invisible resize borders are
/// measured (DWMWA_EXTENDED_FRAME_BOUNDS) so the visible frames meet edge to edge.
/// </summary>
public static class WindowArranger
{
    public const string RobloxProcessName = "RobloxPlayerBeta";

    /// <summary>One Roblox client window.</summary>
    public readonly record struct RobloxClientWindow(IntPtr Handle, int Pid);

    /// <summary>The result of one arrange: how many windows were moved, and how many exist.</summary>
    public readonly record struct ArrangeResult(int Arranged, int Found, int Capacity);

    /// <summary>
    /// Every visible, unowned top-level window of a RobloxPlayerBeta process (one per process:
    /// the largest), Main clients first, then by process id. Never throws.
    /// </summary>
    public static List<RobloxClientWindow> FindRobloxWindows(ISet<int>? mainPids = null)
    {
        var byPid = new Dictionary<int, (IntPtr Handle, long Area)>();
        HashSet<int> robloxPids = GetRobloxPids();
        if (robloxPids.Count == 0) return new List<RobloxClientWindow>();

        try
        {
            EnumWindows((hWnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hWnd) || GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;

                    GetWindowThreadProcessId(hWnd, out uint pid);
                    if (!robloxPids.Contains((int)pid)) return true;
                    if (GetWindowTextLengthSafe(hWnd) == 0) return true; // v1.9: never blocks on a hung client

                    GetWindowRect(hWnd, out RECT r);
                    long area = (long)Math.Max(1, r.Right - r.Left) * Math.Max(1, r.Bottom - r.Top);

                    if (!byPid.TryGetValue((int)pid, out var best) || area > best.Area)
                    {
                        byPid[(int)pid] = (hWnd, area);
                    }
                }
                catch
                {
                    // Skip a window that went away mid-enumeration.
                }

                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // An empty or partial list is acceptable.
        }

        return byPid
            .Select(kv => new RobloxClientWindow(kv.Value.Handle, kv.Key))
            .OrderBy(w => mainPids != null && mainPids.Contains(w.Pid) ? 0 : 1)
            .ThenBy(w => w.Pid)
            .ToList();
    }

    /// <summary>Process ids of every running RobloxPlayerBeta. Never throws.</summary>
    public static HashSet<int> GetRobloxPids()
    {
        var pids = new HashSet<int>();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();
            foreach (Process p in processes)
            {
                try { pids.Add(p.Id); } catch { }
            }
        }
        catch
        {
            // None found.
        }
        finally
        {
            foreach (Process p in processes) p.Dispose();
        }

        return pids;
    }

    /// <summary>
    /// Arranges the Roblox windows in area (normally the primary screen's working area).
    /// mainPids decides which window is "Main" for MainSideAlts (falls back to the foreground
    /// Roblox window, then the lowest process id). Never throws.
    /// </summary>
    public static ArrangeResult Arrange(WindowLayout layout, Rectangle area, ISet<int> mainPids)
    {
        // Phase 9: --no-background-tune never moves a live client's window.
        if (LiveClientGuard.BackgroundTuneDisabled) return new ArrangeResult(0, 0, 0);

        List<RobloxClientWindow> windows = FindRobloxWindows(mainPids);

        // v1.9: a protected Solo Strap Main client keeps its normal window: grids and cascades
        // leave it alone (Main + side alts still gives it the main area).
        if (layout != WindowLayout.MainSideAlts)
        {
            windows = windows.Where(w => !ProcessTuner.IsProtectedMain(w.Pid)).ToList();
        }

        // v3.0: a RobloxPlayerBeta Compatibility Mode client keeps the window Roblox gave it.
        windows = windows.Where(w => !ProcessTuner.IsUntouchedClient(w.Pid)).ToList();

        if (windows.Count == 0 || area.Width <= 0 || area.Height <= 0) return new ArrangeResult(0, windows.Count, 0);

        try
        {
            switch (layout)
            {
                case WindowLayout.Grid2x2:
                    return ArrangeGrid(windows, area, 2, 2);

                case WindowLayout.Grid3x2:
                    return ArrangeGrid(windows, area, 3, 2);

                case WindowLayout.MainSideAlts:
                    return ArrangeMainSide(windows, area, mainPids);

                default:
                    return ArrangeCascade(windows, area);
            }
        }
        catch
        {
            return new ArrangeResult(0, windows.Count, 0);
        }
    }

    // ---------------------------------------------------------------------
    // Layouts
    // ---------------------------------------------------------------------

    private static ArrangeResult ArrangeGrid(List<RobloxClientWindow> windows, Rectangle area, int columns, int rows)
    {
        int capacity = columns * rows;
        int arranged = 0;

        for (int i = 0; i < Math.Min(capacity, windows.Count); i++)
        {
            Rectangle cell = Cell(area, columns, rows, i % columns, i / columns);
            if (Place(windows[i].Handle, cell)) arranged++;
        }

        return new ArrangeResult(arranged, windows.Count, capacity);
    }

    private static ArrangeResult ArrangeMainSide(List<RobloxClientWindow> windows, Rectangle area, ISet<int> mainPids)
    {
        // The Main window: a tracked Main client, else the Roblox window in front, else the first.
        int mainIndex = windows.FindIndex(w => mainPids.Contains(w.Pid));
        if (mainIndex < 0)
        {
            IntPtr foreground = GetForegroundWindow();
            mainIndex = Math.Max(0, windows.FindIndex(w => w.Handle == foreground));
        }

        RobloxClientWindow main = windows[mainIndex];
        List<RobloxClientWindow> alts = windows.Where((_, i) => i != mainIndex).ToList();

        if (alts.Count == 0)
        {
            return new ArrangeResult(Place(main.Handle, area) ? 1 : 0, 1, int.MaxValue);
        }

        // Main gets two thirds of the width; the alts stack in the remaining third (in more than
        // one column when there are over four of them).
        int mainWidth = area.Width * 2 / 3;
        var mainArea = new Rectangle(area.Left, area.Top, mainWidth, area.Height);
        var sideArea = new Rectangle(area.Left + mainWidth, area.Top, area.Width - mainWidth, area.Height);

        int arranged = Place(main.Handle, mainArea) ? 1 : 0;

        int columns = (int)Math.Ceiling(alts.Count / 4.0);
        int rows = (int)Math.Ceiling(alts.Count / (double)columns);

        for (int i = 0; i < alts.Count; i++)
        {
            Rectangle cell = Cell(sideArea, columns, rows, i % columns, i / columns);
            if (Place(alts[i].Handle, cell)) arranged++;
        }

        return new ArrangeResult(arranged, windows.Count, int.MaxValue);
    }

    private static ArrangeResult ArrangeCascade(List<RobloxClientWindow> windows, Rectangle area)
    {
        int width = Math.Max(640, area.Width * 3 / 5);
        int height = Math.Max(400, area.Height * 3 / 5);
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);

        int step = Math.Max(24, SystemInformation.CaptionHeight + 10);
        int maxX = Math.Max(1, area.Width - width);
        int maxY = Math.Max(1, area.Height - height);
        int perRun = Math.Max(1, Math.Min(maxX / step, maxY / step) + 1);

        int arranged = 0;
        for (int i = 0; i < windows.Count; i++)
        {
            // Wrap back to the top-left (shifted one step right) when the cascade reaches the edge.
            int k = i % perRun;
            int run = i / perRun;
            int x = area.Left + Math.Min(maxX, k * step + run * step * 2);
            int y = area.Top + Math.Min(maxY, k * step);

            // HWND_TOP in order: each later window lands on top of the previous one.
            if (Place(windows[i].Handle, new Rectangle(x, y, width, height), bringToTop: true)) arranged++;
        }

        return new ArrangeResult(arranged, windows.Count, int.MaxValue);
    }

    private static Rectangle Cell(Rectangle area, int columns, int rows, int column, int row)
    {
        int x0 = area.Left + area.Width * column / columns;
        int x1 = area.Left + area.Width * (column + 1) / columns;
        int y0 = area.Top + area.Height * row / rows;
        int y1 = area.Top + area.Height * (row + 1) / rows;
        return new Rectangle(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>
    /// Restores a minimized or maximized window without activating it, then moves it so that its
    /// visible frame is exactly target. bringToTop puts it above the other windows (Cascade, in
    /// order, so each later window lands on top); otherwise the z-order is kept.
    /// </summary>
    private static bool Place(IntPtr hWnd, Rectangle target, bool bringToTop = false)
    {
        if (!IsWindow(hWnd)) return false;

        if (IsIconic(hWnd) || IsZoomed(hWnd))
        {
            ShowWindow(hWnd, SW_SHOWNOACTIVATE);
        }

        (int left, int top, int right, int bottom) = InvisibleBorders(hWnd);

        uint flags = SWP_NOACTIVATE | SWP_NOOWNERZORDER;
        if (!bringToTop) flags |= SWP_NOZORDER;

        return SetWindowPos(hWnd, HWND_TOP,
            target.X - left, target.Y - top,
            target.Width + left + right, target.Height + top + bottom,
            flags);
    }

    private static (int Left, int Top, int Right, int Bottom) InvisibleBorders(IntPtr hWnd)
    {
        try
        {
            if (GetWindowRect(hWnd, out RECT window) &&
                DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) == 0)
            {
                int l = frame.Left - window.Left, t = frame.Top - window.Top;
                int r = window.Right - frame.Right, b = window.Bottom - frame.Bottom;

                // Only plausible border sizes; anything odd falls back to the plain rectangle.
                if (l is >= 0 and <= 32 && t is >= 0 and <= 32 && r is >= 0 and <= 32 && b is >= 0 and <= 32)
                {
                    return (l, t, r, b);
                }
            }
        }
        catch
        {
            // No DWM.
        }

        return (0, 0, 0, 0);
    }

    // ---------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    private const uint GW_OWNER = 4;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero; // Ignored with SWP_NOZORDER.

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    private const uint WM_GETTEXTLENGTH = 0x000E;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    /// <summary>v1.9: window queries never wait more than this on another process.</summary>
    public const uint WindowQueryTimeoutMs = 100;

    /// <summary>
    /// v1.9: WM_GETTEXTLENGTH through SendMessageTimeout (SMTO_ABORTIFHUNG, 100 ms): a hung or
    /// busy Roblox window can never block the caller. 0 when it does not answer in time.
    /// </summary>
    public static int GetWindowTextLengthSafe(IntPtr hWnd)
    {
        return SendMessageTimeoutW(hWnd, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, WindowQueryTimeoutMs, out IntPtr length) != IntPtr.Zero
            ? (int)Math.Min(int.MaxValue, Math.Max(0, length.ToInt64()))
            : 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

    /// <summary>The process id that owns the foreground window, or 0. Never throws.</summary>
    public static int GetForegroundPid()
    {
        try
        {
            IntPtr hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero) return 0;
            GetWindowThreadProcessId(hWnd, out uint pid);
            return (int)pid;
        }
        catch
        {
            return 0;
        }
    }
}

/// <summary>
/// Phase 6: Auto-Mute Background Alts.
///
/// Uses Windows Core Audio (IAudioSessionManager2 → IAudioSessionControl2 → ISimpleAudioVolume)
/// to mute the audio sessions of every Roblox client except the Main client(s) and the Roblox
/// window you are using (or, while another app is in front, the Roblox window you used last).
/// Only the per-app mute flag is changed; volume levels stay as you set them. Sessions this class
/// muted are unmuted again when it is turned off or disposed.
/// The Core Audio work runs on a thread-pool (MTA) thread; Update is called from the UI thread.
/// </summary>
public sealed class BackgroundAltMuter : IDisposable
{
    private readonly object _lock = new();
    private readonly HashSet<int> _mutedByUs = new();
    private HashSet<int> _lastAudible = new();
    private DateTime _lastPassUtc = DateTime.MinValue;
    private int _lastActivePid;
    private int _busy;
    private bool _enabled;
    private bool _disposed;

    /// <summary>How many Roblox clients are muted by this feature right now.</summary>
    public int MutedCount
    {
        get { lock (_lock) return _mutedByUs.Count; }
    }

    /// <summary>The Roblox process that is audible because you are using it (0 = none yet).</summary>
    public int ActivePid => _lastActivePid;

    /// <summary>The last Core Audio error, or empty.</summary>
    public string LastError { get; private set; } = string.Empty;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _lastAudible = new HashSet<int>();

            if (!value)
            {
                _ = Task.Run(() => RestoreMuted(all: false));
            }
        }
    }

    /// <summary>
    /// v1.9: a Core Audio sweep never runs while the foreground window is changing (Alt-Tab, a new
    /// client taking focus): the foreground must be stable this long first, because synchronous
    /// audio-session calls during the switch stall Windows input dispatch (the cursor freeze).
    /// </summary>
    public const int ForegroundSettleMilliseconds = 1500;

    private int _lastSeenForeground;
    private DateTime _foregroundChangedUtc = DateTime.MinValue;

    /// <summary>
    /// Call about twice a second, from a worker thread (v1.9; one call at a time). mainPids = the
    /// Main client(s), protected Solo launches included: they are always audible.
    /// A Core Audio pass runs when the audible set changes, and every 2 seconds for new sessions,
    /// but never while the foreground window is still settling after a switch.
    /// </summary>
    public void Update(ISet<int> mainPids, ISet<int> robloxPids)
    {
        // Phase 9: --no-background-tune never mutes a live client.
        if (!_enabled || _disposed || LiveClientGuard.BackgroundTuneDisabled) return;

        int foreground = WindowArranger.GetForegroundPid();
        DateTime nowUtc = DateTime.UtcNow;
        if (foreground != _lastSeenForeground)
        {
            _lastSeenForeground = foreground;
            _foregroundChangedUtc = nowUtc;
        }

        if ((nowUtc - _foregroundChangedUtc).TotalMilliseconds < ForegroundSettleMilliseconds) return;

        if (foreground != 0 && robloxPids.Contains(foreground)) _lastActivePid = foreground;
        if (_lastActivePid != 0 && !robloxPids.Contains(_lastActivePid)) _lastActivePid = 0;

        var audible = new HashSet<int>(mainPids.Where(robloxPids.Contains));
        if (_lastActivePid != 0) audible.Add(_lastActivePid);

        // Nothing to go on (no Main, no Roblox window used yet): keep the oldest client audible.
        if (audible.Count == 0 && robloxPids.Count > 0) audible.Add(robloxPids.Min());

        DateTime now = DateTime.UtcNow;
        bool changed = !audible.SetEquals(_lastAudible);
        if (!changed && (now - _lastPassUtc).TotalSeconds < 2) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;

        _lastAudible = audible;
        _lastPassUtc = now;
        var roblox = new HashSet<int>(robloxPids);

        // v1.9: already on a worker thread (MTA): run the pass here.
        try
        {
            if (_enabled && !_disposed) ApplyPass(audible, roblox);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Unmutes every Roblox audio session (also ones muted elsewhere). Never throws.</summary>
    public Task<int> UnmuteAllRobloxAsync() =>
        LiveClientGuard.BackgroundTuneDisabled ? Task.FromResult(0) : Task.Run(() => RestoreMuted(all: true));

    private void ApplyPass(HashSet<int> audible, HashSet<int> robloxPids)
    {
        bool anyChange = false;
        var audibleVolumes = new List<ISimpleAudioVolume>();

        try
        {
            ForEachSession((pid, volume) =>
            {
                if (!robloxPids.Contains(pid)) return false;

                bool muted = volume.GetMute(out int m) == 0 && m != 0;
                bool shouldMute = !audible.Contains(pid);
                Guid ctx = Guid.Empty;

                if (shouldMute && !muted)
                {
                    if (volume.SetMute(1, ref ctx) == 0)
                    {
                        lock (_lock) _mutedByUs.Add(pid);
                        anyChange = true;
                    }
                }
                else if (!shouldMute)
                {
                    // The active / Main client is always audible, even if Windows remembered a mute.
                    if (muted && volume.SetMute(0, ref ctx) == 0) anyChange = true;
                    lock (_lock) _mutedByUs.Remove(pid);
                    audibleVolumes.Add(volume);
                    return true; // Keep this one for the re-assert below.
                }

                return false;
            });

            // Windows remembers the last mute per app; end on "unmuted" so a newly started
            // Roblox client (or one after this feature is off) does not inherit an alt's mute.
            if (anyChange)
            {
                foreach (ISimpleAudioVolume volume in audibleVolumes)
                {
                    Guid ctx = Guid.Empty;
                    try { volume.SetMute(0, ref ctx); } catch { }
                }
            }

            // Forget processes that are gone.
            lock (_lock) _mutedByUs.RemoveWhere(pid => !robloxPids.Contains(pid));
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            foreach (ISimpleAudioVolume volume in audibleVolumes) Release(volume);
        }
    }

    private int RestoreMuted(bool all)
    {
        int restored = 0;

        try
        {
            HashSet<int> targets;
            lock (_lock) targets = new HashSet<int>(_mutedByUs);
            HashSet<int> roblox = all ? WindowArranger.GetRobloxPids() : new HashSet<int>();

            ForEachSession((pid, volume) =>
            {
                if (!targets.Contains(pid) && !roblox.Contains(pid)) return false;

                if (volume.GetMute(out int m) == 0 && m != 0)
                {
                    Guid ctx = Guid.Empty;
                    if (volume.SetMute(0, ref ctx) == 0) restored++;
                }

                return false;
            });

            lock (_lock) _mutedByUs.Clear();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        return restored;
    }

    /// <summary>
    /// Calls visit for every audio session of every active playback device. visit returns true
    /// to keep the ISimpleAudioVolume (the caller releases it); otherwise it is released here.
    /// </summary>
    private static void ForEachSession(Func<int, ISimpleAudioVolume, bool> visit)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? devices = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (enumerator.EnumAudioEndpoints(ERender, DeviceStateActive, out devices) != 0 || devices == null) return;
            if (devices.GetCount(out int deviceCount) != 0) return;

            for (int d = 0; d < deviceCount; d++)
            {
                IMMDevice? device = null;
                IAudioSessionManager2? manager = null;
                IAudioSessionEnumerator? sessions = null;

                try
                {
                    if (devices.Item(d, out device) != 0 || device == null) continue;

                    Guid iid = typeof(IAudioSessionManager2).GUID;
                    if (device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object managerObject) != 0) continue;
                    manager = managerObject as IAudioSessionManager2;
                    if (manager == null || manager.GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                    if (sessions.GetCount(out int count) != 0) continue;

                    for (int s = 0; s < count; s++)
                    {
                        object? sessionObject = null;
                        bool keep = false;
                        ISimpleAudioVolume? volume = null;

                        try
                        {
                            if (sessions.GetSession(s, out sessionObject) != 0 || sessionObject == null) continue;
                            if (sessionObject is not IAudioSessionControl2 control) continue;
                            if (control.GetState(out int state) == 0 && state == AudioSessionStateExpired) continue;
                            if (control.GetProcessId(out uint pid) != 0 || pid == 0) continue; // multi-process / system

                            volume = sessionObject as ISimpleAudioVolume;
                            if (volume == null) continue;

                            keep = visit((int)pid, volume);
                        }
                        catch
                        {
                            // One odd session must not stop the rest.
                        }
                        finally
                        {
                            if (!keep) Release(sessionObject);
                        }
                    }
                }
                finally
                {
                    Release(sessions);
                    Release(manager);
                    Release(device);
                }
            }
        }
        finally
        {
            Release(devices);
            Release(enumerator);
        }
    }

    private static void Release(object? comObject)
    {
        try
        {
            if (comObject != null && Marshal.IsComObject(comObject)) Marshal.ReleaseComObject(comObject);
        }
        catch
        {
            // Already released.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _enabled = false;

        // Synchronous on purpose: the app is closing, so muted alts must be unmuted now.
        RestoreMuted(all: false);
        _disposed = true;
    }

    // ---------------------------------------------------------------------
    // Core Audio COM interop (only the vtable slots that are used are typed)
    // ---------------------------------------------------------------------

    private const int ERender = 0;
    private const int DeviceStateActive = 0x1;
    private const int ClsctxAll = 0x17;
    private const int AudioSessionStateExpired = 2;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr eventContext);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr eventContext);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(IntPtr grouping, IntPtr eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);

        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute(int mute, ref Guid eventContext);
        [PreserveSig] int GetMute(out int mute);
    }
}
