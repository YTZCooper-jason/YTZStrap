// === PART 1 OF 2: START ===
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>Phase 2: what happened to a splash-wrapped launch.</summary>
public enum BootstrapOutcome
{
    Launched,
    Cancelled
}

/// <summary>
/// Phase 2: the parts of a roblox-player: URI, for example
/// roblox-player:1+launchmode:play+gameinfo:&lt;ticket&gt;+launchtime:&lt;ms&gt;+placelauncherurl:&lt;encoded&gt;+browsertrackerid:&lt;id&gt;+robloxLocale:en_us+gameLocale:en_us+channel:
/// </summary>
public sealed record RobloxProtocolArgs(
    string RawUri,
    string LaunchMode,
    string? GameInfo,
    string? PlaceLauncherUrl,
    string? BrowserTrackerId,
    string? LaunchTime,
    string? RobloxLocale,
    string? GameLocale)
{
    /// <summary>v1.9: the PlaceId in placelauncherurl (placeId=...), or 0.</summary>
    public long PlaceId
    {
        get
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(PlaceLauncherUrl ?? string.Empty,
                @"[?&]placeId=(\d{1,19})", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            return m.Success && long.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out long id) ? id : 0;
        }
    }

    /// <summary>A website Play click this launcher can start itself.</summary>
    public bool IsPlay =>
        string.Equals(LaunchMode, "play", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrEmpty(GameInfo) && !string.IsNullOrEmpty(PlaceLauncherUrl);

    /// <summary>The same command line RobloxLauncher.StartClient uses, plus launch time and locales.</summary>
    public string BuildPlayerArguments()
    {
        var args = new StringBuilder("--app -t ").Append(GameInfo).Append(" -j \"").Append(PlaceLauncherUrl).Append('"');

        if (!string.IsNullOrEmpty(BrowserTrackerId)) args.Append(" -b ").Append(BrowserTrackerId);
        if (!string.IsNullOrEmpty(LaunchTime)) args.Append(" --launchtime=").Append(LaunchTime);
        if (!string.IsNullOrEmpty(RobloxLocale)) args.Append(" --rloc ").Append(RobloxLocale);
        if (!string.IsNullOrEmpty(GameLocale)) args.Append(" --gloc ").Append(GameLocale);

        return args.ToString();
    }
}

/// <summary>
/// Phase 2 (Strap Launcher): the bootstrapper.
///
/// 1. Splash: RunWithSplashAsync wraps a launch in BootstrapSplashForm with the steps
///    "Checking Roblox client...", "Syncing FastFlags &amp; Mods...", "Launching Roblox...".
///    Form1 uses it for Single-Account Main launches only; batch, group and Auto-Rejoin launches
///    stay silent (they never come through it).
/// 2. roblox-player: protocol: RegisterProtocol points HKCU\Software\Classes\roblox-player at
///    this exe (--strap-protocol "%1"), remembering the previous handler so UnregisterProtocol can
///    put it back. Program.Main hands such a start to RunProtocolLaunch, which shows the splash,
///    writes the SingleAccountMain FastFlags, the Main graphics profile and Mods\ (vanilla
///    textures), then starts RobloxPlayerBeta.exe with the browser's gameinfo, placelauncherurl
///    and browsertrackerid. Anything else (launchmode:app updates, a missing client, a URI it
///    cannot parse) is forwarded untouched to the previous handler, so Roblox's own updater and
///    the existing RobloxLauncher fallbacks keep working and nothing loops back here.
///    Roblox re-registers itself when it updates; the manager re-applies the registration at
///    start-up and once a minute while the option is on.
/// </summary>
public static class BootstrapLauncher
{
    public const string ProtocolArgument = "--strap-protocol";
    public const string ProtocolScheme = "roblox-player";
    public const string ProtocolKeyPath = @"Software\Classes\roblox-player";

    private const string CommandSubKey = @"shell\open\command";
    private const string PreviousCommandValue = "StrapLauncher.PreviousCommand";
    private const string PreviousIconValue = "StrapLauncher.PreviousIcon";
    private const string PreviousScopeValue = "StrapLauncher.PreviousScope";
    private const string LogFileName = "bootstrap.log";

    public const string StepCheckClient = "Checking Roblox client...";

    // v1.4: the theme / loading screen and the skybox / FastFlags are separate splash steps.
    public const string StepSyncUi = "Syncing Gold UI & Fonts...";
    public const string StepSkyFlags = "Applying Skybox & Flags...";
    public const string StepConnect = "Connecting to Server...";

    public static readonly string[] StepNames = { StepCheckClient, StepSyncUi, StepSkyFlags, StepConnect };

    public static string ExecutablePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string DataFolder => Path.Combine(AppContext.BaseDirectory, FlagWatchdogEngine.StrapDataFolderName);

    private static string CommandFor(string exePath) => "\"" + exePath + "\" " + ProtocolArgument + " \"%1\"";

    // =====================================================================
    // Splash runner (used by Form1 and by the protocol launch)
    // =====================================================================

