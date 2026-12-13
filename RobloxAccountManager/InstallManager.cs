// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>v1.3: the choices on the first-run installer.</summary>
public sealed record InstallOptions(bool DesktopShortcut, bool StartMenuShortcut, bool RegisterProtocol, bool CopyData);

/// <summary>
/// v1.3: Bloxstrap-style per-user installer and clean uninstaller. No admin rights are needed.
///
/// Install (first run of a downloaded YTZStrap.exe):
///   %LocalAppData%\YTZStrap\YTZStrap.exe, Start Menu and Desktop shortcuts, the roblox-player:
///   handler (HKCU), and an "Apps &amp; features" entry (HKCU ...\Uninstall\YTZStrap) whose
///   Uninstall runs "YTZStrap.exe --uninstall". Accounts and settings found next to the
///   downloaded exe can be copied along (never moved, so the originals stay as a backup).
///
/// Portable: --portable, or "Run Portable" in the installer (remembered with a
///   YTZStrap.portable file next to the exe). Everything stays next to the exe as before.
///
/// Uninstall (the About page button, or Apps &amp; features):
///   1. vanilla Roblox first: v1.9 YTZStrap only modifies its own isolated client
///      (%LocalAppData%\YTZStrap\Client\), which is deleted; the stock folder is checked once more
///      and any v1.8 leftover (UI tint, skybox, modded content, ClientAppSettings.json) is restored
///      from its SHA-256-verified backup;
///   2. roblox-player: goes back to Roblox, the shortcuts and the Apps &amp; features entry are
///      removed;
///   3. the installed exe is deleted after the process exits. Accounts, settings and backups are
///      kept unless the user ticks "Also delete my accounts, settings and backups".
/// </summary>
public static class InstallManager
{
    public const string PortableArgument = "--portable";
    public const string UninstallArgument = "--uninstall";
    public const string PortableMarkerFileName = "YTZStrap.portable";

    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\YTZStrap";
    private const string ShortcutFileName = "YTZStrap.lnk";

    /// <summary>Files and folders next to the exe that hold the user's data (StorageManager and StrapData).</summary>
    private static readonly string[] DataFiles = { "accounts.json", "games.json", "settings.json", "players.json", "stats.json" };
    private static readonly string[] DataFolders = { FlagWatchdogEngine.StrapDataFolderName, StorageManager.DailyBackupFolderName };

