// === PART 1 OF 2: START ===
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// Result of a broadcast. WindowCount is the number of windows targeted, Succeeded the number
/// that received the whole macro, and Aborted is true if shouldAbort stopped it early.
/// v2.2: SkippedBusy is true when nothing was sent because input is paused (a client is
/// launching) or InputLock was not free within 2 seconds (Anti-AFK or another macro was
/// running). SkippedBooting is the number of windows left out because their client is still
/// inside the 25-second boot grace period or its account is being rotated.
/// </summary>
public sealed record MacroResult(int WindowCount, int Succeeded, bool Aborted,
    bool SkippedBusy = false, int SkippedBooting = 0);

/// <summary>
/// Sends the same keystrokes to every running Roblox window, one after another. Each window is
/// focused briefly (real input only goes to the focused window), gets the macro through
/// SendInput, and focus then returns to the window you were using.
///
/// Macro text: normal characters are typed as they are, for example "/e dance" or "1" or "e".
/// Special keys use braces: {SPACE} {ENTER} {TAB} {ESC} {BACKSPACE} {UP} {DOWN} {LEFT} {RIGHT}
/// and {WAIT:500} to pause 500 ms. Use {{ for a literal { and }} for a literal }.
/// Letters and digits are sent as real key presses (so games react to them); characters that
/// the current keyboard layout cannot produce are sent as Unicode text instead.
/// v2.7 (Multi-Step Macro Sequence Tokens), usable anywhere in the macro text and in
/// SavedAccount.CustomMacroText (token names are case-insensitive):
///   {WAIT:ms}      pause, clamped to 50..10000 ms
///   {SPACE} {ENTER} {TAB} {ESC}   hardware scan code tap (0x39, 0x1C, 0x0F, 0x01), 45 to 90 ms
///   {KEY:X}        hardware scan code tap of X (A to Z, 0 to 9 or F1 to F12), 45 to 90 ms
///   {HOLD:X:ms}    hold X (same keys as KEY, plus SPACE, ENTER, TAB, ESC) for 100..10000 ms;
///                  the key up is always sent in a finally block
///   {CLICK}        left mouse click where the cursor is: down, 35 ms, up (in a finally block)
/// Plain text without tokens is typed exactly as before.
/// Call from the UI thread (focus switching uses the calling thread's input state).
/// v2.2: Every broadcast first takes InputCoordinator's InputLock (2-second timeout) and always
/// releases it, so it never collides with Anti-AFK or a client that is launching.
/// v2.4: An overload takes per-account macro overrides (keyed by Alias, for example
/// SavedAccount.CustomMacroText). A window whose account has a non-blank override gets that
/// macro; every other window gets the default macro text.
/// </summary>
public static class MacroBroadcaster
{
    public const int MaxMacroLength = 500;
    public const int MaxDelayMilliseconds = 5000;

    // v2.7: {WAIT:ms} range (values outside it are clamped, not rejected).
    public const int MinWaitTokenMs = 50;
    public const int MaxWaitTokenMs = 10000;

    // v2.7: {HOLD:X:ms} range (clamped).
    public const int MinHoldTokenMs = 100;
    public const int MaxHoldTokenMs = 10000;

    // v2.7: hold time of a scan code tap ({SPACE}, {ENTER}, {TAB}, {ESC}, {KEY:X}).
    public const int MinTapMs = 45;
    public const int MaxTapMs = 90;

    // v2.7: how long {CLICK} keeps the left button down.
    public const int ClickHoldMs = 35;

    // How long a broadcast waits for InputCoordinator.InputLock before skipping the cycle.
    public const int InputLockTimeoutMs = 2000;

    private const string RobloxProcessName = "RobloxPlayerBeta";

    /// <summary>
    /// v2.2: Optional check that returns true for a process id whose account is being rotated
    /// (AccountLiveStatus.IsRotating). FarmAutomationManager sets it; null means no account is
    /// treated as rotating. Called on the broadcasting (UI) thread; exceptions are ignored.
    /// </summary>
    public static Func<int, bool>? IsPidRotating { get; set; }

    /// <summary>
    /// v2.4: Optional lookup from a process id to the account alias that owns it, used for
    /// per-account macro overrides when the overload is not given its own aliasForPid. Set it
    /// once, for example MacroBroadcaster.ResolveAliasForPid = _processes.GetAliasForPid.
    /// Called on the broadcasting (UI) thread; exceptions are ignored.
    /// </summary>
    public static Func<int, string?>? ResolveAliasForPid { get; set; }