    /// <summary>
    /// Shows the splash (owned by owner, or standalone when owner is null), runs work, then shows
    /// "Roblox is starting" briefly and closes. Returns Cancelled when the user cancelled before
    /// work called LockCancel. Any other exception from work is rethrown after the splash closed.
    /// Must be called on the UI thread.
    /// </summary>
    public static async Task<BootstrapOutcome> RunWithSplashAsync(IWin32Window? owner, string subtitle,
        Func<BootstrapSplashForm, CancellationToken, Task> work)
    {
        var splash = new BootstrapSplashForm(subtitle, standalone: owner == null);

        try
        {
            if (owner != null) CenterOver(splash, owner);
            splash.Show(owner);
            splash.Update();

            // v1.8: the Roblox windows that already exist, so the new client's window is recognised.
            HashSet<IntPtr> existing = await Task.Run(() => WindowArranger.FindRobloxWindows().Select(w => w.Handle).ToHashSet());

            await work(splash, splash.CancellationToken);

            // v1.8: never keep the splash forced on top while Roblox creates its window and swapchain,
            // and close it the moment that window appears (at most 0.9 s, as before).
            splash.ReleaseTopMost();
            splash.Complete("Roblox is starting. Have fun!");
            var shown = Stopwatch.StartNew();
            while (shown.ElapsedMilliseconds < 900 && !splash.IsDisposed)
            {
                await Task.Delay(60);
                bool appeared = await Task.Run(() => WindowArranger.FindRobloxWindows().Any(w => !existing.Contains(w.Handle)));
                if (appeared) break;
            }

            return BootstrapOutcome.Launched;
        }
        catch (OperationCanceledException) when (splash.IsDisposed || splash.IsCancelRequested)
        {
            return BootstrapOutcome.Cancelled;
        }
        finally
        {
            if (!splash.IsDisposed)
            {
                splash.Close();
                splash.Dispose();
            }
        }
    }

    private static void CenterOver(Form splash, IWin32Window owner)
    {
        if (owner is not Form form || form.WindowState == FormWindowState.Minimized || !form.Visible) return;

        splash.StartPosition = FormStartPosition.Manual;
        float scale = form.DeviceDpi / 96f;
        var size = new Size((int)(BootstrapSplashForm.DesignSize.Width * scale), (int)(BootstrapSplashForm.DesignSize.Height * scale));
        splash.Location = new Point(
            form.Left + (form.Width - size.Width) / 2,
            form.Top + (form.Height - size.Height) / 2);
    }

    // =====================================================================
    // Protocol registration (HKCU\Software\Classes\roblox-player)
    // =====================================================================

    /// <summary>True when roblox-player: currently opens this exe.</summary>
    public static bool IsProtocolRegistered()
    {
        DataAccessLog.Note("reg-handler"); // v3.0 Data Access Viewer
        string? command = ReadCommand(Registry.CurrentUser, ProtocolKeyPath);
        return IsOwnCommand(command);
    }

    private static bool IsOwnCommand(string? command) => IsCommandFor(command, ExecutablePath);