    public static string InstallFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppBrand.Name);

    public static string InstalledExePath => Path.Combine(InstallFolder, AppBrand.ExeName);

    public static string CurrentExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string CurrentFolder => Path.GetDirectoryName(CurrentExePath) ?? AppContext.BaseDirectory;

    internal static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);

    internal static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutFileName);

    /// <summary>True when this process is %LocalAppData%\YTZStrap\YTZStrap.exe.</summary>
    public static bool IsRunningInstalled => SamePath(CurrentExePath, InstalledExePath);

    public static bool IsInstalledCopyPresent => File.Exists(InstalledExePath);

    /// <summary>v3.0 Change Ledger: whether the Apps & features entry exists. Never throws.</summary>
    internal static bool HasAppsEntry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsPortableMarked => File.Exists(Path.Combine(CurrentFolder, PortableMarkerFileName));

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool HasArg(string[] args, string name) =>
        args.Any(a => string.Equals(a.Trim(), name, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals("--" + a.Trim().TrimStart('-', '/'), name, StringComparison.OrdinalIgnoreCase));

    private static int IntArg(string[] args, string prefix)
    {
        foreach (string arg in args)
        {
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(arg[prefix.Length..], out int value))
            {
                return value;
            }
        }

        return 0;
    }

    // =====================================================================
    // Program.Main entry points
    // =====================================================================

    /// <summary>
    /// --uninstall [--confirmed] [--delete-data] [--wait-pid=N]: runs the uninstaller instead of
    /// the app. Returns true (with the exit code) when it handled the start.
    /// </summary>
    public static bool TryRunUninstallCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!HasArg(args, UninstallArgument)) return false;

        int waitPid = IntArg(args, "--wait-pid=");
        if (waitPid > 0 && waitPid != Environment.ProcessId)
        {
            try
            {
                using Process parent = Process.GetProcessById(waitPid);
                parent.WaitForExit(30000);
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }

        bool confirmed = HasArg(args, "--confirmed");
        bool deleteData = HasArg(args, "--delete-data");

        if (!confirmed)
        {
            bool? answer = UninstallDialog.Ask(null);
            if (answer == null) return true;
            deleteData = answer.Value;
        }

        exitCode = RunUninstall(deleteData) ? 0 : 1;
        return true;
    }

    /// <summary>
    /// First run of a copy that is neither the installed one nor portable: shows the installer.
    /// Returns true when the app must exit now (installed and the installed copy was started, or
    /// cancelled); false to keep starting this copy (portable, already installed, or skipped).
    /// </summary>
    public static bool RunFirstRunInstallerIfNeeded(string[] args)
    {
        if (IsRunningInstalled) return false;

        if (HasArg(args, PortableArgument)) return false;
        if (IsPortableMarked) return false;
        if (Debugger.IsAttached) return false; // F5 from Visual Studio runs in place.

        InstallerDialog.Outcome outcome = InstallerDialog.Run(HasDataIn(CurrentFolder));

        switch (outcome)
        {
            case InstallerDialog.Outcome.Installed:
            case InstallerDialog.Outcome.InstalledNotLaunched:
                return true; // The installed copy is starting, or the user chose Close.

            case InstallerDialog.Outcome.Portable:
                try
                {
                    File.WriteAllText(Path.Combine(CurrentFolder, PortableMarkerFileName),
                        "This file keeps " + AppBrand.Name + " in portable mode: it runs from this folder and keeps its data here." + Environment.NewLine +
                        "Delete it to see the installer again." + Environment.NewLine, new UTF8Encoding(false));
                }
                catch
                {
                    // Read-only folder: asked again next time, which is harmless.
                }

                return false;

            default:
                return true; // Cancelled: do not start.
        }
    }

    // =====================================================================
    // Install
    // =====================================================================

    public static bool CurrentFolderHasData => HasDataIn(CurrentFolder);

    private static bool HasDataIn(string folder)
    {
        try
        {
            if (SamePath(folder, InstallFolder)) return false;
            return DataFiles.Any(f => File.Exists(Path.Combine(folder, f))) ||
                   Directory.Exists(Path.Combine(folder, FlagWatchdogEngine.StrapDataFolderName));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Other running YTZStrap processes started from path (or from anywhere when path is null).</summary>
    private static List<Process> OtherYtzStrapProcesses(string? path)
    {
        var found = new List<Process>();
        string name = Path.GetFileNameWithoutExtension(AppBrand.ExeName);

        foreach (Process process in Process.GetProcessesByName(name))
        {
            if (process.Id == Environment.ProcessId)
            {
                process.Dispose();
                continue;
            }

            bool match = path == null;
            if (!match)
            {
                try
                {
                    match = process.MainModule?.FileName is string file && SamePath(file, path!);
                }
                catch
                {
                    match = true; // Cannot tell (another bitness or elevated): assume it is.
                }
            }

            if (match) found.Add(process);
            else process.Dispose();
        }

        return found;
    }

    /// <summary>Closes the given processes (window close first, then kill). False when one is still running.</summary>
    private static bool CloseProcesses(List<Process> processes)
    {
        bool allGone = true;

        foreach (Process process in processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(5000))
                    {
                        process.Kill(entireProcessTree: false);
                        process.WaitForExit(5000);
                    }
                }

                allGone &= process.HasExited;
            }
            catch
            {
                allGone = false;
            }
            finally
            {
                process.Dispose();
            }
        }

        return allGone;
    }

    /// <summary>v1.5: the installer's four visible steps (InstallerDialog shows them with InstallProgress).</summary>
    public static string[] InstallStepNames => new[]
    {
        "1. Creating %LocalAppData%\\" + AppBrand.Name + " folder",
        "2. Installing " + AppBrand.WindowTitle,
        "3. Registering roblox-player: protocol handler",
        "4. Creating Start Menu & Desktop shortcuts"
    };

    /// <summary>v1.5: one installer step (0-3), what it is doing, and the overall fraction (0..1).</summary>
    public readonly record struct InstallProgress(int Step, string Detail, double Fraction);

    /// <summary>
    /// Copies this exe into the install folder and sets everything up, in the four steps of
    /// InstallStepNames. Runs off the UI thread. minStepMs keeps each step on screen long
    /// enough to read (the work itself is real; a step that takes longer is never padded).
    /// </summary>
    public static bool Install(InstallOptions options, IProgress<InstallProgress>? progress, out string message, int minStepMs = 0)
    {
        var notes = new List<string>();
        var clock = Stopwatch.StartNew();

        void Report(int step, string detail, double within)
        {
            progress?.Report(new InstallProgress(step, detail, Math.Clamp((step + Math.Clamp(within, 0, 1)) / 4.0, 0, 1)));
        }

        void Pace()
        {
            int left = minStepMs - (int)clock.ElapsedMilliseconds;
            if (left > 0) Thread.Sleep(left);
            clock.Restart();
        }

        List<Process> running = IsRunningInstalled ? new List<Process>() : OtherYtzStrapProcesses(InstalledExePath);
        if (running.Count > 0)
        {
            running.ForEach(p => p.Dispose());
            message = "The installed " + AppBrand.Name + " is running. Close it (also from the tray) and try again.";
            return false;
        }

        try
        {
            // 1. The folder.
            Report(0, "Creating " + InstallFolder, 0);
            bool existed = Directory.Exists(InstallFolder);
            Directory.CreateDirectory(InstallFolder);
            notes.Add((existed ? "Using " : "Created ") + InstallFolder);
            Report(0, InstallFolder + (existed ? " already exists" : " created"), 1);
            Pace();

            // 2. The exe (a running installed copy keeps working: it is renamed, not overwritten),
            //    then accounts, settings, FastFlag profiles, Mods and the vanilla backups.
            Report(1, "Copying " + AppBrand.ExeName, 0);
            if (!IsRunningInstalled)
            {
                string temp = InstalledExePath + ".download";
                CopyWithProgress(CurrentExePath, temp, f => Report(1, "Copying " + AppBrand.ExeName + "  ·  " + (int)(f * 100) + "%", f * 0.85));

                // v2.2: rename the previous binary aside, put the new one in place, then delete the
                // old one at once (a brief retry covers a scanner still holding it; whatever is left
                // goes at the new version's first start).
                string old = InstalledExePath + ".old";
                if (File.Exists(InstalledExePath))
                {
                    UpdateManager.DeleteWithRetry(old);
                    File.Move(InstalledExePath, old, overwrite: true);
                }

                try
                {
                    File.Move(temp, InstalledExePath);
                }
                catch
                {
                    // Put the previous version back so the install folder is never left without an exe.
                    if (!File.Exists(InstalledExePath) && File.Exists(old)) File.Move(old, InstalledExePath);
                    throw;
                }

                UpdateManager.DeleteWithRetry(old);
                notes.Add(AppBrand.WindowTitle + " installed as " + InstalledExePath);

                int removed = UpdateManager.DeleteOlderInstallersInDownloads();
                if (removed > 0) notes.Add(removed + " older " + AppBrand.Name + " installer" + (removed == 1 ? "" : "s") + " removed from Downloads");
            }

            if (options.CopyData && HasDataIn(CurrentFolder))
            {
                Report(1, "Copying your accounts and settings", 0.9);
                int copied = CopyData(CurrentFolder, InstallFolder);
                notes.Add(copied + " data file(s) copied (the originals are kept)");
            }

            Report(1, AppBrand.ExeName + " installed", 1);
            Pace();

            // 3. roblox-player: and the installed copy's own settings, so its Appearance page
            //    shows the choice and it is re-applied when Roblox takes the link back.
            if (options.RegisterProtocol)
            {
                Report(2, "Writing HKCU\\Software\\Classes\\roblox-player", 0.3);
                string dataFolder = Path.Combine(InstallFolder, FlagWatchdogEngine.StrapDataFolderName);
                string settingsPath = Path.Combine(dataFolder, StrapSettings.FileName);
                StrapSettings settings = StrapSettings.Load(settingsPath);
                settings.Phase2Bootstrapper = true;
                settings.Save(settingsPath);

                notes.Add(BootstrapLauncher.RegisterProtocol(InstalledExePath, out string protocol)
                    ? "roblox-player: opens " + AppBrand.Name + " (Play on Roblox.com)"
                    : protocol);
                Report(2, "roblox-player: registered", 1);
            }
            else
            {
                notes.Add("roblox-player: left to Roblox (not selected)");
                Report(2, "Skipped (not selected)", 1);
            }

            Pace();

            // 4. Shortcuts, then the Apps & features entry.
            Report(3, "Creating shortcuts", 0.2);
            if (options.StartMenuShortcut) notes.Add(CreateShortcut(StartMenuShortcutPath) ? "Start Menu shortcut created" : "Start Menu shortcut failed");
            if (options.DesktopShortcut) notes.Add(CreateShortcut(DesktopShortcutPath) ? "Desktop shortcut created" : "Desktop shortcut failed");
            Report(3, "Adding " + AppBrand.Name + " to Apps & features", 0.8);
            WriteUninstallEntry();
            notes.Add("Listed in Settings > Apps > Installed apps");
            Report(3, "Done", 1);
            Pace();

            message = string.Join("\n", notes);
            return true;
        }
        catch (Exception ex)
        {
            message = "Install failed: " + ex.Message;
            return false;
        }
    }

    private static void CopyWithProgress(string source, string target, Action<double> progress)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);

        long total = Math.Max(1, input.Length);
        long done = 0;
        byte[] buffer = new byte[1 << 20];
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            output.Write(buffer, 0, n);
            done += n;
            progress((double)done / total);
        }
    }

    /// <summary>Copies the data files and folders that are not in the target yet. Existing files are never overwritten.</summary>
    private static int CopyData(string fromFolder, string toFolder)
    {
        int copied = 0;

        foreach (string file in DataFiles)
        {
            string source = Path.Combine(fromFolder, file);
            string target = Path.Combine(toFolder, file);
            if (File.Exists(source) && !File.Exists(target))
            {
                File.Copy(source, target);
                copied++;
            }
        }

        foreach (string folder in DataFolders)
        {
            string source = Path.Combine(fromFolder, folder);
            if (!Directory.Exists(source)) continue;

            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(toFolder, folder, Path.GetRelativePath(source, file));
                if (File.Exists(target)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
                copied++;
            }
        }

        return copied;
    }

    /// <summary>
    /// Starts the installed copy (the caller exits right after). With waitForThisProcess the new
    /// copy first waits for this one to exit (the in-app Install button: this process still
    /// holds ROBLOX_singletonMutex).
    /// </summary>
    public static bool StartInstalled(bool waitForThisProcess = false)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = InstalledExePath,
                Arguments = waitForThisProcess ? UpdateManager.UpdatedFromArgument + Environment.ProcessId : string.Empty,
                WorkingDirectory = InstallFolder,
                UseShellExecute = false
            })?.Dispose();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Re-creates the Start Menu and Desktop shortcuts for this copy. Used by the About page.</summary>
    public static string RecreateShortcuts()
    {
        bool start = CreateShortcut(StartMenuShortcutPath, CurrentExePath);
        bool desk = CreateShortcut(DesktopShortcutPath, CurrentExePath);
        return start && desk ? "Start Menu and Desktop shortcuts created." : "Some shortcuts could not be created.";
    }

    private static bool CreateShortcut(string shortcutPath) => CreateShortcut(shortcutPath, InstalledExePath);

    private static bool CreateShortcut(string shortcutPath, string targetExe)
    {
        object? shell = null;
        object? link = null;

        try
        {
            Type? type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);

            shell = Activator.CreateInstance(type);
            dynamic wsh = shell!;
            link = wsh.CreateShortcut(shortcutPath);
            dynamic lnk = link!;
            lnk.TargetPath = targetExe;
            lnk.WorkingDirectory = Path.GetDirectoryName(targetExe);
            lnk.Description = AppBrand.Name + " - " + AppBrand.Tagline + ". " + AppBrand.Credit + ".";
            lnk.IconLocation = targetExe + ",0";
            lnk.Save();
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (link != null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void WriteUninstallEntry()
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath, writable: true);
        key.SetValue("DisplayName", AppBrand.Name);
        key.SetValue("DisplayVersion", AppBrand.Version);
        key.SetValue("Publisher", "YTZ / Cooper_jason");
        key.SetValue("Comments", AppBrand.Description + ". " + AppBrand.Credit + ". " + AppBrand.License + ".");
        key.SetValue("DisplayIcon", "\"" + InstalledExePath + "\",0");
        key.SetValue("InstallLocation", InstallFolder);
        key.SetValue("UninstallString", "\"" + InstalledExePath + "\" " + UninstallArgument);
        key.SetValue("QuietUninstallString", "\"" + InstalledExePath + "\" " + UninstallArgument + " --confirmed");
        if (key.GetValue("InstallDate") == null) key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

        try
        {
            long kb = new FileInfo(InstalledExePath).Length / 1024;
            key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, kb), RegistryValueKind.DWord);
        }
        catch
        {
            // Size is optional.
        }
    }

    /// <summary>The installed copy keeps its Apps &amp; features version current (start-up, after an update).</summary>
    public static void RefreshUninstallEntry()
    {
        if (!IsRunningInstalled) return;

        try
        {
            WriteUninstallEntry();
        }
        catch
        {
            // Best effort.
        }
    }

    // =====================================================================
    // Uninstall
    // =====================================================================

    /// <summary>
    /// The uninstaller (a separate process: the app itself has exited, so nothing re-applies
    /// mods or FastFlags while they are being restored). Shows its own messages.
    /// </summary>
    public static bool RunUninstall(bool deleteData)
    {
        const string title = AppBrand.Name + " uninstall";

        // 1. YTZStrap itself must not be running (it would put mods and FastFlags back).
        List<Process> others = OtherYtzStrapProcesses(null);
        if (others.Count > 0)
        {
            DialogResult close = MessageBox.Show(
                AppBrand.Name + " is still running. Close it and continue uninstalling?",
                title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);

            if (close != DialogResult.OK || !CloseProcesses(others))
            {
                if (close == DialogResult.OK)
                {
                    MessageBox.Show("Could not close the running " + AppBrand.Name + ". Close it yourself and try again.",
                        title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                others.ForEach(p => p.Dispose());
                return false;
            }
        }

        // 2. Roblox clients lock the content files that have to be restored.
        Process[] roblox = RobloxProcessIdentity.GetGameProcesses();
        if (roblox.Length > 0)
        {
            // v1.7: one clear choice, so locked files never block a clean uninstall.
            var closeButton = new TaskDialogButton("Close Roblox && Restore Vanilla Files");
            var anywayButton = new TaskDialogButton("Continue Without Closing");
            TaskDialogButton cancel = TaskDialogButton.Cancel;
            var page = new TaskDialogPage
            {
                Caption = title,
                Heading = "Roblox is open (" + roblox.Length + " client" + (roblox.Length == 1 ? "" : "s") + ") and is locking files that must be restored.",
                Text = "Close Roblox so every UI color, sky, font, crosshair, cursor, sound and texture change can go back to vanilla?\n\n" +
                       "Unsaved progress in a running game is lost.",
                Icon = TaskDialogIcon.Warning,
                Buttons = { closeButton, anywayButton, cancel },
                DefaultButton = closeButton,
                AllowCancel = true
            };

            TaskDialogButton picked = TaskDialog.ShowDialog(page);
            if (picked == closeButton)
            {
                CloseProcesses(roblox.ToList());

                // Up to 2 s more for Windows to release the files the clients had open.
                DateTime until = DateTime.UtcNow.AddSeconds(2);
                while (DateTime.UtcNow < until)
                {
                    Process[] left = RobloxProcessIdentity.GetGameProcesses();
                    bool gone = left.Length == 0;
                    foreach (Process p in left) p.Dispose();
                    if (gone) break;
                    Thread.Sleep(150);
                }

                Thread.Sleep(400);
            }
            else
            {
                foreach (Process p in roblox) p.Dispose();
                if (picked != anywayButton) return false;
            }
        }

        // 3. Vanilla Roblox first. v1.9: YTZStrap only ever modded its own isolated client, so
        // that folder is simply deleted; the stock folder is checked once more (inside StockScope)
        // so any v1.8 leftovers are put back from their verified backups too.
        Cursor.Current = Cursors.WaitCursor;
        RestoreReport report;
        using (IsolatedClientManager.StockScope())
        {
            report = RestoreVanillaRoblox(BootstrapLauncher.DataFolder);
        }

        string clientNote = IsolatedClientManager.RemoveAllClients();
        report = report with { Text = report.Text + "\n" + clientNote };
        Cursor.Current = Cursors.Default;

        if (report.Problems > 0)
        {
            DialogResult go = MessageBox.Show(
                "Some Roblox files could not be put back to vanilla:\n\n" + report.Text +
                "\n\nThe verified backups are kept in " + BootstrapLauncher.DataFolder + ".\n\n" +
                "Continue uninstalling anyway? (Choose No, close Roblox and run the uninstaller again to retry.)",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

            if (go != DialogResult.Yes) return false;

            deleteData = false; // Never delete the only copy of vanilla files that are still modded.
        }

        // 4. Protocol, shortcuts, Apps & features.
        var steps = new List<string> { report.Text };

        // v2.1: Windows Optimization settings go back to their saved originals (one UAC prompt).
        // If that does not finish, the backup is kept (never deleted with the data) for a retry.
        if (WindowsOptimizer.HasBackup(BootstrapLauncher.DataFolder))
        {
            WinOptRunResult windows = WindowsOptimizer.Restore(BootstrapLauncher.DataFolder);
            bool restored = windows.Ran && windows.Failed == 0 && !WindowsOptimizer.HasBackup(BootstrapLauncher.DataFolder);
            steps.Add(restored
                ? "Windows Optimization: " + windows.Message
                : "Windows Optimization was not restored (" + windows.Message + "). Its backup is kept in " + BootstrapLauncher.DataFolder +
                  "; reinstall " + AppBrand.Name + " and use Restore Windows Defaults.");
            if (!restored) deleteData = false;
        }

        steps.Add(BootstrapLauncher.UnregisterProtocol(out string protocol) ? "roblox-player: given back to Roblox." : protocol);

        bool installedCopy = IsRunningInstalled;
        foreach (string shortcut in new[] { DesktopShortcutPath, StartMenuShortcutPath })
        {
            try
            {
                if (File.Exists(shortcut) && (installedCopy || ShortcutPointsHere(shortcut))) File.Delete(shortcut);
            }
            catch
            {
                // Ignore.
            }
        }

        steps.Add("Shortcuts removed.");

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath);
            string? location = key?.GetValue("InstallLocation") as string;
            key?.Close();

            if (location != null && (installedCopy || SamePath(location, CurrentFolder)))
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);
                steps.Add("Removed from Apps & features.");
            }
        }
        catch
        {
            // Ignore.
        }

        // 5. Files.
        if (installedCopy)
        {
            ScheduleInstallFolderCleanup(deleteData);
            steps.Add(deleteData
                ? "YTZStrap and all its data are being deleted from " + InstallFolder + "."
                : "YTZStrap.exe is being deleted. Your accounts, settings and backups stay in " + InstallFolder + ".");
        }
        else
        {
            if (deleteData)
            {
                int removed = DeletePortableData(CurrentFolder);
                steps.Add(removed + " data item(s) deleted from " + CurrentFolder + ".");
            }

            steps.Add("This is a portable copy: delete " + Path.GetFileName(CurrentExePath) + " yourself when you no longer need it.");
        }

        MessageBox.Show(AppBrand.Name + " was uninstalled.\n\n• " + string.Join("\n• ", steps.Where(s => s.Length > 0)) +
                        "\n\nThank you for using " + AppBrand.Name + "  ·  " + AppBrand.Credit,
            title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return true;
    }

    internal sealed record RestoreReport(int Problems, string Text);

    /// <summary>
    /// Puts every Roblox file YTZStrap changed back to its verified vanilla copy, in the folder
    /// RobloxLauncher.FindRobloxPlayerBetaPath resolves (v1.9: the stock folder inside
    /// IsolatedClientManager.StockScope, used by the uninstaller and the one-time clean-up).
    /// </summary>
    internal static RestoreReport RestoreVanillaRoblox(string dataFolder)
    {
        var lines = new List<string>();
        int problems = 0;

        // v1.6: the font swapper (ModsBackup\fonts\) and the crosshair (ModsBackup\crosshair\), first:
        // the crosshair's vanilla copy may be the tint's original, so it goes back before the tint.
        foreach ((string sub, string label) in new[] { (CrosshairDesigner.BackupSub, "Crosshair"), (FontModManager.BackupSub, "Fonts") })
        {
            try
            {
                DiskSwapResult result = DiskSwapManager.RestoreFolder(dataFolder, sub, label, "uninstall");
                problems += result.Locked + (result.Success ? 0 : 1);
                lines.Add(result.Note);
            }
            catch (Exception ex)
            {
                problems++;
                lines.Add(label + ": " + ex.Message);
            }
        }

        // v1.4: the custom loading screen (its own SHA-256 verified originals). The Sound Pack
        // Studio slots are part of the Mods restore below.
        try
        {
            using var loading = new LoadingScreenManager(dataFolder);
            LoadingApplyResult result = loading.RestoreVanilla("uninstall");
            bool noRoblox = result.Note.Contains("no Roblox", StringComparison.OrdinalIgnoreCase);
            problems += result.Locked + (result.Success || noRoblox ? 0 : 1);
            lines.Add("Loading screen: " + result.Note);
        }
        catch (Exception ex)
        {
            problems++;
            lines.Add("Loading screen: " + ex.Message);
        }

        try
        {
            using var modsRef = new AssetModManager(dataFolder);
            using var theme = new ClientThemeSyncManager(dataFolder, modsRef);
            ClientThemeResult result = theme.RestoreVanilla("uninstall");
            problems += result.Failed + result.Locked;
            lines.Add("Roblox UI: " + result.Note);
        }
        catch (Exception ex)
        {
            problems++;
            lines.Add("Roblox UI: " + ex.Message);
        }

        try
        {
            using var sky = new SkyboxManager(dataFolder);
            SkyApplyResult result = sky.RestoreVanilla("uninstall");
            bool noRoblox = result.Note.Contains("no Roblox", StringComparison.OrdinalIgnoreCase);
            problems += result.Locked + (result.Success || noRoblox ? 0 : 1);
            lines.Add("Sky: " + result.Note);
        }
        catch (Exception ex)
        {
            problems++;
            lines.Add("Sky: " + ex.Message);
        }

        try
        {
            using var mods = new AssetModManager(dataFolder);
            ModApplyResult result = mods.RestoreVanilla();
            bool noRoblox = !result.Success && result.VersionHash == null;
            problems += result.Failed + result.Locked + (result.Success || noRoblox ? 0 : 1);
            lines.Add("Mods: " + result.Note);
        }
        catch (Exception ex)
        {
            problems++;
            lines.Add("Mods: " + ex.Message);
        }

        // FastFlags: YTZStrap's watchdog owns ClientAppSettings.json; remove it so Roblox runs with its defaults.
        try
        {
            string? player = RobloxLauncher.FindRobloxPlayerBetaPath();
            string? version = player == null ? null : Path.GetDirectoryName(player);
            string? flags = version == null ? null : Path.Combine(version, FlagWatchdogEngine.ClientSettingsFolderName, FlagWatchdogEngine.ClientSettingsFileName);

            if (flags != null && File.Exists(flags))
            {
                File.Delete(flags);
                lines.Add("FastFlags: ClientAppSettings.json removed.");
            }
            else
            {
                lines.Add("FastFlags: none to remove.");
            }
        }
        catch (Exception ex)
        {
            problems++;
            lines.Add("FastFlags: " + ex.Message);
        }

        return new RestoreReport(problems, string.Join("\n", lines));
    }

    private static bool ShortcutPointsHere(string shortcut)
    {
        object? shell = null;
        object? link = null;

        try
        {
            Type? type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return false;
            shell = Activator.CreateInstance(type);
            dynamic wsh = shell!;
            link = wsh.CreateShortcut(shortcut);
            dynamic lnk = link!;
            string target = lnk.TargetPath;
            return SamePath(target, CurrentExePath);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (link != null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static int DeletePortableData(string folder)
    {
        int removed = 0;

        foreach (string file in DataFiles)
        {
            try
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) continue;
                File.Delete(path);
                removed++;
            }
            catch
            {
                // Ignore.
            }
        }

        foreach (string sub in DataFolders)
        {
            try
            {
                string path = Path.Combine(folder, sub);
                if (!Directory.Exists(path)) continue;
                Directory.Delete(path, recursive: true);
                removed++;
            }
            catch
            {
                // Ignore.
            }
        }

        try
        {
            string marker = Path.Combine(folder, PortableMarkerFileName);
            if (File.Exists(marker)) File.Delete(marker);
        }
        catch
        {
            // Ignore.
        }

        return removed;
    }

    /// <summary>
    /// A running exe cannot delete itself: a hidden PowerShell waits for this process to exit,
    /// then deletes YTZStrap.exe (and, with deleteData, the whole %LocalAppData%\YTZStrap folder).
    /// </summary>
    private static void ScheduleInstallFolderCleanup(bool deleteData)
    {
        string folder = Path.GetFullPath(InstallFolder).TrimEnd('\\');

        // Safety: only ever the per-user YTZStrap folder.
        string localAppData = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)).TrimEnd('\\');
        if (!string.Equals(Path.GetDirectoryName(folder), localAppData, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(folder), AppBrand.Name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        static string Quote(string path) => "'" + path.Replace("'", "''") + "'";

        string exe = InstalledExePath;
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        script.AppendLine("Wait-Process -Id " + Environment.ProcessId + " -Timeout 60");
        script.AppendLine("Start-Sleep -Milliseconds 700");

        if (deleteData)
        {
            script.AppendLine("for ($i = 0; $i -lt 10 -and (Test-Path -LiteralPath " + Quote(folder) + "); $i++) {");
            script.AppendLine("  Remove-Item -LiteralPath " + Quote(folder) + " -Recurse -Force");
            script.AppendLine("  Start-Sleep -Milliseconds 500 }");
        }
        else
        {
            foreach (string file in new[] { exe, exe + ".old", exe + ".download" })
            {
                script.AppendLine("Remove-Item -LiteralPath " + Quote(file) + " -Force");
            }

            // v1.5: a downloaded update that was never launched.
            script.AppendLine("Remove-Item -LiteralPath " + Quote(Path.Combine(folder, "Updates")) + " -Recurse -Force");

            script.AppendLine("if (-not (Get-ChildItem -LiteralPath " + Quote(folder) + " -Force)) { Remove-Item -LiteralPath " + Quote(folder) + " -Force }");
        }

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString()));

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            })?.Dispose();
        }
        catch
        {
            // The files stay; the user can delete the folder.
        }
    }

    /// <summary>
    /// The About page's Uninstall button: hands over to "YTZStrap.exe --uninstall --confirmed"
    /// (which waits for this process to exit). The caller closes the app when this returns true.
    /// </summary>
    public static bool StartUninstaller(bool deleteData, out string message)
    {
        try
        {
            string args = UninstallArgument + " --confirmed --wait-pid=" + Environment.ProcessId + (deleteData ? " --delete-data" : string.Empty);
            Process.Start(new ProcessStartInfo
            {
                FileName = CurrentExePath,
                Arguments = args,
                WorkingDirectory = CurrentFolder,
                UseShellExecute = false
            })?.Dispose();

            message = "Uninstalling...";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not start the uninstaller: " + ex.Message;
            return false;
        }
    }

    /// <summary>For the About page: where this copy runs and how.</summary>
    public static string DescribeInstallState()
    {
        if (IsRunningInstalled) return "Installed  ·  " + InstallFolder;
        if (IsInstalledCopyPresent) return "Portable copy (an installed copy also exists)  ·  " + CurrentFolder;
        return "Portable  ·  " + CurrentFolder;
    }
}

