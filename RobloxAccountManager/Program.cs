// === FILE START ===
// YTZStrap - Built by YTZ / Cooper_jason.
// Copyright (C) 2026 YTZ / Cooper_jason. Free software under the GNU GPL v3 (see LICENSE):
// forks and modified versions must stay open source and keep this credit intact.
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace RobloxAccountManager;

/// <summary>
/// Entry point. Creates ROBLOX_singletonMutex and holds it exclusively for the whole lifetime of
/// the application, so every Roblox client this manager launches finds the mutex already taken and
/// runs alongside the others instead of closing them. This is the ONLY place the mutex is created
/// or held (ProcessHelper.AcquireMutex only reports it as acquired).
/// If another process already owns the mutex at startup (normally a lingering RobloxPlayerBeta),
/// the user is warned and offered to close those Roblox processes and take the mutex over.
/// </summary>
internal static class Program
{
    private const string RobloxMutexName = "ROBLOX_singletonMutex";
    private const string RobloxProcessName = "RobloxPlayerBeta";

    // Pause between disposing the old handle and creating the mutex again, so Windows has
    // released the killed processes' handles.
    private const int ReacquireDelayMs = 300;

    // How long to wait for each killed RobloxPlayerBeta process to exit.
    private const int KillWaitMs = 3000;

    private static Mutex? _robloxSingletonMutex;

    // True only while this process really owns the mutex (so ReleaseMutex is safe to call).
    private static bool _ownsMutex;

    [STAThread]
    static int Main(string[] args)
    {
        // v1.8: load System.Text.Encoding.CodePages now, while the exe on disk is this version.
        // WinForms otherwise loads it lazily (RichTextBox.StreamOut at handle destruction), which
        // failed with FileNotFoundException once a self-update had replaced the single-file exe.
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        _ = System.Text.Encoding.GetEncoding(1252);
        // Before any MessageBox, so the dialog gets visual styles and the DPI settings.
        ApplicationConfiguration.Initialize();
      
        // v1.7: unhandled exceptions go to StrapData\crash.log (personal paths scrubbed) instead
        // of the raw .NET exception dialog.
        CrashLog.Install();

        // v2.2: the elevated Windows Optimization helper (started by WindowsOptimizer with UAC):
        // --win-opt-apply / --win-opt-restore "<backup.json>". Native registry and powercfg work,
        // no UI, no mutex, no single-instance check; it exits as soon as it is done.
        if (WindowsOptimizer.TryRunElevatedCommand(args, out int winOptExit))
        {
            return winOptExit;
        }

        // Phase 2: started by the roblox-player: protocol (Play on Roblox.com). This short-lived
        // bootstrapper process never touches ROBLOX_singletonMutex, so a running manager keeps it
        // and the browser client starts alongside the managed ones.
        if (BootstrapLauncher.TryGetProtocolUri(args, out string protocolUri))
        {
            return BootstrapLauncher.RunProtocolLaunch(protocolUri);
        }

        // v1.4: "--export-icon=<path>" writes the multi-size gold YTZ .ico (build tooling).
        if (AppIconWriter.TryRunExportCommand(args, out int iconExit))
        {
            return iconExit;
        }

        // v1.3: "YTZStrap.exe --uninstall" (Apps & features, or the About page's Uninstall
        // button) runs the uninstaller instead of the app. It never takes the mutex either.
        if (InstallManager.TryRunUninstallCommand(args, out int uninstallExit))
        {
            return uninstallExit;
        }

        // v1.3: started by the auto-updater: wait until the previous version has exited (and so
        // released ROBLOX_singletonMutex), then remove the YTZStrap.exe.old it left behind.
        UpdateManager.WaitForPreviousProcess(args);

        // Phase 7: --solo / --multialt pick the app mode for this start (and are remembered).
        StartupOptions.Parse(args);

        // v2.2: instant clean-up after an update or install: *.old files and leftover Updates\
        // files next to the installed exe, and older YTZStrap-v*.Installer.exe downloads.
        // Automated checks (--no-background-tune / --layout-audit) leave the Downloads folder alone.
        UpdateManager.CleanupLeftovers();
        UpdateManager.StartupSweep(includeDownloads: !StartupOptions.NoBackgroundTune);

        // v1.3: first run of a downloaded YTZStrap.exe: the Bloxstrap-style installer
        // (%LocalAppData%\YTZStrap). --portable, or "Run Portable" once, skips it. Automated
        // checks (--no-background-tune, --layout-audit) never see it.
        if (!StartupOptions.NoBackgroundTune && InstallManager.RunFirstRunInstallerIfNeeded(args))
        {
            return 0;
        }

        // v2.2: one YTZStrap window. A second start brings the running one to the front (also from
        // the tray); a running one that does not answer within 1.5 s is closed and this one starts.
        // Automated checks never look at or touch another instance.
        if (!StartupOptions.NoBackgroundTune && !SingleInstance.Claim())
        {
            return 0;
        }

        InstallManager.RefreshUninstallEntry();

        // Phase 9: --no-background-tune never offers to close running Roblox clients for the
        // mutex (an automated check must not touch them); the app runs without the mutex.
        if (!StartupOptions.NoBackgroundTune)
        {
            AcquireRobloxMutex();
        }

        try
        {
            var form = new Form1();
            SingleInstance.Attach(form);
            Application.Run(form);
        }
        finally
        {
            ReleaseRobloxMutex();
            SingleInstance.Release();
        }

        return 0;
    }