    private static bool IsCommandFor(string? command, string exePath)
    {
        return command != null &&
               command.Contains(exePath, StringComparison.OrdinalIgnoreCase) &&
               command.Contains(ProtocolArgument, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v1.3: a handler written by any copy of YTZStrap (the installed YTZStrap.exe, a portable
    /// copy, or the older RobloxAccountManager.exe): they all pass --strap-protocol. Such a command
    /// is never saved as "the previous Roblox handler", so unregistering always gives the link
    /// back to Roblox itself.
    /// </summary>
    /// <summary>v1.7: whether the exe a protocol command starts still exists.</summary>
    private static bool CommandTargetExists(string command)
    {
        try
        {
            string c = command.Trim();
            string exe = c.StartsWith('"')
                ? c[1..Math.Max(1, c.IndexOf('"', 1))]
                : c.Split(' ')[0];
            return exe.Length > 0 && File.Exists(exe);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsStrapCommand(string? command)
    {
        return command != null && command.Contains(ProtocolArgument, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadCommand(RegistryKey hive, string keyPath)
    {
        try
        {
            using RegistryKey? key = hive.OpenSubKey(keyPath + "\\" + CommandSubKey);
            return key?.GetValue(null) as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Makes roblox-player: open this exe for the current user. The handler that was there
    /// (Roblox's, from HKCU or the machine-wide HKLM one) is saved first. Safe to call again:
    /// when Roblox re-registered itself, its new command becomes the saved handler.
    /// </summary>
    public static bool RegisterProtocol(out string message) => RegisterProtocol(ExecutablePath, out message);

    /// <summary>v1.3: RegisterProtocol for another exe (the installer registers the installed copy).</summary>
    public static bool RegisterProtocol(string exePath, out string message)
    {
        try
        {
            string? userCommand = ReadCommand(Registry.CurrentUser, ProtocolKeyPath);

            using RegistryKey key = Registry.CurrentUser.CreateSubKey(ProtocolKeyPath, writable: true);

            if (!IsStrapCommand(userCommand))
            {
                // Remember the handler we are replacing.
                string? previous = userCommand;
                string scope = previous != null ? "HKCU" : "none";
                string? previousIcon = null;

                if (previous != null)
                {
                    using RegistryKey? icon = key.OpenSubKey("DefaultIcon");
                    previousIcon = icon?.GetValue(null) as string;
                }
                else
                {
                    previous = ReadCommand(Registry.LocalMachine, @"SOFTWARE\Classes\roblox-player");
                    if (previous != null) scope = "HKLM";
                }

                if (previous != null && !IsStrapCommand(previous))
                {
                    key.SetValue(PreviousCommandValue, previous);
                }

                if (previousIcon != null) key.SetValue(PreviousIconValue, previousIcon);
                key.SetValue(PreviousScopeValue, scope);
            }

            key.SetValue(null, "URL: Roblox Protocol");
            key.SetValue("URL Protocol", string.Empty);

            using (RegistryKey icon = key.CreateSubKey("DefaultIcon"))
            {
                icon.SetValue(null, "\"" + exePath + "\",0");
            }

            using (RegistryKey command = key.CreateSubKey(CommandSubKey))
            {
                command.SetValue(null, CommandFor(exePath));
            }

            message = "roblox-player: now opens " + AppBrand.Name + ". Play on Roblox.com uses the Single-Account Main profile and Mods.";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not register roblox-player: " + ex.Message;
            return false;
        }
    }

    /// <summary>Gives roblox-player: back to the handler saved by RegisterProtocol.</summary>
    public static bool UnregisterProtocol(out string message)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ProtocolKeyPath, writable: true);
            if (key == null)
            {
                message = "roblox-player: was not registered to " + AppBrand.Name + ".";
                return true;
            }

            string? command = ReadCommand(Registry.CurrentUser, ProtocolKeyPath);
            if (!IsStrapCommand(command))
            {
                // Roblox already took it back; just drop our notes.
                DeleteOurValues(key);
                message = "roblox-player: already belongs to Roblox.";
                return true;
            }

            string scope = key.GetValue(PreviousScopeValue) as string ?? "none";
            string? previous = key.GetValue(PreviousCommandValue) as string;
            string? previousIcon = key.GetValue(PreviousIconValue) as string;

            // v1.7: the saved handler is only used while it still works: not another YTZStrap /
            // older manager command, and its RobloxPlayerBeta.exe still exists (a Roblox update
            // deletes the old version folder). Otherwise Roblox's current player takes it back.
            string? official = RobloxLauncher.FindVanillaRobloxPlayerBetaPath(); // v1.9: always the stock client
            if (previous != null && (IsStrapCommand(previous) || !CommandTargetExists(previous))) previous = null;
            if (previous == null && official != null)
            {
                key.Close();
                Registry.CurrentUser.DeleteSubKeyTree(ProtocolKeyPath, throwOnMissingSubKey: false);
                using (RegistryKey fresh = Registry.CurrentUser.CreateSubKey(ProtocolKeyPath))
                {
                    fresh.SetValue(null, "URL: Roblox Protocol");
                    fresh.SetValue("URL Protocol", string.Empty);
                    using (RegistryKey icon = fresh.CreateSubKey("DefaultIcon")) icon.SetValue(null, official);
                    using (RegistryKey commandKey = fresh.CreateSubKey(CommandSubKey)) commandKey.SetValue(null, "\"" + official + "\" %1");
                }

                message = "roblox-player: was given back to Roblox (" + Path.GetFileName(official) + ").";
                return true;
            }

            if (scope == "HKCU" && previous != null)
            {
                using (RegistryKey commandKey = key.CreateSubKey(CommandSubKey))
                {
                    commandKey.SetValue(null, previous);
                }

                using (RegistryKey icon = key.CreateSubKey("DefaultIcon"))
                {
                    if (previousIcon != null) icon.SetValue(null, previousIcon);
                }

                DeleteOurValues(key);
            }
            else
            {
                // The user key was ours alone: remove it so the machine-wide handler (if any) applies.
                key.Close();
                Registry.CurrentUser.DeleteSubKeyTree(ProtocolKeyPath, throwOnMissingSubKey: false);
            }

            message = "roblox-player: was given back to Roblox.";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not unregister roblox-player: " + ex.Message;
            return false;
        }
    }

    private static void DeleteOurValues(RegistryKey key)
    {
        foreach (string name in new[] { PreviousCommandValue, PreviousIconValue, PreviousScopeValue })
        {
            try
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
            catch
            {
                // Ignore.
            }
        }
    }

    /// <summary>The handler RegisterProtocol replaced, or null.</summary>
    private static string? GetPreviousCommand()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ProtocolKeyPath);
            string? previous = key?.GetValue(PreviousCommandValue) as string;
            return IsStrapCommand(previous) ? null : previous;
        }
        catch
        {
            return null;
        }
    }
    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===

    // =====================================================================
    // Protocol launch (a second process started by the browser)
    // =====================================================================

    /// <summary>True when args are "--strap-protocol &lt;uri&gt;" or a bare roblox-player: URI.</summary>
    public static bool TryGetProtocolUri(string[] args, out string uri)
    {
        uri = string.Empty;
        if (args.Length == 0) return false;

        int index = 0;
        if (string.Equals(args[0], ProtocolArgument, StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 2) return false;
            index = 1;
        }

        string candidate = args[index].Trim().Trim('"');
        if (!candidate.StartsWith(ProtocolScheme + ":", StringComparison.OrdinalIgnoreCase)) return false;

        uri = candidate;
        return true;
    }

    public static bool TryParseProtocolUri(string uri, out RobloxProtocolArgs args)
    {
        args = new RobloxProtocolArgs(uri, string.Empty, null, null, null, null, null, null);

        if (!uri.StartsWith(ProtocolScheme + ":", StringComparison.OrdinalIgnoreCase)) return false;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in uri[(ProtocolScheme.Length + 1)..].Split('+'))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            values[part[..colon]] = part[(colon + 1)..];
        }

        string? Get(string name) => values.TryGetValue(name, out string? v) && v.Length > 0 ? v : null;

        string? placeLauncherUrl = Get("placelauncherurl");
        if (placeLauncherUrl != null)
        {
            try
            {
                placeLauncherUrl = Uri.UnescapeDataString(placeLauncherUrl);
            }
            catch (UriFormatException)
            {
                return false;
            }
        }

        args = new RobloxProtocolArgs(uri, Get("launchmode") ?? string.Empty, Get("gameinfo"), placeLauncherUrl,
            Get("browsertrackerid"), Get("launchtime"), Get("robloxLocale"), Get("gameLocale"));

        // Values go onto a command line: refuse anything that could break out of it.
        string?[] parts = { args.GameInfo, args.PlaceLauncherUrl, args.BrowserTrackerId, args.LaunchTime, args.RobloxLocale, args.GameLocale };
        return parts.All(p => p == null || (p.IndexOf('"') < 0 && p.IndexOfAny(new[] { '\r', '\n' }) < 0)) &&
               new[] { args.GameInfo, args.BrowserTrackerId, args.LaunchTime, args.RobloxLocale, args.GameLocale }
                   .All(p => p == null || !p.Contains(' '));
    }

    /// <summary>
    /// Entry point for a browser launch (from Program.Main, before the Roblox mutex is touched, so
    /// a running manager keeps its multi-instance mutex). Returns the process exit code.
    /// </summary>
    public static int RunProtocolLaunch(string uri)
    {
        // v1.9: Solo browser launches are recorded where the running app sees them.
        ProcessTuner.ProtectedMainStateFolder = DataFolder;

        // v3.0: a browser link is recorded in the same Launch History and Network Activity logs as
        // the app (this process exits right after the start, so there is no follow-up watch here).
        LaunchHistoryStore.Folder = DataFolder;
        NetworkActivityLog.Folder = DataFolder;
        LaunchMonitor.DefaultSource = "Browser link";
        LaunchMonitor.WatchAfterStart = false;

        // Phase 9: the splash uses the saved accent theme (set before any window exists).
        try
        {
            StrapSettings saved = StrapSettings.Load(Path.Combine(DataFolder, StrapSettings.FileName));
            saved.MigrateAccentToYtzGold(); // Phase 10: in memory only (the manager saves it).
            StrapPalette.Accent = Color.FromArgb(saved.AccentArgb);
            RobloxLauncher.PlayerBetaTuning = LaunchMethods.IsTuningMode(saved.PlayerBetaLaunchMode); // v3.0
            PrivacyMode.Active = saved.PrivacyModeOn; // v3.0: Privacy Mode holds in the browser-link process too
        }
        catch
        {
            // Default accent.
        }

        if (!TryParseProtocolUri(uri, out RobloxProtocolArgs args) || !args.IsPlay)
        {
            // launchmode:app (updates), studio links or anything unknown: Roblox handles it.
            bool forwarded = ForwardToRoblox(uri, out string note);
            Log((forwarded ? "Forwarded: " : "Forward failed: ") + note);

            if (!forwarded)
            {
                MessageBox.Show(note, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            return forwarded ? 0 : 1;
        }

        // v2.8 / v2.9 Launch Method: with the Standard Roblox Launch, a browser link goes to Roblox's
        // own launcher workflow; with the RobloxPlayerBeta Launch, straight to the stock RobloxPlayerBeta.exe.
        string method = SavedLaunchMethod();
        if (LaunchMethods.IsStandard(method))
        {
            bool forwarded = OpenWithRobloxLauncher(uri, out string note);
            if (forwarded) RobloxLauncher.NoteLaunch(LaunchMethods.Standard, null);
            else LaunchMonitor.FailWithoutAttempt(LaunchMethods.Standard, "Roblox's launcher could not be started", args.PlaceId);
            Log("Standard Roblox Launch: " + (forwarded ? "forwarded, " : "forward failed, ") + note);
            if (!forwarded) MessageBox.Show(note, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return forwarded ? 0 : 1;
        }

        if (LaunchMethods.IsPlayerBeta(method))
        {
            bool started = StartStockPlayerForLink(args, out string note);
            if (!started) LaunchMonitor.FailWithoutAttempt(LaunchMethods.PlayerBeta, "RobloxPlayerBeta.exe could not be started", args.PlaceId);
            Log("RobloxPlayerBeta Launch: " + note);
            if (!started) MessageBox.Show(note, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return started ? 0 : 1;
        }

        int exitCode = 0;
        var host = new Form
        {
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None,
            Opacity = 0,
            Size = new Size(1, 1),
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000)
        };

        host.Shown += async (_, _) =>
        {
            exitCode = await RunProtocolPlayAsync(args);
            host.Close();
        };

        Application.Run(host);
        return exitCode;
    }

    private static async Task<int> RunProtocolPlayAsync(RobloxProtocolArgs args)
    {
        int code = 0;
        BootstrapSplashForm? errorSplash = null;

        try
        {
            BootstrapOutcome outcome = await RunWithSplashAsync(null, "Bootstrapper  ·  Roblox.com  ·  Single-Account Main",
                async (splash, ct) =>
                {
                    // v1.9: the place of this link, so the per-place Flag Pack and the Per-Game
                    // Profile apply (Main context: browser launches are Single-Account Main).
                    long placeId = args.PlaceId;
                    RobloxLauncher.SetPlaceContext(placeId);

                    // 1. Client: v1.9 the isolated YTZStrap copy (cloned from stock once per
                    // Roblox version); stock Roblox is never modified.
                    splash.SetStep(0, StepCheckClient);
                    splash.SetStatus("Preparing the YTZStrap client…");
                    IsolatedSyncResult sync = await Task.Run(IsolatedClientManager.EnsureSynced, ct);
                    string? exe = sync.PlayerPath;
                    Log(sync.Note);

                    if (exe == null)
                    {
                        splash.SetStatus(RobloxLauncher.FindVanillaRobloxPlayerBetaPath() == null
                            ? "Roblox is not installed: handing over to the Roblox installer…"
                            : "The YTZStrap client could not be prepared: opening stock Roblox instead…");
                        splash.LockCancel();
                        if (!ForwardToRoblox(args.RawUri, out string forwardNote)) throw new InvalidOperationException(forwardNote);
                        LaunchMonitor.Started(LaunchMethods.Enhanced, null, placeId); // v3.0: handed to Roblox
                        Log("No YTZStrap client; forwarded to Roblox.");
                        return;
                    }

                    ct.ThrowIfCancellationRequested();

                    // 2. v1.4: Mods, the custom loading screen and the Roblox UI tint.
                    splash.SetStep(1, StepSyncUi);
                    string uiNote = await Task.Run(ApplyUiForBrowserLaunch, ct);
                    splash.SetStatus(uiNote);
                    Log(uiNote);

                    ct.ThrowIfCancellationRequested();

                    // 3. The skybox, Main FastFlags and the Main graphics profile.
                    splash.SetStep(2, StepSkyFlags);
                    string syncNote = await Task.Run(ApplySkyAndFlagsForBrowserLaunch, ct);
                    splash.SetStatus(syncNote);
                    Log(syncNote);

                    ct.ThrowIfCancellationRequested();

                    // 4. Start the client.
                    splash.SetStep(3, StepConnect);
                    splash.LockCancel();

                    LiveClientGuard.ThrowIfLaunchBlocked(); // v1.8
                    using Process? started = Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args.BuildPlayerArguments(),
                        WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                        UseShellExecute = false
                    });

                    // v1.9: in Solo Strap a browser link is the protected Main client.
                    if (started != null && IsSoloModeSaved()) ProcessTuner.ProtectMainPid(started.Id, "Solo browser link");
                    RobloxLauncher.NoteLaunch(LaunchMethods.Enhanced, started?.Id); // v3.0: Launch History (was not recorded before)

                    Log("Started " + exe + " for a browser launch" + (placeId > 0 ? " (place " + placeId + ")" : string.Empty) + ".");
                });

            if (outcome == BootstrapOutcome.Cancelled)
            {
                Log("Browser launch cancelled.");
                code = 2;
            }
        }
        catch (Exception ex)
        {
            Log("Browser launch failed: " + ex);
            code = 1;
            LaunchMonitor.FailWithoutAttempt(LaunchMethods.Enhanced, "Browser launch failed: " + ex.GetType().Name, args.PlaceId);

            errorSplash = new BootstrapSplashForm("Bootstrapper  ·  Roblox.com", standalone: true);
            errorSplash.Show();
            errorSplash.SetStep(3, StepConnect);
            errorSplash.ShowError("Launch failed: " + ex.Message);
            await errorSplash.WaitForCloseAsync();
        }
        finally
        {
            errorSplash?.Dispose();
        }

        return code;
    }

    /// <summary>v2.9: the saved launch method (v2.8 values migrated by StrapSettings.Validate); Enhanced when unreadable.</summary>
    private static string SavedLaunchMethod()
    {
        try
        {
            return LaunchMethods.Parse(StrapSettings.Load(Path.Combine(DataFolder, StrapSettings.FileName)).LaunchMethod);
        }
        catch
        {
            return LaunchMethods.Enhanced;
        }
    }

    /// <summary>
    /// v2.9 RobloxPlayerBeta Launch of a browser link: the stock RobloxPlayerBeta.exe with the
    /// link's ticket and place (the same command line as the Enhanced launch, no mods or FastFlags).
    /// </summary>
    private static bool StartStockPlayerForLink(RobloxProtocolArgs args, out string note)
    {
        try
        {
            LiveClientGuard.ThrowIfLaunchBlocked();
            string? player = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (player == null) return ForwardToRoblox(args.RawUri, out note); // Roblox's installer takes over

            using Process? started = Process.Start(new ProcessStartInfo
            {
                FileName = player,
                Arguments = args.BuildPlayerArguments(),
                WorkingDirectory = Path.GetDirectoryName(player) ?? string.Empty,
                UseShellExecute = false
            });
            if (started != null && IsSoloModeSaved()) ProcessTuner.ProtectMainPid(started.Id, "Solo browser link");
            RobloxLauncher.NoteLaunch(LaunchMethods.PlayerBeta, started?.Id);
            note = "started the stock " + RobloxLauncher.PlayerExeFileName + (args.PlaceId > 0 ? " (place " + args.PlaceId + ")" : string.Empty) + ".";
            return true;
        }
        catch (Exception ex)
        {
            note = "Could not start " + RobloxLauncher.PlayerExeFileName + ": " + ex.Message;
            return false;
        }
    }

    /// <summary>v1.9: whether the saved app mode is Solo Strap.</summary>
    private static bool IsSoloModeSaved()
    {
        try
        {
            StrapSettings settings = StrapSettings.Load(Path.Combine(DataFolder, StrapSettings.FileName));
            return string.Equals(settings.AppMode, Form1.AppModeSolo, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// v1.4 splash step 2 ("Syncing Gold UI &amp; Fonts"): the Mods\ folder without the potato set,
    /// the custom loading screen, then the Roblox logo &amp; UI tint in the saved color design (or
    /// vanilla when off). Mods go first, so the tint leaves the files a mod owns alone. Never throws.
    /// </summary>
    private static string ApplyUiForBrowserLaunch()
    {
        var notes = new List<string>();
        StrapSettings settings = StrapSettings.Load(Path.Combine(DataFolder, StrapSettings.FileName));

        try
        {
            using var mods = new AssetModManager(DataFolder)
            {
                ModsEnabled = settings.ModsEnabled,
                PotatoEnabled = settings.PotatoStripperEnabled
            };

            ModApplyResult modResult = mods.ApplyProfile(FlagProfileKind.SingleAccountMain, "browser launch");
            notes.Add(modResult.Success ? "Mods: " + (modResult.Copied + modResult.Unchanged) + " file(s)" : modResult.Note);
        }
        catch (Exception ex)
        {
            notes.Add("Mods skipped: " + ex.Message);
        }

        // v1.4: the custom loading screen (vanilla is put back when it is set to Vanilla).
        try
        {
            using var loading = new LoadingScreenManager(DataFolder);
            LoadingApplyResult loadingResult = loading.EnsureSelectedApplied("browser launch");
            if (!loadingResult.NothingToDo) notes.Add(loadingResult.Note);
        }
        catch (Exception ex)
        {
            notes.Add("Loading screen skipped: " + ex.Message);
        }

        // Phase 10: the Roblox logo & UI tint.
        try
        {
            settings.MigrateAccentToYtzGold();
            using var modsRef = new AssetModManager(DataFolder);
            using var theme = new ClientThemeSyncManager(DataFolder, modsRef)
            {
                Enabled = settings.ClientThemeSync
            };

            // v1.9: a Per-Game Profile's color theme wins for its game.
            GameProfile? profile = GameProfileManager.FindSaved(DataFolder, RobloxLauncher.CurrentLaunch?.PlaceId ?? 0);
            theme.SetDesign(profile?.ThemeColor ?? Color.FromArgb(settings.AccentArgb));
            ClientThemeResult themeResult = theme.EnsureForLaunch("browser launch");
            if (themeResult.Tinted + themeResult.Restored + themeResult.Failed > 0) notes.Add(themeResult.Note);
        }
        catch (Exception ex)
        {
            notes.Add("Client theme skipped: " + ex.Message);
        }

        // v1.4: the Sound Pack Studio slots are part of the Mods apply above (Mods-Slots).
        return notes.Count == 0 ? "Gold UI in place." : string.Join("  ·  ", notes);
    }

    /// <summary>
    /// v1.4 splash step 3 ("Applying Skybox &amp; Flags"): the chosen skybox (a Roblox update that
    /// replaced it is repaired here too), SingleAccountMain FastFlags (when the watchdog is on in
    /// the strap settings) and the Main graphics profile. Never throws.
    /// </summary>
    private static string ApplySkyAndFlagsForBrowserLaunch()
    {
        var notes = new List<string>();
        StrapSettings settings = StrapSettings.Load(Path.Combine(DataFolder, StrapSettings.FileName));

        // v1.9: a Per-Game Profile's skybox wins for its game.
        GameProfile? profile = GameProfileManager.FindSaved(DataFolder, RobloxLauncher.CurrentLaunch?.PlaceId ?? 0);
        string skyPreset = profile != null && profile.Skybox.Length > 0 ? profile.Skybox : settings.SelectedSkybox;

        try
        {
            using var sky = new SkyboxManager(DataFolder) { SelectedPreset = skyPreset };
            SkyApplyResult skyResult = sky.EnsureSelectedApplied("browser launch");
            notes.Add(skyResult.NothingToDo ? "Skybox: " + skyPreset : skyResult.Note);
        }
        catch (Exception ex)
        {
            notes.Add("Skybox skipped: " + ex.Message);
        }

        try
        {
            if (settings.WatchdogEnabled)
            {
                using var engine = new FlagWatchdogEngine(DataFolder)
                {
                    StrictAllowlist = settings.StrictAllowlist,
                    SyncNativeFpsCap = settings.SyncNativeFpsCap,
                    ProfileOverride = FlagProfileOverride.ForceMain
                };

                engine.PrepareOverlayForCurrentLaunch(); // v1.9: the per-place Flag Pack of this link's game
                FlagSyncResult result = engine.SyncNow("browser launch", 1, settings.SyncNativeFpsCap);
                notes.Add(result.Success ? "FastFlags: SingleAccountMain (" + result.FlagsWritten + " flags)" : result.Note);
            }
        }
        catch (Exception ex)
        {
            notes.Add("FastFlags skipped: " + ex.Message);
        }

        RobloxLauncher.SetAltGraphicsProfile(false);
        return string.Join("  ·  ", notes);
    }

    /// <summary>
    /// Opens uri with the handler that was registered before this launcher, or the newest
    /// RobloxPlayerBeta.exe (which handles roblox-player: URIs itself). Never starts this exe.
    /// </summary>
    public static bool ForwardToRoblox(string uri, out string note)
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            note = LiveClientGuard.LaunchBlockedNote;
            return false;
        }

        try
        {
            string? previous = GetPreviousCommand();
            if (previous != null && TrySplitCommand(previous, uri, out string exe, out string arguments) &&
                File.Exists(exe) && !string.Equals(Path.GetFullPath(exe), Path.GetFullPath(ExecutablePath), StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo { FileName = exe, Arguments = arguments, UseShellExecute = false })?.Dispose();
                note = "opened with the previous handler " + exe;
                return true;
            }

            // v1.9: a forwarded link goes to the untouched stock client (Roblox's own behavior).
            string? player = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (player != null)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = player,
                    Arguments = "\"" + uri + "\"",
                    WorkingDirectory = Path.GetDirectoryName(player) ?? string.Empty,
                    UseShellExecute = false
                })?.Dispose();
                note = "opened with " + player;
                return true;
            }

            note = "Roblox is not installed. Install it from roblox.com/download, then click Play again.";
            return false;
        }
        catch (Exception ex)
        {
            note = "Could not hand the link to Roblox: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// v2.9: the exe of Roblox's own roblox-player: handler (never a YTZStrap one): the handler
    /// YTZStrap replaced when it is registered, otherwise the one registered now; null when there
    /// is none or its exe is gone. Registry reads only.
    /// </summary>
    public static string? FindRobloxHandlerExe()
    {
        try
        {
            string? command = RobloxHandlerCommand();
            if (command == null || IsStrapCommand(command) || !TrySplitCommand(command, "x", out string exe, out _)) return null;
            return File.Exists(exe) && !string.Equals(Path.GetFullPath(exe), Path.GetFullPath(ExecutablePath), StringComparison.OrdinalIgnoreCase) ? exe : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.9: Roblox's own handler command: the one registered now, or, while any YTZStrap copy
    /// (this one, an installed or a portable copy) holds roblox-player:, the one it replaced.
    /// </summary>
    private static string? RobloxHandlerCommand()
    {
        string? current = ReadCommand(Registry.CurrentUser, ProtocolKeyPath) ?? ReadCommand(Registry.ClassesRoot, ProtocolScheme);
        return current == null || IsStrapCommand(current) ? GetPreviousCommand() : current;
    }

    /// <summary>v2.9: whether a YTZStrap copy other than this one holds roblox-player: (an installed and a portable copy).</summary>
    public static bool IsOtherStrapCopyRegistered()
    {
        string? current = ReadCommand(Registry.CurrentUser, ProtocolKeyPath) ?? ReadCommand(Registry.ClassesRoot, ProtocolScheme);
        return IsStrapCommand(current) && !IsOwnCommand(current);
    }

    /// <summary>
    /// v3.0 handler ownership validation: who opens roblox-player: links (registry reads only, and
    /// the owner exe's version resource). A browser link is handled by the owner copy with the
    /// settings in ITS StrapData, so when another copy owns the link, Play on Roblox.com does not
    /// follow this copy's launch method, FastFlags or mods.
    /// </summary>
    public static HandlerOwnership ReadHandlerOwnership()
    {
        DataAccessLog.Note("reg-handler"); // v3.0 Data Access Viewer
        try
        {
            string? command = ReadCommand(Registry.CurrentUser, ProtocolKeyPath) ?? ReadCommand(Registry.ClassesRoot, ProtocolScheme);
            if (command == null) return new HandlerOwnership(HandlerOwner.None, string.Empty, string.Empty);
            if (IsOwnCommand(command)) return new HandlerOwnership(HandlerOwner.ThisCopy, ExecutablePath, AppBrand.Version);
            if (!IsStrapCommand(command))
            {
                return new HandlerOwnership(HandlerOwner.Roblox, TrySplitCommand(command, "x", out string robloxExe, out _) ? robloxExe : string.Empty, string.Empty);
            }

            if (!TrySplitCommand(command, "x", out string exe, out _) || !File.Exists(exe))
            {
                return new HandlerOwnership(HandlerOwner.MissingCopy, exe, string.Empty);
            }

            string version = string.Empty;
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(exe);
                version = (info.ProductVersion ?? info.FileVersion ?? string.Empty).Split('+')[0].Trim();
            }
            catch
            {
                // Unknown version.
            }

            return new HandlerOwnership(HandlerOwner.OtherCopy, exe, version);
        }
        catch
        {
            return new HandlerOwnership(HandlerOwner.None, string.Empty, string.Empty);
        }
    }

    /// <summary>v2.9: Roblox's own launcher (RobloxPlayerLauncher.exe beside the newest stock client), or null.</summary>
    public static string? FindRobloxPlayerLauncherExe()
    {
        try
        {
            string? stock = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            string? folder = stock == null ? null : Path.GetDirectoryName(stock);
            string? launcher = folder == null ? null : Path.Combine(folder, RobloxLauncher.PlayerLauncherExeName);
            return launcher != null && File.Exists(launcher) ? launcher : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.9 Standard Roblox Launch: opens uri through Roblox's own launcher workflow: Roblox's
    /// registered handler first, then RobloxPlayerLauncher.exe, then (Roblox's own fallback) the
    /// stock RobloxPlayerBeta.exe, which handles roblox-player: URIs itself. Never this exe.
    /// </summary>
    public static bool OpenWithRobloxLauncher(string uri, out string note)
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            note = LiveClientGuard.LaunchBlockedNote;
            return false;
        }

        try
        {
            string? handler = FindRobloxHandlerExe();
            string? command = handler == null ? null : RobloxHandlerCommand();
            if (handler != null && command != null && TrySplitCommand(command, uri, out string exe, out string arguments))
            {
                Process.Start(new ProcessStartInfo { FileName = exe, Arguments = arguments, UseShellExecute = false })?.Dispose();
                note = "opened with Roblox's handler " + Path.GetFileName(exe);
                return true;
            }

            string? launcher = FindRobloxPlayerLauncherExe();
            if (launcher != null)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = launcher,
                    Arguments = "\"" + uri + "\"",
                    WorkingDirectory = Path.GetDirectoryName(launcher) ?? string.Empty,
                    UseShellExecute = false
                })?.Dispose();
                note = "opened with " + Path.GetFileName(launcher);
                return true;
            }
        }
        catch (Exception ex)
        {
            note = "Could not hand the link to Roblox's launcher: " + ex.Message;
            return false;
        }

        return ForwardToRoblox(uri, out note);
    }