/// <summary>
/// v1.3: the first-run installer window. v1.5: Install shows the four real steps with a
/// progress bar (InstallManager.InstallStepNames), then "Installation Complete — Would you
/// like to launch YTZStrap vX.Y now?" with [Launch YTZStrap vX.Y] and [Close].
/// </summary>
public sealed class InstallerDialog : StrapDialogBase
{
    public enum Outcome
    {
        Cancelled,

        /// <summary>Installed, and the installed copy is starting (the caller exits).</summary>
        Installed,

        /// <summary>Installed; the user chose Close instead of launching it.</summary>
        InstalledNotLaunched,
        Portable
    }

    private const int StepMinimumMs = 450;

    private readonly CheckBox _desktop;
    private readonly CheckBox _startMenu;
    private readonly CheckBox _protocol;
    private readonly CheckBox? _copyData;
    private readonly StrapButton _install;
    private readonly StrapButton _portable;
    private readonly StrapButton _cancel;
    private readonly Label _status;
    private readonly List<Control> _optionsPage = new();

    private readonly BootstrapStepList _steps;
    private readonly StrapProgressBar _bar;
    private readonly Label _stepDetail;

    private readonly StrapDoneMark _doneMark;
    private readonly Label _doneTitle;
    private readonly Label _doneSummary;
    private readonly StrapButton _launch;
    private readonly StrapButton _close;