    // ---------- P/Invoke ----------
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanW(char ch);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_RETURN = 0x0D;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    // ---------- Macro steps ----------
    private enum StepKind
    {
        Key,        // a virtual key, optionally with Shift
        Unicode,    // a character typed as Unicode text
        Wait,       // a pause
        ScanTap,    // v2.7: a hardware scan code tap (45 to 90 ms)
        ScanHold,   // v2.7: a hardware scan code held for WaitMs
        Click       // v2.7: a left mouse click
    }

    private sealed record MacroStep(StepKind Kind, ushort Vk, bool Shift, bool Extended, char Character, int WaitMs,
        ushort Scan = 0);

    // Keys typed by virtual key (layout-mapped), as before v2.7.
    private static readonly Dictionary<string, (ushort vk, bool extended)> NamedKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["BACKSPACE"] = (0x08, false),
            ["LEFT"] = (0x25, true),
            ["UP"] = (0x26, true),
            ["RIGHT"] = (0x27, true),
            ["DOWN"] = (0x28, true)
        };

    // v2.7: {SPACE} {ENTER} {TAB} {ESC} as fixed hardware scan codes (set 1), with their virtual key.
    private static readonly Dictionary<string, (ushort scan, ushort vk)> ScanNamedKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["SPACE"] = (0x39, 0x20),
            ["ENTER"] = (0x1C, VK_RETURN),
            ["TAB"] = (0x0F, 0x09),
            ["ESC"] = (0x01, 0x1B)
        };

    // v2.7: {KEY:X} and {HOLD:X:ms} keys: A to Z, 0 to 9, F1 to F12, as (scan code, virtual key).
    private static readonly Dictionary<string, (ushort scan, ushort vk)> ScanKeys = BuildScanKeys();

    private static Dictionary<string, (ushort scan, ushort vk)> BuildScanKeys()
    {
        var keys = new Dictionary<string, (ushort scan, ushort vk)>(StringComparer.OrdinalIgnoreCase);

        // Letters, US scan code set 1 (the scan code is the physical key, whatever the layout).
        ushort[] letterScans =
        {
            0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, // A..M
            0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C  // N..Z
        };

        for (int i = 0; i < 26; i++)
        {
            char letter = (char)('A' + i);
            keys[letter.ToString()] = (letterScans[i], (ushort)letter);
        }

        // 1..9 are 0x02..0x0A, 0 is 0x0B.
        for (int digit = 1; digit <= 9; digit++)
        {
            keys[digit.ToString(System.Globalization.CultureInfo.InvariantCulture)] =
                ((ushort)(0x01 + digit), (ushort)('0' + digit));
        }

        keys["0"] = (0x0B, (ushort)'0');

        // F1..F10 are 0x3B..0x44, F11 0x57, F12 0x58. Virtual keys F1..F12 are 0x70..0x7B.
        for (int f = 1; f <= 10; f++)
        {
            keys["F" + f.ToString(System.Globalization.CultureInfo.InvariantCulture)] =
                ((ushort)(0x3A + f), (ushort)(0x6F + f));
        }

        keys["F11"] = (0x57, 0x7A);
        keys["F12"] = (0x58, 0x7B);

        return keys;
    }

    private const string KnownTokensText =
        "SPACE, ENTER, TAB, ESC, BACKSPACE, LEFT, UP, RIGHT, DOWN, WAIT:ms, KEY:X, HOLD:X:ms, CLICK";

    /// <summary>
    /// Turns macro text into steps. Throws ArgumentException for bad syntax.
    /// </summary>
    private static List<MacroStep> ParseMacro(string macroText, bool pressEnterAfter)
    {
        var steps = new List<MacroStep>();
        string text = macroText ?? string.Empty;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    steps.Add(CharStep('{'));
                    i++;
                    continue;
                }

                int close = text.IndexOf('}', i + 1);
                if (close < 0)
                {
                    throw new ArgumentException("A { in the macro has no closing }. Use {{ for a literal {.");
                }

                string token = text.Substring(i + 1, close - i - 1).Trim();
                i = close;

                steps.Add(ParseToken(token));

                continue;
            }

            if (c == '}')
            {
                if (i + 1 < text.Length && text[i + 1] == '}')
                {
                    steps.Add(CharStep('}'));
                    i++;
                    continue;
                }

                throw new ArgumentException("A stray } in the macro. Use }} for a literal }.");
            }

            if (c == '\r' || c == '\n')
            {
                continue;
            }

            steps.Add(CharStep(c));
        }

        if (pressEnterAfter)
        {
            steps.Add(new MacroStep(StepKind.Key, VK_RETURN, false, false, '\0', 0));
        }

        return steps;
    }

    /// <summary>
    /// v2.7: Turns the text between { and } into one step. Throws ArgumentException for an
    /// unknown token or a bad number or key name. Numbers outside their range are clamped.
    /// </summary>
    private static MacroStep ParseToken(string token)
    {
        string[] parts = token.Split(':');
        string name = parts[0].Trim();

        if (name.Equals("WAIT", StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 2 || !TryParseMilliseconds(parts[1], out int wait))
            {
                throw new ArgumentException(
                    $"{{WAIT:ms}} needs a number of milliseconds ({MinWaitTokenMs} to {MaxWaitTokenMs}).");
            }

            return new MacroStep(StepKind.Wait, 0, false, false, '\0',
                Math.Clamp(wait, MinWaitTokenMs, MaxWaitTokenMs));
        }

        if (name.Equals("KEY", StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 2 || !ScanKeys.TryGetValue(parts[1].Trim(), out var key))
            {
                throw new ArgumentException("{KEY:X} needs one key: A to Z, 0 to 9 or F1 to F12.");
            }

            return new MacroStep(StepKind.ScanTap, key.vk, false, false, '\0', 0, key.scan);
        }

        if (name.Equals("HOLD", StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 3)
            {
                throw new ArgumentException("{HOLD:X:ms} needs a key and a number of milliseconds, for example {HOLD:E:2000}.");
            }

            string keyName = parts[1].Trim();

            if (!ScanKeys.TryGetValue(keyName, out var key) && !ScanNamedKeys.TryGetValue(keyName, out key))
            {
                throw new ArgumentException(
                    "{HOLD:X:ms} needs a key: A to Z, 0 to 9, F1 to F12, SPACE, ENTER, TAB or ESC.");
            }

            if (!TryParseMilliseconds(parts[2], out int hold))
            {
                throw new ArgumentException(
                    $"{{HOLD:X:ms}} needs a number of milliseconds ({MinHoldTokenMs} to {MaxHoldTokenMs}).");
            }

            return new MacroStep(StepKind.ScanHold, key.vk, false, false, '\0',
                Math.Clamp(hold, MinHoldTokenMs, MaxHoldTokenMs), key.scan);
        }

        if (parts.Length == 1)
        {
            if (name.Equals("CLICK", StringComparison.OrdinalIgnoreCase))
            {
                return new MacroStep(StepKind.Click, 0, false, false, '\0', ClickHoldMs);
            }

            if (ScanNamedKeys.TryGetValue(name, out var scanNamed))
            {
                return new MacroStep(StepKind.ScanTap, scanNamed.vk, false, false, '\0', 0, scanNamed.scan);
            }

            if (NamedKeys.TryGetValue(name, out var named))
            {
                return new MacroStep(StepKind.Key, named.vk, false, named.extended, '\0', 0);
            }
        }

        throw new ArgumentException($"Unknown key {{{token}}}. Known keys: {KnownTokensText}.");
    }

    private static bool TryParseMilliseconds(string text, out int milliseconds)
    {
        // Very large numbers are clamped by the caller, so accept anything that fits a long.
        if (long.TryParse(text.Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out long value))
        {
            milliseconds = (int)Math.Min(value, int.MaxValue);
            return true;
        }

        milliseconds = 0;
        return false;
    }

    /// <summary>
    /// A typed character: a real key press when the keyboard layout has a plain key (or Shift
    /// plus key) for it, otherwise Unicode text.
    /// </summary>
    private static MacroStep CharStep(char c)
    {
        short scan = VkKeyScanW(c);

        if (scan != -1)
        {
            ushort vk = (ushort)(scan & 0xFF);
            int shiftState = (scan >> 8) & 0xFF;

            // Only plain and Shift keys are handled; Ctrl/Alt combinations fall back to Unicode.
            if (shiftState == 0 || shiftState == 1)
            {
                return new MacroStep(StepKind.Key, vk, shiftState == 1, false, c, 0);
            }
        }

        return new MacroStep(StepKind.Unicode, 0, false, false, c, 0);
    }

    // =====================================================================
    // Public API
    // =====================================================================

    /// <summary>
    /// Sends the macro to every running Roblox window (all of them). Use the overload with
    /// excludePids to skip the Main account.
    /// </summary>
    public static Task<MacroResult> BroadcastKeySequenceAsync(
        string macroText, bool pressEnterAfter, int delayBetweenKeysMs)
    {
        return BroadcastKeySequenceAsync(macroText, pressEnterAfter, delayBetweenKeysMs, null, null);
    }

    /// <summary>
    /// Sends the macro to every running Roblox window except the processes in excludePids
    /// (pass the Main account's process id to target only alts). Each window is restored if
    /// minimized, focused briefly, sent the keys (delayBetweenKeysMs, 0 to 5000, between key
    /// presses) and minimized again if it was minimized before. Focus finally returns to the
    /// window you were using. shouldAbort is checked before each window.
    /// v2.2: InputCoordinator.TryAcquireInputAsync(2000, ct) is taken first and always released
    /// in a finally block. If input is paused or the lock is busy, nothing is sent and the result
    /// has SkippedBusy = true. With skipBootingClients (the default), windows whose process is
    /// younger than ProcessHelper.BootGraceSeconds (25 s) or whose account is rotating
    /// (IsPidRotating) are left out and counted in SkippedBooting.
    /// Throws ArgumentException for an empty or invalid macro.
    /// </summary>
    public static async Task<MacroResult> BroadcastKeySequenceAsync(
        string macroText, bool pressEnterAfter, int delayBetweenKeysMs,
        ISet<int>? excludePids, Func<bool>? shouldAbort,
        bool skipBootingClients = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(macroText) && !pressEnterAfter)
        {
            throw new ArgumentException("The macro is empty.", nameof(macroText));
        }

        ValidateLength(macroText, nameof(macroText), null);

        int keyDelay = Math.Clamp(delayBetweenKeysMs, 0, MaxDelayMilliseconds);
        List<MacroStep> steps = ParseMacro(macroText ?? string.Empty, pressEnterAfter);

        return await RunBroadcastAsync(
            _ => steps, keyDelay, excludePids, shouldAbort, skipBootingClients, ct);
    }

    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===
    /// <summary>
    /// v2.4: Same as the overload above, but a window whose account (found with aliasForPid,
    /// or ResolveAliasForPid when that is null) has a non-blank entry in
    /// perAccountMacroOverrides (keyed by Alias, case-insensitive) gets that macro instead of
    /// macroText. pressEnterAfter applies to every macro. With a null or empty dictionary it
    /// behaves exactly like the overload above. If macroText is blank and pressEnterAfter is
    /// off, only windows with an override are sent anything. Every override is checked before
    /// anything is sent. Throws ArgumentException when no window could get a macro (all blank)
    /// or when a macro (the default or an override, named by alias) is too long or invalid.
    /// </summary>
    public static async Task<MacroResult> BroadcastKeySequenceAsync(
        string macroText, bool pressEnterAfter, int delayBetweenKeysMs,
        ISet<int>? excludePids, Func<bool>? shouldAbort,
        IReadOnlyDictionary<string, string>? perAccountMacroOverrides,
        Func<int, string?>? aliasForPid = null,
        bool skipBootingClients = true, CancellationToken ct = default)
    {
        // Phase 9: --no-background-tune: never send input to a live client.
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            return new MacroResult(0, 0, Aborted: true);
        }

        // Parse every non-blank override up front, so a bad one fails before any key is sent.
        var overrideSteps = new Dictionary<string, List<MacroStep>>(StringComparer.OrdinalIgnoreCase);

        if (perAccountMacroOverrides != null)
        {
            foreach (KeyValuePair<string, string> entry in perAccountMacroOverrides)
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                string alias = entry.Key.Trim();
                ValidateLength(entry.Value, nameof(perAccountMacroOverrides), alias);

                try
                {
                    overrideSteps[alias] = ParseMacro(entry.Value, pressEnterAfter);
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException(
                        $"The custom macro for '{alias}' is invalid: {ex.Message}", nameof(perAccountMacroOverrides), ex);
                }
            }
        }

        bool hasDefault = !string.IsNullOrWhiteSpace(macroText) || pressEnterAfter;

        if (!hasDefault && overrideSteps.Count == 0)
        {
            throw new ArgumentException("The macro is empty.", nameof(macroText));
        }

        ValidateLength(macroText, nameof(macroText), null);

        int keyDelay = Math.Clamp(delayBetweenKeysMs, 0, MaxDelayMilliseconds);
        List<MacroStep>? defaultSteps = hasDefault
            ? ParseMacro(macroText ?? string.Empty, pressEnterAfter)
            : null;

        if (overrideSteps.Count == 0)
        {
            return await RunBroadcastAsync(
                _ => defaultSteps, keyDelay, excludePids, shouldAbort, skipBootingClients, ct);
        }

        Func<int, string?>? lookup = aliasForPid ?? ResolveAliasForPid;

        List<MacroStep>? StepsForPid(int pid)
        {
            string? alias = SafeAliasForPid(lookup, pid);

            if (!string.IsNullOrWhiteSpace(alias) &&
                overrideSteps.TryGetValue(alias.Trim(), out List<MacroStep>? custom))
            {
                return custom;
            }

            return defaultSteps;
        }

        return await RunBroadcastAsync(
            StepsForPid, keyDelay, excludePids, shouldAbort, skipBootingClients, ct);
    }

    private static void ValidateLength(string? text, string parameterName, string? alias)
    {
        if ((text ?? string.Empty).Length <= MaxMacroLength)
        {
            return;
        }

        string owner = alias == null ? "The macro" : $"The custom macro for '{alias}'";
        throw new ArgumentException($"{owner} can be at most {MaxMacroLength} characters.", parameterName);
    }

    private static string? SafeAliasForPid(Func<int, string?>? lookup, int pid)
    {
        if (lookup == null)
        {
            return null;
        }

        try
        {
            return lookup(pid);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Takes InputCoordinator.InputLock, runs the broadcast and always releases the lock.
    /// stepsForPid picks the macro for each window; null leaves that window out.
    /// </summary>
    private static async Task<MacroResult> RunBroadcastAsync(
        Func<int, List<MacroStep>?> stepsForPid, int keyDelay, ISet<int>? excludePids,
        Func<bool>? shouldAbort, bool skipBootingClients, CancellationToken ct)
    {
        // v2.2: one input sender at a time. Not awaited with ConfigureAwait(false), so the rest of
        // the broadcast stays on the calling (UI) thread, which focus switching needs.
        if (!await InputCoordinator.TryAcquireInputAsync(InputLockTimeoutMs, ct))
        {
            return new MacroResult(0, 0, false, SkippedBusy: true);
        }

        try
        {
            return await BroadcastWhileHoldingLockAsync(
                stepsForPid, keyDelay, excludePids, shouldAbort, skipBootingClients, ct);
        }
        finally
        {
            InputCoordinator.ReleaseInput();
        }
    }

    /// <summary>
    /// The broadcast itself. Only called while InputCoordinator.InputLock is held.
    /// v2.4: each window gets the steps stepsForPid returns for its process; a window with no
    /// steps is not targeted and not counted.
    /// </summary>
    private static async Task<MacroResult> BroadcastWhileHoldingLockAsync(
        Func<int, List<MacroStep>?> stepsForPid, int keyDelay, ISet<int>? excludePids,
        Func<bool>? shouldAbort, bool skipBootingClients, CancellationToken ct)
    {
        List<(IntPtr handle, int pid)> candidates =
            GetRobloxWindows(excludePids, skipBootingClients, out int skippedBooting);

        var windows = new List<(IntPtr handle, List<MacroStep> steps)>();

        foreach (var (handle, pid) in candidates)
        {
            List<MacroStep>? steps = stepsForPid(pid);
            if (steps != null && steps.Count > 0)
            {
                windows.Add((handle, steps));
            }
        }

        if (windows.Count == 0)
        {
            return new MacroResult(0, 0, false, SkippedBooting: skippedBooting);
        }

        // Remember what the user is looking at.
        IntPtr previousWindow = GetForegroundWindow();

        int succeeded = 0;
        bool aborted = false;

        try
        {
            foreach (var (hWnd, steps) in windows)
            {
                if ((shouldAbort != null && shouldAbort()) || ct.IsCancellationRequested)
                {
                    aborted = true;
                    break;
                }

                // A client started launching while we were busy: stop and leave its window alone.
                if (InputCoordinator.IsInputPaused)
                {
                    aborted = true;
                    break;
                }

                if (!IsWindow(hWnd)) continue;

                bool wasMinimized = IsIconic(hWnd);

                try
                {
                    ForceForeground(hWnd);
                    await Task.Delay(150);

                    if (GetForegroundWindow() != hWnd)
                    {
                        // Focus was refused; never send keys to the wrong window.
                        continue;
                    }

                    if (await SendStepsAsync(steps, keyDelay))
                    {
                        succeeded++;
                    }
                }
                finally
                {
                    if (wasMinimized && IsWindow(hWnd))
                    {
                        ShowWindow(hWnd, SW_MINIMIZE);
                    }
                }
            }
        }
        finally
        {
            // Give focus back to the window the user was using.
            if (previousWindow != IntPtr.Zero && IsWindow(previousWindow))
            {
                ForceForeground(previousWindow);
            }
        }

        return new MacroResult(windows.Count, succeeded, aborted, SkippedBooting: skippedBooting);
    }

    // =====================================================================
    // Sending input
    // =====================================================================

    private static async Task<bool> SendStepsAsync(List<MacroStep> steps, int keyDelay)
    {
        foreach (MacroStep step in steps)
        {
            switch (step.Kind)
            {
                case StepKind.Wait:
                    await Task.Delay(step.WaitMs);
                    continue;

                case StepKind.Key:
                    if (!await SendKeyAsync(step.Vk, step.Shift, step.Extended))
                    {
                        return false;
                    }
                    break;

                case StepKind.ScanTap:
                    if (!await SendScanHoldAsync(step.Scan, step.Vk, Random.Shared.Next(MinTapMs, MaxTapMs + 1)))
                    {
                        return false;
                    }
                    break;

                case StepKind.ScanHold:
                    if (!await SendScanHoldAsync(step.Scan, step.Vk, step.WaitMs))
                    {
                        return false;
                    }
                    break;

                case StepKind.Click:
                    if (!await SendLeftClickAsync(step.WaitMs))
                    {
                        return false;
                    }
                    break;

                default:
                    if (!await SendUnicodeAsync(step.Character))
                    {
                        return false;
                    }
                    break;
            }

            // The chat box opens on "/", so give it a moment before the next key.
            int wait = step.Character == '/' ? Math.Max(keyDelay, 150) : keyDelay;
            if (wait > 0)
            {
                await Task.Delay(wait);
            }
        }

        return true;
    }

    private static INPUT KeyInput(ushort vk, ushort scan, uint flags)
    {
        var input = new INPUT { type = INPUT_KEYBOARD };
        input.U.ki = new KEYBDINPUT
        {
            wVk = vk,
            wScan = scan,
            dwFlags = flags,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };
        return input;
    }

    private static bool Send(INPUT input)
    {
        return SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT))) == 1;
    }

    /// <summary>
    /// A hardware-style key press (scan code): optional Shift down, key down, 30 ms, key up,
    /// Shift up. Key up is always attempted so no key is left stuck.
    /// </summary>
    private static async Task<bool> SendKeyAsync(ushort vk, bool shift, bool extended)
    {
        ushort scan = (ushort)MapVirtualKeyW(vk, MAPVK_VK_TO_VSC);
        uint extra = extended ? KEYEVENTF_EXTENDEDKEY : 0;
        ushort shiftScan = (ushort)MapVirtualKeyW(VK_SHIFT, MAPVK_VK_TO_VSC);

        bool shiftDown = false;

        try
        {
            if (shift)
            {
                shiftDown = Send(KeyInput(VK_SHIFT, shiftScan, KEYEVENTF_SCANCODE));
            }

            if (!Send(KeyInput(vk, scan, KEYEVENTF_SCANCODE | extra)))
            {
                return false;
            }

            try
            {
                await Task.Delay(30);
            }
            finally
            {
                Send(KeyInput(vk, scan, KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP | extra));
            }

            return true;
        }
        finally
        {
            if (shiftDown)
            {
                Send(KeyInput(VK_SHIFT, shiftScan, KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP));
            }
        }
    }

    /// <summary>
    /// v2.7: Holds a hardware scan code for holdMs. The key up is always sent in a finally block,
    /// so the key can never stay stuck down. Returns false if the key down was refused.
    /// </summary>
    private static async Task<bool> SendScanHoldAsync(ushort scan, ushort vk, int holdMs)
    {
        if (!Send(KeyInput(vk, scan, KEYEVENTF_SCANCODE)))
        {
            return false;
        }

        try
        {
            await Task.Delay(Math.Max(1, holdMs));
        }
        finally
        {
            Send(KeyInput(vk, scan, KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP));
        }

        return true;
    }

    /// <summary>
    /// v2.7: Left mouse click at the current cursor position: MOUSEEVENTF_LEFTDOWN, holdMs,
    /// MOUSEEVENTF_LEFTUP. The button up is always sent in a finally block. Mouse input goes to
    /// the window under the cursor. Returns false if the button down was refused.
    /// </summary>
    private static async Task<bool> SendLeftClickAsync(int holdMs)
    {
        if (!Send(MouseInput(MOUSEEVENTF_LEFTDOWN)))
        {
            return false;
        }

        try
        {
            await Task.Delay(Math.Max(1, holdMs));
        }
        finally
        {
            Send(MouseInput(MOUSEEVENTF_LEFTUP));
        }

        return true;
    }

    private static INPUT MouseInput(uint flags)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi = new MOUSEINPUT
        {
            dx = 0,
            dy = 0,
            mouseData = 0,
            dwFlags = flags,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };
        return input;
    }

    private static async Task<bool> SendUnicodeAsync(char c)
    {
        if (!Send(KeyInput(0, c, KEYEVENTF_UNICODE)))
        {
            return false;
        }

        try
        {
            await Task.Delay(20);
        }
        finally
        {
            Send(KeyInput(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
        }

        return true;
    }

    // =====================================================================
    // Windows
    // =====================================================================

    /// <summary>
    /// Every Roblox window to send to, by process id, without duplicates and without the
    /// excluded processes. With skipBootingClients, processes younger than the boot grace period
    /// and processes of rotating accounts are left out and counted in skippedBooting.
    /// </summary>
    private static List<(IntPtr handle, int pid)> GetRobloxWindows(
        ISet<int>? excludePids, bool skipBootingClients, out int skippedBooting)
    {
        var windows = new List<(IntPtr handle, int pid)>();
        Process[] processes = Array.Empty<Process>();
        skippedBooting = 0;

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);

            foreach (Process process in processes.OrderBy(p => SafeId(p)))
            {
                try
                {
                    int pid = process.Id;

                    if (excludePids != null && excludePids.Contains(pid))
                    {
                        continue;
                    }

                    if (skipBootingClients && (IsBooting(process) || IsRotating(pid)))
                    {
                        skippedBooting++;
                        continue;
                    }

                    process.Refresh();
                    IntPtr hWnd = process.MainWindowHandle;

                    if (hWnd != IntPtr.Zero && IsWindow(hWnd) && !windows.Any(w => w.handle == hWnd))
                    {
                        windows.Add((hWnd, pid));
                    }
                }
                catch (InvalidOperationException)
                {
                    // Exited while inspecting; skip it.
                }
                catch (Win32Exception)
                {
                    // No window information for this process; skip it.
                }
            }
        }
        catch
        {
            // Could not list processes; an empty list is acceptable.
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }

        return windows;
    }

    private static int SafeId(Process process)
    {
        try { return process.Id; }
        catch { return -1; }
    }

    /// <summary>
    /// True while the process is younger than ProcessHelper.BootGraceSeconds (25 s). A start
    /// time that cannot be read is treated as not booting, as before v2.2.
    /// </summary>
    private static bool IsBooting(Process process)
    {
        try
        {
            TimeSpan uptime = DateTime.Now - process.StartTime;
            return uptime < TimeSpan.FromSeconds(ProcessHelper.BootGraceSeconds);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsRotating(int pid)
    {
        Func<int, bool>? check = IsPidRotating;
        if (check == null)
        {
            return false;
        }

        try
        {
            return check(pid);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Brings a window to the foreground. Windows blocks background apps from doing this, so
    /// the calling thread is temporarily attached to the current foreground window's thread.
    /// </summary>
    private static void ForceForeground(IntPtr hWnd)
    {
        ShowWindow(hWnd, IsIconic(hWnd) ? SW_RESTORE : SW_SHOW);

        IntPtr foreground = GetForegroundWindow();
        uint foregroundThread = foreground != IntPtr.Zero
            ? GetWindowThreadProcessId(foreground, out _)
            : 0;
        uint currentThread = GetCurrentThreadId();

        bool attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }
}
// === PART 2 OF 2: END ===