    /// <summary>Splits a shell command template ("C:\x.exe" "%1" or C:\x.exe %1) and fills in %1.</summary>
    private static bool TrySplitCommand(string command, string uri, out string exe, out string arguments)
    {
        command = command.Trim();
        exe = string.Empty;
        arguments = string.Empty;

        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            if (end < 0) return false;
            exe = command[1..end];
            arguments = command[(end + 1)..].Trim();
        }
        else
        {
            int exeEnd = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeEnd < 0) return false;
            exe = command[..(exeEnd + 4)];
            arguments = command[(exeEnd + 4)..].Trim();
        }

        arguments = arguments.Contains("%1", StringComparison.Ordinal)
            ? arguments.Replace("\"%1\"", "\"" + uri + "\"").Replace("%1", uri)
            : (arguments + " \"" + uri + "\"").Trim();

        return exe.Length > 0;
    }

    private static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            string path = Path.Combine(DataFolder, LogFileName);

            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
            {
                File.Move(path, path + ".old", overwrite: true);
            }

            // Never log the ticket.
            File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine,
                new UTF8Encoding(false));
        }
        catch
        {
            // Logging is optional.
        }
    }
}
// === PART 2 OF 2: END ===

/// <summary>v3.0: who opens roblox-player: links.</summary>
public enum HandlerOwner
{
    None,
    ThisCopy,
    Roblox,
    OtherCopy,
    MissingCopy
}