    /// <summary>
    /// Creates ROBLOX_singletonMutex with initial ownership. When it already exists:
    /// 1. A silent WaitOne(0) is tried first: if nobody owns it right now (or its owner died and
    ///    left it abandoned), this process takes it without bothering the user.
    /// 2. Otherwise the user is warned that another process owns ROBLOX_singletonMutex (new
    ///    launches would close existing clients) and asked Yes/No to close the lingering
    ///    RobloxPlayerBeta processes and re-acquire the mutex.
    /// 3. On Yes: every RobloxPlayerBeta process is killed, the first handle is disposed, ~300 ms
    ///    pass, and new Mutex(true, "ROBLOX_singletonMutex", out createdNew) is called again.
    /// The handle is kept in _robloxSingletonMutex for the whole run in every case, so the app
    /// still starts if the user says No or the mutex could not be taken.
    /// </summary>
    private static void AcquireRobloxMutex()
    {
        bool createdNew = TryCreateMutex();

        if (createdNew || TryTakeExistingOwnership())
        {
            return;
        }

        DialogResult answer = MessageBox.Show(
            "Another Roblox process already owns \"" + RobloxMutexName + "\".\n\n" +
            "While it holds it, every new Roblox launch will close the clients that are already " +
            "running, so multi-account launching will not work.\n\n" +
            "Close all running RobloxPlayerBeta processes now and re-acquire the mutex?\n\n" +
            "Yes: close every Roblox client and take the mutex (recommended).\n" +
            "No: start without it (only one Roblox client can run at a time).",
            AppBrand.Name + ": Roblox mutex in use",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button1);

        if (answer != DialogResult.Yes)
        {
            return;
        }

        int killed = KillRobloxPlayerProcesses();

        // Let go of the handle that does not own the mutex, so the kernel object can be destroyed
        // once the killed processes' handles are gone and our next call really creates it.
        _robloxSingletonMutex?.Dispose();
        _robloxSingletonMutex = null;
        _ownsMutex = false;

        Thread.Sleep(ReacquireDelayMs);

        createdNew = TryCreateMutex();

        if (createdNew || TryTakeExistingOwnership())
        {
            return;
        }

        MessageBox.Show(
            "Closed " + killed + " RobloxPlayerBeta process" + (killed == 1 ? "" : "es") +
            ", but \"" + RobloxMutexName + "\" is still owned by another process (for example " +
            "another copy of this manager or a Roblox launcher).\n\n" +
            "The manager will start, but launching more than one account may close the other " +
            "clients. Close the other program and restart the manager to fix this.",
            AppBrand.Name + ": Roblox mutex in use",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    /// <summary>
    /// new Mutex(true, "ROBLOX_singletonMutex", out createdNew). Stores the handle (owned or not)
    /// in _robloxSingletonMutex and returns createdNew. Returns false when the mutex cannot be
    /// opened at all (access denied, or a different kind of object with that name).
    /// </summary>
    private static bool TryCreateMutex()
    {
        try
        {
            _robloxSingletonMutex = new Mutex(true, RobloxMutexName, out bool createdNew);
            _ownsMutex = createdNew;
            return createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            _robloxSingletonMutex = null;
            _ownsMutex = false;
            return false;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            _robloxSingletonMutex = null;
            _ownsMutex = false;
            return false;
        }
        catch (IOException)
        {
            _robloxSingletonMutex = null;
            _ownsMutex = false;
            return false;
        }
    }

    /// <summary>
    /// The mutex exists but was not created by us: try to take ownership without waiting. That
    /// succeeds when nobody owns it right now, or when its owner exited without releasing it
    /// (AbandonedMutexException still hands ownership to this thread).
    /// </summary>
    private static bool TryTakeExistingOwnership()
    {
        Mutex? mutex = _robloxSingletonMutex;
        if (mutex == null)
        {
            return false;
        }

        try
        {
            _ownsMutex = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }
        catch (ObjectDisposedException)
        {
            _ownsMutex = false;
        }

        return _ownsMutex;
    }

    /// <summary>
    /// Kills every RobloxPlayerBeta process and waits up to 3 seconds for each one to exit.
    /// Returns how many were killed. Never throws.
    /// </summary>
    private static int KillRobloxPlayerProcesses()
    {
        int killed = 0;
        Process[] processes;

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);
        }
        catch (InvalidOperationException)
        {
            return 0;
        }

        foreach (Process process in processes)
        {
            try
            {
                if (process.HasExited)
                {
                    continue;
                }

                process.Kill(entireProcessTree: true);
                process.WaitForExit(KillWaitMs);
                killed++;
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Access denied (for example an elevated Roblox); it keeps running.
            }
            catch (NotSupportedException)
            {
                // Not a local process; nothing to do.
            }
            catch (AggregateException)
            {
                // Part of the process tree could not be killed.
            }
            finally
            {
                process.Dispose();
            }
        }

        return killed;
    }