    private readonly System.Windows.Forms.Timer _pulse = new() { Interval = 33 };
    private float _phase;
    private readonly bool _fromApp;
    private bool _busy;

    public Outcome Result { get; private set; } = Outcome.Cancelled;

    private InstallerDialog(bool hasData, bool fromApp)
        : base("Install " + AppBrand.WindowTitle, new Size(560, hasData ? 452 : 420))
    {
        _fromApp = fromApp;
        ShowInTaskbar = !fromApp;
        StartPosition = fromApp ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;

        Controls.Add(new StrapLogo { Location = new Point(20, 18), Size = new Size(56, 56) });
        AddLabel("Install " + AppBrand.WindowTitle, 92, 20, 448, 26, font: StrapFonts.PageTitle);
        Label credit = AddLabel(AppBrand.Credit + "  ·  free software under " + AppBrand.License, 92, 50, 448, 20, font: StrapFonts.Small);
        credit.ForeColor = StrapPalette.Accent;

        // ---- Options ----
        _optionsPage.Add(AddLabel("Installs for your Windows user only (no admin needed):", 20, 92, 520, 20));
        _optionsPage.Add(AddLabel(InstallManager.InstalledExePath, 20, 114, 520, 20, muted: true, StrapFonts.Small));

        int y = 146;
        _startMenu = AddCheck("Add a Start Menu shortcut", y);
        _desktop = AddCheck("Add a Desktop shortcut", y + 28);
        _protocol = AddCheck("Open Roblox.com Play links with " + AppBrand.Name + " (roblox-player:)", y + 56);
        y += 84;

        if (hasData)
        {
            _copyData = AddCheck("Copy my accounts and settings from this folder", y);
            y += 28;
        }

        string note = InstallManager.IsInstalledCopyPresent
            ? "An installed copy already exists: it is replaced by this one, and its accounts and settings are kept."
            : fromApp
                ? "This portable copy is left as it is. You can launch the installed copy when the install is done."
                : "\"Run Portable\" keeps " + AppBrand.Name + " and its data in this folder instead (or start it with --portable).";
        _optionsPage.Add(AddLabel(note, 20, y + 8, 520, 36, muted: true, StrapFonts.Small));

        _status = AddLabel(string.Empty, 20, y + 48, 520, 36, font: StrapFonts.Small);
        _status.UseMnemonic = false;

        // ---- Progress (hidden until Install) ----
        _steps = new BootstrapStepList { Location = new Point(20, 98), Size = new Size(520, 132), Visible = false };
        _steps.SetSteps(InstallManager.InstallStepNames);
        Controls.Add(_steps);
        _bar = new StrapProgressBar { Location = new Point(20, 246), Size = new Size(520, 10), Visible = false };
        Controls.Add(_bar);
        _stepDetail = AddLabel(string.Empty, 20, 264, 520, 40, muted: true, StrapFonts.Small);
        _stepDetail.UseMnemonic = false;
        _stepDetail.Visible = false;

        // ---- Complete (hidden until done) ----
        _doneMark = new StrapDoneMark { Location = new Point(20, 98), Size = new Size(40, 40), Visible = false };
        Controls.Add(_doneMark);
        _doneTitle = AddLabel("Installation Complete — Would you like to launch " + AppBrand.WindowTitle + " now?", 72, 94, 468, 54, font: StrapFonts.PageTitle);
        _doneTitle.UseMnemonic = false;
        _doneTitle.Visible = false;
        _doneSummary = AddLabel(string.Empty, 20, 160, 520, 150, muted: true, StrapFonts.Small);
        _doneSummary.UseMnemonic = false;
        _doneSummary.Visible = false;

        int buttons = ClientSize.Height - 54;
        _install = AddButton("Install", 20, buttons, 140);
        _portable = AddButton("Run Portable", 170, buttons, 140, StrapButton.ButtonKind.Secondary);
        _cancel = AddButton("Cancel", 420, buttons, 120, StrapButton.ButtonKind.Secondary);
        _launch = AddButton("Launch " + AppBrand.WindowTitle, 20, buttons, 220);
        _close = AddButton("Close", 420, buttons, 120, StrapButton.ButtonKind.Secondary);
        _launch.Visible = _close.Visible = false;
        _portable.Visible = !fromApp;

        _install.Click += async (_, _) => await InstallAsync();
        _portable.Click += (_, _) => Finish(Outcome.Portable);
        _cancel.Click += (_, _) => Finish(Outcome.Cancelled);
        _launch.Click += (_, _) => LaunchInstalled();
        _close.Click += (_, _) => Finish(Outcome.InstalledNotLaunched);

        _pulse.Tick += (_, _) =>
        {
            _phase = (_phase + 0.04f) % 1f;
            _steps.Pulse = 0.5f + 0.5f * (float)Math.Sin(_phase * Math.PI * 2);
        };

        FormClosing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
            else if (Result == Outcome.Cancelled && _launch.Visible) Result = Outcome.InstalledNotLaunched;
        };