/// <summary>v3.0 handler ownership validation (see BootstrapLauncher.ReadHandlerOwnership).</summary>
public sealed record HandlerOwnership(HandlerOwner Owner, string OwnerExe, string OwnerVersion)
{
    /// <summary>The owner exe with the user's path replaced by %LocalAppData% and the like.</summary>
    public string OwnerDisplay => OwnerExe.Length == 0 ? "--" : Path.Combine(ClientKinds.PortableFolder(OwnerExe), Path.GetFileName(OwnerExe));

    /// <summary>True when browser launches will not follow this copy's settings and Register This Version helps.</summary>
    public bool Warn => Owner is HandlerOwner.OtherCopy or HandlerOwner.MissingCopy;

    public bool OtherVersion => Owner == HandlerOwner.OtherCopy && OwnerVersion.Length > 0 && !string.Equals(OwnerVersion, AppBrand.Version, StringComparison.OrdinalIgnoreCase);

    /// <summary>One line for status rows.</summary>
    public string Status => Owner switch
    {
        HandlerOwner.ThisCopy => "This copy (" + AppBrand.DisplayVersion + ")",
        HandlerOwner.Roblox => "Roblox's own handler",
        HandlerOwner.OtherCopy => OtherVersion ? "Another version (v" + OwnerVersion + ")" : "Another " + AppBrand.Name + " installation",
        HandlerOwner.MissingCopy => "A removed " + AppBrand.Name + " copy",
        _ => "No handler registered"
    };