    /// <summary>
    /// Releases and closes the mutex when the application exits. Runs on the same thread that
    /// acquired it (Main), which ReleaseMutex requires.
    /// </summary>
    private static void ReleaseRobloxMutex()
    {
        Mutex? mutex = _robloxSingletonMutex;
        if (mutex == null)
        {
            return;
        }

        try
        {
            if (_ownsMutex)
            {
                mutex.ReleaseMutex();
            }
        }
        catch (ApplicationException)
        {
            // Not owned by this thread after all; closing the handle below is enough.
        }
        catch (ObjectDisposedException)
        {
            // Already closed.
        }
        finally
        {
            _ownsMutex = false;
            mutex.Dispose();
            _robloxSingletonMutex = null;
        }
    }
}

/// <summary>
/// Phase 7: command-line options for the manager itself (not the roblox-player: bootstrapper).
/// --solo (or /solo) starts in Solo Strap mode, --multialt (--multi-alt, --multi, /multialt) in
/// Multi-Alt Manager mode. The last one given wins; anything else is ignored.
/// Phase 9: --no-background-tune turns on LiveClientGuard for this run, so the app never changes
/// a running Roblox client (for automated UI / screenshot checks).
/// </summary>
internal static class StartupOptions
{
    /// <summary>"Solo", "MultiAlt", or null when no mode flag was given.</summary>
    public static string? AppMode { get; private set; }

    /// <summary>Phase 9: --no-background-tune was given.</summary>
    public static bool NoBackgroundTune { get; private set; }

    /// <summary>
    /// v1.1: --layout-audit=&lt;folder&gt;: screenshots every page in Solo Strap and Multi-Alt
    /// Manager, checks them for overlaps, clipping and scrollbars, writes the report there and
    /// exits. Implies --no-background-tune, and the FastFlag watchdog, protocol registration and
    /// Roblox UI tint stay idle, so the run never writes anything Roblox uses.
    /// </summary>
    public static string? LayoutAuditFolder { get; private set; }

    public static void Parse(IEnumerable<string>? args)
    {
        if (args == null) return;

        foreach (string raw in args)
        {
            string arg = raw.Trim().TrimStart('-', '/').ToLowerInvariant();

            if (arg.StartsWith("layout-audit=", StringComparison.Ordinal))
            {
                string folder = raw.Trim().TrimStart('-', '/')["layout-audit=".Length..].Trim('"');
                if (folder.Length > 0)
                {
                    LayoutAuditFolder = Path.GetFullPath(folder);
                    NoBackgroundTune = true;
                    LiveClientGuard.BackgroundTuneDisabled = true;
                }

                continue;
            }

            if (arg == "solo")
            {
                AppMode = Form1.AppModeSolo;
            }
            else if (arg is "multialt" or "multi-alt" or "multi")
            {
                AppMode = Form1.AppModeMultiAlt;
            }
            else if (arg is "no-background-tune" or "nobackgroundtune")
            {
                NoBackgroundTune = true;
                LiveClientGuard.BackgroundTuneDisabled = true;
            }
        }
    }
}
// === FILE END ===