        AcceptButton = null;
    }

    private CheckBox AddCheck(string text, int y)
    {
        var check = new CheckBox
        {
            Text = text,
            Checked = true,
            Location = new Point(20, y),
            Size = new Size(520, 24),
            ForeColor = StrapPalette.Text,
            BackColor = Color.Transparent,
            Font = StrapFonts.Body,
            AutoEllipsis = true
        };
        Controls.Add(check);
        _optionsPage.Add(check);
        return check;
    }

    private void Finish(Outcome outcome)
    {
        if (_busy) return;
        Result = outcome;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowProgressPage()
    {
        foreach (Control control in _optionsPage) control.Visible = false;
        _status.Visible = false;
        _install.Visible = _portable.Visible = _cancel.Visible = false;
        _steps.Visible = _bar.Visible = _stepDetail.Visible = true;
        _pulse.Start();
    }

    private void ShowCompletePage(string summary)
    {
        _pulse.Stop();
        _steps.Visible = _bar.Visible = _stepDetail.Visible = false;
        _doneMark.Visible = _doneTitle.Visible = _doneSummary.Visible = true;
        _doneSummary.Text = "•  " + summary.Replace("\n", "\n•  ");
        _launch.Visible = _close.Visible = true;
        _launch.Focus();
    }

    private async Task InstallAsync()
    {
        if (_busy) return;

        _busy = true;
        ShowProgressPage();
        _steps.SetActive(0);
        _bar.Target = 0;
        _stepDetail.ForeColor = StrapPalette.Muted;

        var options = new InstallOptions(_desktop.Checked, _startMenu.Checked, _protocol.Checked, _copyData?.Checked ?? false);
        var progress = new Progress<InstallManager.InstallProgress>(p =>
        {
            if (IsDisposed) return;
            _steps.SetActive(p.Step);
            _bar.Target = (float)p.Fraction;
            _stepDetail.Text = p.Detail;
        });

        (bool ok, string message) = await Task.Run(() =>
        {
            bool done = InstallManager.Install(options, progress, out string text, StepMinimumMs);
            return (done, text);
        });

        _busy = false;
        if (IsDisposed) return;

        if (ok)
        {
            _steps.CompleteAll();
            _bar.Target = 1f;
            ShowCompletePage(message);
            return;
        }

        // Back to the options with the reason.
        _steps.FailActive();
        _pulse.Stop();
        _stepDetail.ForeColor = StrapPalette.Coral;
        _stepDetail.Text = message;
        _install.Text = "Try Again";
        _install.Visible = _cancel.Visible = true; // Install runs InstallAsync again.
    }

    private void LaunchInstalled()
    {
        if (InstallManager.StartInstalled(_fromApp))
        {
            Finish(Outcome.Installed);
            return;
        }

        _doneSummary.ForeColor = StrapPalette.Coral;
        _doneSummary.Text = "Installed, but " + InstallManager.InstalledExePath + " could not be started. Start it from the Start Menu.";
        _launch.Enabled = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _pulse.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// Shows the installer. owner = null: the first-run installer (before the app starts).
    /// With an owner (the About page's Install button) "Run Portable" is hidden, and the
    /// installed copy waits for this process to exit: the caller closes the app on Installed.
    /// </summary>
    public static Outcome Run(bool hasData, IWin32Window? owner = null)
    {
        using var dialog = new InstallerDialog(hasData, owner != null);
        dialog.ShowDialog(owner);
        return dialog.Result;
    }

    // ---- Layout audit hooks (screenshots of each screen without installing anything) ----

    internal static InstallerDialog CreateForAudit(bool hasData) => new(hasData, fromApp: false);

    internal void DemoProgress(int step, string detail, float fraction)
    {
        ShowProgressPage();
        _steps.SetActive(step);
        _bar.Target = fraction;
        _stepDetail.Text = detail;
    }

    internal void DemoComplete()
    {
        _steps.CompleteAll();
        ShowCompletePage(
            "Created " + InstallManager.InstallFolder + "\n" +
            AppBrand.WindowTitle + " installed as " + InstallManager.InstalledExePath + "\n" +
            "roblox-player: opens " + AppBrand.Name + " (Play on Roblox.com)\n" +
            "Start Menu shortcut created\nDesktop shortcut created\nListed in Settings > Apps > Installed apps");
    }
}

/// <summary>v1.3: "Uninstall YTZStrap?" confirmation. Returns null when cancelled, else whether to delete data.</summary>
public sealed class UninstallDialog : StrapDialogBase
{
    private readonly CheckBox _deleteData;

    private UninstallDialog()
        : base("Uninstall " + AppBrand.Name, new Size(520, 300))
    {
        AddLabel("Uninstall " + AppBrand.Name + "?", 20, 18, 480, 26, font: StrapFonts.PageTitle);
        AddLabel(
            "First, Roblox is put back to vanilla: modded textures, sounds, the skybox and the Roblox UI tint are restored " +
            "from their verified backups, and the FastFlags file is removed. Then the roblox-player: link goes back to " +
            "Roblox and the shortcuts and the Apps && features entry are removed.",
            20, 54, 480, 90, muted: true);

        _deleteData = new CheckBox
        {
            Text = "Also delete my accounts, settings and backups",
            Location = new Point(20, 154),
            Size = new Size(480, 24),
            ForeColor = StrapPalette.Text,
            BackColor = Color.Transparent,
            Font = StrapFonts.Body
        };
        Controls.Add(_deleteData);
        AddLabel("Leave it off to keep them for a later reinstall. Saved accounts cannot be recovered once deleted.",
            40, 180, 460, 36, muted: true, StrapFonts.Small);

        StrapButton uninstall = AddButton("Uninstall", 20, 246, 140, StrapButton.ButtonKind.Danger);
        StrapButton cancel = AddButton("Cancel", 380, 246, 120, StrapButton.ButtonKind.Secondary);
        uninstall.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
    }

    public static bool? Ask(IWin32Window? owner)
    {
        using var dialog = new UninstallDialog();
        if (owner == null)
        {
            dialog.StartPosition = FormStartPosition.CenterScreen;
            dialog.ShowInTaskbar = true;
        }

        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._deleteData.Checked : null;
    }
}