    /// <summary>Every warning that applies, one per line (empty when there is nothing to warn about).</summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            var list = new List<string>();
            if (Owner == HandlerOwner.OtherCopy)
            {
                list.Add("Another " + AppBrand.Name + " installation owns roblox-player: " + OwnerDisplay + ".");
                if (OtherVersion) list.Add("Another version owns roblox-player: v" + OwnerVersion + " (this copy is " + AppBrand.DisplayVersion + ").");
            }
            else if (Owner == HandlerOwner.MissingCopy)
            {
                list.Add("roblox-player: points to a " + AppBrand.Name + " copy that no longer exists (" + OwnerDisplay + "): Play on Roblox.com fails.");
            }

            if (Warn) list.Add("Browser launches will not follow this copy's settings (launch method, FastFlags, mods): they use the owner's.");
            return list;
        }
    }

    /// <summary>For Learn More, diagnostics and reports.</summary>
    public string Detail => Owner switch
    {
        HandlerOwner.ThisCopy => "Play on Roblox.com opens this copy and follows its launch method.",
        HandlerOwner.Roblox => "Play on Roblox.com opens Roblox directly (stock Roblox, no " + AppBrand.Name + " settings).",
        HandlerOwner.None => "No roblox-player: handler: Play on Roblox.com does nothing until Roblox or " + AppBrand.Name + " registers one.",
        _ => string.Join(" ", Warnings)
    };
}