// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

/// <summary>v2.8: whether a launch method can start Roblox right now.</summary>
public sealed record LaunchMethodValidation(bool Ready, HealthLevel Level, string Status, string Detail);

/// <summary>v2.9: how fully a launch method supports a feature (the matrix colors).</summary>
public enum FeatureSupport
{
    Full,
    Partial,
    None
}

/// <summary>v2.9: one row of the Launch Compatibility Matrix (one text per method).</summary>
public sealed record LaunchFeature(
    string Feature,
    string Enhanced,
    string PlayerBeta,
    string Standard,
    FeatureSupport EnhancedSupport,
    FeatureSupport PlayerBetaSupport,
    FeatureSupport StandardSupport)
{
    public string For(string? method) => LaunchMethods.Parse(method) switch
    {
        LaunchMethods.PlayerBeta => PlayerBeta,
        LaunchMethods.Standard => Standard,
        _ => Enhanced
    };

    public FeatureSupport SupportFor(string? method) => LaunchMethods.Parse(method) switch
    {
        LaunchMethods.PlayerBeta => PlayerBetaSupport,
        LaunchMethods.Standard => StandardSupport,
        _ => EnhancedSupport
    };
}

/// <summary>v2.9: one launch validation check, with the repair when it is not Good.</summary>
public sealed record LaunchCheck(string Name, HealthLevel Level, string Result, string Repair);

/// <summary>v2.9: every validation check of a method and the one-line summary (the v2.8 validation).</summary>
public sealed record LaunchValidationReport(string Method, LaunchMethodValidation Summary, IReadOnlyList<LaunchCheck> Checks)
{
    public IReadOnlyList<LaunchCheck> Repairs => Checks.Where(c => c.Level is HealthLevel.Warning or HealthLevel.Critical && c.Repair.Length > 0).ToList();
}

/// <summary>v2.9 Compatibility Fallback: the method recommended for this PC, the current one and why.</summary>
public sealed record LaunchRecommendation(string Recommended, string Current, string Reason, string Detail)
{
    public bool Differs => Recommended != Current;
}

/// <summary>
/// v2.8 / v2.9 Launch Method Selection, three ways to start Roblox:
/// <list type="bullet">
/// <item>Enhanced (the default, the behavior of every earlier version): YTZStrap's isolated copy
/// of the Roblox client, which carries FastFlags and mods; stock Roblox is never modified.</item>
/// <item>PlayerBeta (v2.9; the v2.8 "Standard" did exactly this): the stock RobloxPlayerBeta.exe,
/// started directly with the same login ticket, for maximum compatibility with tools that look for
/// RobloxPlayerBeta.exe in Roblox's own folder.</item>
/// <item>Standard (v2.9): Roblox's own launcher workflow: the same ticket as a roblox-player: link,
/// handed to Roblox's registered handler / RobloxPlayerLauncher.exe.</item>
/// </list>
/// Everything that works on a running Roblox process (Process Tuner, Solo Game Boost, sessions,
/// health, Gaming Performance) works with all three. The choice is one value in
/// strap_settings.json (backed up by Config Backup); a v2.8 "Standard" migrates to PlayerBeta, the
/// identical behavior, and a value an older version cannot read falls back to its Enhanced default.
/// </summary>
public static class LaunchMethods
{
    public const string Enhanced = "Enhanced";
    public const string PlayerBeta = "PlayerBeta";
    public const string Standard = "StandardLauncher";

    /// <summary>The v2.8 value for "start the stock RobloxPlayerBeta.exe directly" (now PlayerBeta).</summary>
    public const string LegacyStandard = "Standard";

    /// <summary>In the order the page shows them.</summary>
    public static readonly IReadOnlyList<string> All = new[] { Enhanced, PlayerBeta, Standard };

    public static string Parse(string? value)
    {
        string v = value?.Trim() ?? string.Empty;
        if (string.Equals(v, PlayerBeta, StringComparison.OrdinalIgnoreCase) || string.Equals(v, LegacyStandard, StringComparison.OrdinalIgnoreCase)) return PlayerBeta;
        if (string.Equals(v, Standard, StringComparison.OrdinalIgnoreCase)) return Standard;
        return Enhanced;
    }

    /// <summary>v2.9: a v2.8 settings value that Parse migrates (kept for the migration note).</summary>
    public static bool IsLegacyValue(string? value) => string.Equals(value?.Trim(), LegacyStandard, StringComparison.OrdinalIgnoreCase);

    public static bool IsStandard(string? value) => Parse(value) == Standard;

    public static bool IsPlayerBeta(string? value) => Parse(value) == PlayerBeta;

    public static bool IsEnhanced(string? value) => Parse(value) == Enhanced;

    /// <summary>Whether the method starts Roblox's own (stock) client: PlayerBeta and Standard.</summary>
    public static bool UsesStockClient(string? value) => Parse(value) != Enhanced;

    public static int IndexOf(string? method) => Math.Max(0, All.ToList().IndexOf(Parse(method)));

    public static string DisplayName(string? method) => Parse(method) switch
    {
        PlayerBeta => "RobloxPlayerBeta Launch",
        Standard => "Standard Roblox Launch",
        _ => AppBrand.Name + " Enhanced Launch"
    };

    /// <summary>The segmented-choice label (the recommended method says so).</summary>
    public static string ChoiceName(string method) => IsEnhanced(method) ? DisplayName(method) + " (Recommended)" : DisplayName(method);

    public static string Summary(string? method) => Parse(method) switch
    {
        PlayerBeta => "Maximum third-party compatibility · closest to normal Roblox.",
        Standard => "Official Roblox launcher experience: Roblox picks the client.",
        _ => "Full " + AppBrand.Name + " experience: client copy, FastFlags, mods, theme."
    };

    // ---- v3.0 RobloxPlayerBeta Launch Mode ----

    /// <summary>v3.0: StrapSettings.PlayerBetaLaunchMode values.</summary>
    public const string ModeCompatibility = "Compatibility";
    public const string ModeTuning = "CompatibilityTuning";

    public static readonly IReadOnlyList<string> PlayerBetaModes = new[] { ModeCompatibility, ModeTuning };

    /// <summary>Compatibility Mode is the default; anything unknown reads as it.</summary>
    public static bool IsTuningMode(string? value) => string.Equals(value?.Trim(), ModeTuning, StringComparison.OrdinalIgnoreCase);

    public static string ModeChoiceName(string mode) => IsTuningMode(mode) ? "Compatibility + Tuning" : "Compatibility Mode (Default)";

    public static string ModeSummary(bool tuning) => tuning
        ? "Keeps Process Tuner, Solo Game Boost and Eco-Purge. Still no branding or Fullscreen edit; stock Roblox identity."
        : "No branding, Fullscreen edit, tuning, memory trim, timer or affinity changes: Roblox runs as it started.";

    /// <summary>v3.0 Launch History: how YTZStrap treated a client started by the method.</summary>
    public static string ModeName(string? method, bool playerBetaTuning) => Parse(method) switch
    {
        PlayerBeta => playerBetaTuning ? "Compatibility + Tuning" : "Compatibility Mode",
        Standard => "Official Roblox launcher",
        _ => "Full " + AppBrand.Name + " experience"
    };

    /// <summary>v3.0: exactly what differs from a normal Roblox start, one line per item (Launch Method page, Learn More, history).</summary>
    public static IReadOnlyList<string> Differences(string? method, bool playerBetaTuning) => Parse(method) switch
    {
        PlayerBeta => playerBetaTuning
            ? new[]
            {
                "Client: the stock RobloxPlayerBeta.exe in Roblox's own folder, with stock content",
                "Window: Roblox's own title and icon (never renamed)",
                "Roblox settings file: untouched (no Fullscreen edit)",
                "Tuning: Process Tuner, Solo Game Boost, Eco-Purge and Auto-Mute apply as usual"
            }
            : new[]
            {
                "Client: the stock RobloxPlayerBeta.exe in Roblox's own folder, with stock content",
                "Window: Roblox's own title and icon, never moved, minimized or muted",
                "Roblox settings file: untouched (no Fullscreen edit)",
                "Process: no priority, affinity, EcoQoS, timer or memory-trim changes"
            },
        Standard => new[]
        {
            "Client: whatever Roblox's own launcher starts (stock content)",
            "Window: named " + AppBrand.Name + " like Enhanced (Appearance setting)",
            "Roblox settings file: Fullscreen set to off before account launches",
            "Tuning: Process Tuner, Solo Game Boost, Eco-Purge and Auto-Mute apply"
        },
        _ => new[]
        {
            "Client: " + AppBrand.Name + "'s own copy, with your FastFlags, mods and theme",
            "Window: named " + AppBrand.Name + " with the YTZ icon (Appearance setting)",
            "Roblox settings file: Fullscreen set to off before account launches",
            "Tuning: Process Tuner, Solo Game Boost, Eco-Purge and Auto-Mute apply"
        }
    };

    /// <summary>The Launch Compatibility Matrix (honest: nothing is claimed that a method does not do). Row 0 is the experience.</summary>
    public static readonly IReadOnlyList<LaunchFeature> Compatibility = new[]
    {
        new LaunchFeature("Experience", "Full " + AppBrand.Name + " experience", "Maximum third-party compatibility · closest to normal Roblox",
            "Official Roblox launcher experience", FeatureSupport.Full, FeatureSupport.Full, FeatureSupport.Full),
        new LaunchFeature("Multi-Alt (account launches)", "Yes", "Yes", "Yes · 2nd+ client direct", FeatureSupport.Full, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("Diagnostics, sessions & history", "Full", "Full", "Full · client found after start", FeatureSupport.Full, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("RobloxPlayerBeta Detection", "Yes · " + AppBrand.Name + " folder", "Yes · Roblox's folder", "If Roblox starts it", FeatureSupport.Full, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("Browser Links", AppBrand.Name + " bootstrapper", "Stock RobloxPlayerBeta", "Roblox's own handler", FeatureSupport.Full, FeatureSupport.Full, FeatureSupport.Full),
        new LaunchFeature("Window title & icon", AppBrand.Name + " name & icon", "Roblox's own", AppBrand.Name + " name & icon", FeatureSupport.Partial, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("Roblox settings file", "Fullscreen off · account launches", "Untouched", "Fullscreen off · account launches", FeatureSupport.Partial, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("Process tuning & Solo Boost", "Yes", "Off · or + Tuning mode", "Yes", FeatureSupport.Full, FeatureSupport.Partial, FeatureSupport.Full),
        new LaunchFeature("Third-Party Tool Compatibility", "High · same exe name", "Maximum", "Depends on Roblox", FeatureSupport.Partial, FeatureSupport.Full, FeatureSupport.Partial),
        new LaunchFeature("FastFlags, mods & Roblox theme", "Yes", "No · stock content", "No · stock content", FeatureSupport.Full, FeatureSupport.None, FeatureSupport.None)
    };

    /// <summary>The effect of the method in one line.</summary>
    public static string Impact(string? method, bool playerBetaTuning = false) => Parse(method) switch
    {
        PlayerBeta => playerBetaTuning
            ? "Stock client and window, tuning kept (Compatibility + Tuning)."
            : "Stock client, window and settings; no tuning (Compatibility Mode).",
        Standard => "FastFlags, mods and theme are off; Roblox's launcher decides which client starts.",
        _ => "Every " + AppBrand.Name + " feature applies to the client it starts."
    };

    // =====================================================================
    // Validation
    // =====================================================================

    /// <summary>Whether the method can start Roblox now (the summary of ValidateDetailed). Never throws.</summary>
    public static LaunchMethodValidation Validate(string? method) => ValidateDetailed(method, null).Summary;

    /// <summary>
    /// v2.9 Launch Validation: the Roblox installation, the launch target, its path, browser links,
    /// third-party tools and the running clients' identity, each with a repair. File, registry and
    /// process-name reads only: nothing is cloned, started or changed. Never throws.
    /// </summary>
    public static LaunchValidationReport ValidateDetailed(string? method, IReadOnlyList<ThirdPartyTool>? tools, IReadOnlyList<RobloxProcessInfo>? clients = null,
        LaunchMethodMismatch? mismatch = null)
    {
        string m = Parse(method);
        var checks = new List<LaunchCheck>();
        try
        {
            string? stock = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();

            // 1. The Roblox installation (every method starts from it).
            LaunchCheck install = CheckInstallation(stock);
            checks.Add(install);

            // 2. The launch target of this method, and 3. its path.
            string? target;
            LaunchCheck targetCheck;
            if (m == Enhanced)
            {
                target = IsolatedClientManager.GetCurrentIsolatedPath();
                targetCheck = stock == null ? new LaunchCheck("Launch target", HealthLevel.Critical, "Missing: the client copy is made from Roblox", "Install Roblox from roblox.com/download.")
                    : target != null ? new LaunchCheck("Launch target", HealthLevel.Good, AppBrand.Name + " client ready (matches Roblox)", string.Empty)
                    : new LaunchCheck("Launch target", HealthLevel.Warning, "Prepared at the next launch", "Nothing to do: the copy is made from the newest Roblox at the next launch.");
                target ??= stock;
            }
            else if (m == PlayerBeta)
            {
                target = stock;
                targetCheck = stock != null ? new LaunchCheck("Launch target", HealthLevel.Good, "Stock " + RobloxLauncher.PlayerExeFileName + " found", string.Empty)
                    : new LaunchCheck("Launch target", HealthLevel.Critical, "Missing: " + RobloxLauncher.PlayerExeFileName + " not found", "Install Roblox from roblox.com/download.");
            }
            else
            {
                string? handler = BootstrapLauncher.FindRobloxHandlerExe();
                string? launcher = BootstrapLauncher.FindRobloxPlayerLauncherExe();
                target = handler ?? launcher ?? stock;
                targetCheck = handler != null ? new LaunchCheck("Launch target", HealthLevel.Good, "Roblox's handler: " + Path.GetFileName(handler), string.Empty)
                    : launcher != null ? new LaunchCheck("Launch target", HealthLevel.Good, "Roblox's launcher: " + RobloxLauncher.PlayerLauncherExeName, string.Empty)
                    : stock != null ? new LaunchCheck("Launch target", HealthLevel.Warning, "No Roblox launcher: " + RobloxLauncher.PlayerExeFileName + " takes the link", "Reinstall Roblox to restore its launcher, or use the RobloxPlayerBeta Launch.")
                    : new LaunchCheck("Launch target", HealthLevel.Critical, "Missing: no Roblox launcher or client", "Install Roblox from roblox.com/download.");
            }

            checks.Add(targetCheck);
            checks.Add(CheckPath(target));

            // 4. Browser links.
            checks.Add(CheckBrowserLinks(m));

            // 5. Third-party tools, 6. the running clients.
            if (tools != null) checks.Add(CheckTools(m, tools));
            if (clients != null) checks.Add(CheckClients(clients));

            // 7. v3.0 launch validation: the newest launch ran the client this method starts.
            if (mismatch != null)
            {
                checks.Add(new LaunchCheck(LaunchMethodMismatch.Title.TrimStart('⚠', ' '), HealthLevel.Warning,
                    "Expected " + mismatch.Expected + ", actual " + mismatch.Actual,
                    "Launch again: the saved method now applies from start-up. If it repeats, see Launch History for the executable and folder."));
            }

            bool ready = install.Level != HealthLevel.Critical && targetCheck.Level != HealthLevel.Critical && checks[2].Level != HealthLevel.Critical;
            HealthLevel worst = checks.Any(c => c.Level == HealthLevel.Critical) ? HealthLevel.Critical
                : checks.Any(c => c.Level == HealthLevel.Warning) ? HealthLevel.Warning : HealthLevel.Good;
            LaunchCheck? first = checks.FirstOrDefault(c => c.Level == HealthLevel.Critical) ?? checks.FirstOrDefault(c => c.Level == HealthLevel.Warning);
            string status = !ready ? (stock == null ? "Roblox not installed" : "Cannot launch")
                : worst == HealthLevel.Good ? "Ready"
                : m == Enhanced && targetCheck.Level == HealthLevel.Warning && first == targetCheck ? "Ready (prepared at launch)"
                : "Ready · " + (checks.Count(c => c.Level != HealthLevel.Good && c.Level != HealthLevel.NotApplicable)) + " note" + (checks.Count(c => c.Level != HealthLevel.Good && c.Level != HealthLevel.NotApplicable) == 1 ? "" : "s");
            string detail = first == null ? DisplayName(m) + " can start Roblox: every check passed." : first.Name + ": " + first.Result + (first.Repair.Length > 0 ? ". " + first.Repair : ".");
            return new LaunchValidationReport(m, new LaunchMethodValidation(ready, ready ? (worst == HealthLevel.Critical ? HealthLevel.Warning : worst) : HealthLevel.Critical, status, detail), checks);
        }
        catch (Exception ex)
        {
            return new LaunchValidationReport(m, new LaunchMethodValidation(false, HealthLevel.Warning, "Not checked", ex.Message), checks);
        }
    }

    private static LaunchCheck CheckInstallation(string? stock)
    {
        if (stock == null)
        {
            return new LaunchCheck("Roblox installation", HealthLevel.Critical, "Not installed", "Install Roblox from roblox.com/download.");
        }

        try
        {
            var info = new FileInfo(stock);
            Version version = ReadVersion(stock);
            // Roblox numbers its client 0.7xx.x.xxxx: only an unreadable (all-zero) version or a tiny file is broken.
            if (info.Length < 1024 * 1024 || version == new Version(0, 0, 0, 0))
            {
                return new LaunchCheck("Roblox installation", HealthLevel.Critical, "Broken: the client file is damaged or incomplete",
                    "Reinstall Roblox from roblox.com/download (Repair Wizard can clear a stuck update).");
            }

            string folder = Path.GetDirectoryName(stock) ?? string.Empty;
            bool content = Directory.Exists(Path.Combine(folder, "content"));
            return content
                ? new LaunchCheck("Roblox installation", HealthLevel.Good, "Installed · version " + version.ToString(), string.Empty)
                : new LaunchCheck("Roblox installation", HealthLevel.Warning, "Incomplete: the content folder is missing", "Start Roblox once to finish its update, or reinstall it.");
        }
        catch
        {
            return new LaunchCheck("Roblox installation", HealthLevel.Warning, "Installed (not readable)", "Close any program that locks the Roblox folder, then validate again.");
        }
    }

    private static Version ReadVersion(string exe)
    {
        try
        {
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }
        catch
        {
            return new Version(0, 0, 0, 0);
        }
    }

    /// <summary>The launch path: an existing, non-empty .exe outside temporary folders (never shown).</summary>
    private static LaunchCheck CheckPath(string? path)
    {
        if (path == null) return new LaunchCheck("Launch path", HealthLevel.Critical, "No launch path", "Install Roblox from roblox.com/download.");
        try
        {
            string full = Path.GetFullPath(path);
            string temp = Path.GetFullPath(Path.GetTempPath());
            if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return new LaunchCheck("Launch path", HealthLevel.Critical, "Invalid: not a program file", "Reinstall Roblox; " + AppBrand.Name + " then finds it again.");
            if (!File.Exists(full)) return new LaunchCheck("Launch path", HealthLevel.Critical, "Invalid: the file is gone", "Validate again after Roblox finishes updating, or reinstall it.");
            if (new FileInfo(full).Length == 0) return new LaunchCheck("Launch path", HealthLevel.Critical, "Invalid: the file is empty", "Reinstall Roblox from roblox.com/download.");
            if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return new LaunchCheck("Launch path", HealthLevel.Warning, "Unusual: inside a temporary folder", "Reinstall Roblox to its normal location.");
            return new LaunchCheck("Launch path", HealthLevel.Good, "Valid · " + (IsolatedClientManager.IsIsolatedPath(full) ? AppBrand.Name + " client folder" : "Roblox's install folder"), string.Empty);
        }
        catch
        {
            return new LaunchCheck("Launch path", HealthLevel.Critical, "Invalid path", "Reinstall Roblox from roblox.com/download.");
        }
    }

    private static LaunchCheck CheckBrowserLinks(string method)
    {
        // v3.0 handler ownership validation: another installation or version, or a removed copy.
        HandlerOwnership owner = BootstrapLauncher.ReadHandlerOwnership();
        string? roblox = BootstrapLauncher.FindRobloxHandlerExe();
        if (owner.Owner == HandlerOwner.ThisCopy)
        {
            return new LaunchCheck("Browser links", HealthLevel.Good, AppBrand.Name + " bootstrapper · follows this method", string.Empty);
        }

        if (owner.Warn)
        {
            return new LaunchCheck("Browser links", HealthLevel.Warning, owner.Status + " owns roblox-player:",
                "Browser launches will not follow this copy's settings. Use Register This Version (Launch Method page).");
        }

        if (roblox != null)
        {
            return method == Enhanced
                ? new LaunchCheck("Browser links", HealthLevel.Warning, "Roblox's own handler: links skip " + AppBrand.Name, "Turn the bootstrapper on (Appearance) so links use the Enhanced Launch.")
                : new LaunchCheck("Browser links", HealthLevel.Good, "Roblox's own handler", string.Empty);
        }

        return new LaunchCheck("Browser links", HealthLevel.Warning, "No roblox-player: handler", "Reinstall Roblox, or turn the " + AppBrand.Name + " bootstrapper on (Appearance).");
    }

    private static LaunchCheck CheckTools(string method, IReadOnlyList<ThirdPartyTool> tools)
    {
        if (tools.Count == 0) return new LaunchCheck("Third-party tools", HealthLevel.Good, "None detected", string.Empty);
        List<ThirdPartyTool> needName = tools.Where(t => t.NeedsPlayerBetaName).ToList();
        string names = string.Join(", ", tools.Select(t => t.Name).Take(3)) + (tools.Count > 3 ? " +" + (tools.Count - 3) : string.Empty);
        if (needName.Count > 0 && method == Standard)
        {
            return new LaunchCheck("Third-party tools", HealthLevel.Warning, names + " · may need " + RobloxLauncher.PlayerExeFileName,
                "Use the RobloxPlayerBeta Launch for maximum compatibility.");
        }

        return new LaunchCheck("Third-party tools", HealthLevel.Good, names + " · compatible", string.Empty);
    }

    private static LaunchCheck CheckClients(IReadOnlyList<RobloxProcessInfo> clients)
    {
        if (clients.Count == 0) return new LaunchCheck("Running clients", HealthLevel.NotApplicable, "No Roblox client running", string.Empty);
        RobloxProcessInfo? other = clients.FirstOrDefault(c => !c.IsPlayerBetaName);
        return other == null
            ? new LaunchCheck("Running clients", HealthLevel.Good, clients.Count + " as " + RobloxLauncher.PlayerExeFileName, string.Empty)
            : new LaunchCheck("Running clients", HealthLevel.Warning, other.ProcessName + ".exe (not " + RobloxLauncher.PlayerExeFileName + ")",
                "Tools that look only for " + RobloxLauncher.PlayerExeFileName + " miss it: use the RobloxPlayerBeta Launch.");
    }

    // =====================================================================
    // v2.9 Compatibility Fallback
    // =====================================================================

    /// <summary>How long an observed Standard launch counts as verified.</summary>
    public static readonly TimeSpan VerificationLifetime = TimeSpan.FromDays(30);

    public const string NeedsPlayerBetaReason = "Detected software may require RobloxPlayerBeta.exe.";
    public const string MaximumCompatibilityReason = "RobloxPlayerBeta Launch is recommended for maximum compatibility.";

    /// <summary>
    /// The method recommended for this PC. Compatibility comes first: when YTZStrap cannot verify
    /// that the Standard Roblox Launch starts RobloxPlayerBeta.exe (observed on this PC within
    /// VerificationLifetime), the RobloxPlayerBeta Launch is recommended instead.
    /// </summary>
    public static LaunchRecommendation Recommend(string? method, IReadOnlyList<ThirdPartyTool> tools, IReadOnlyList<RobloxProcessInfo> clients,
        DateTime? standardVerifiedUtc, bool enhancedReady, DateTime nowUtc)
    {
        string m = Parse(method);
        bool needName = tools.Any(t => t.NeedsPlayerBetaName);
        string toolNames = string.Join(", ", tools.Where(t => t.NeedsPlayerBetaName).Select(t => t.Name));

        if (m == Standard)
        {
            RobloxProcessInfo? otherName = clients.FirstOrDefault(c => c.Method == Standard && !c.IsPlayerBetaName);
            bool verified = clients.Any(c => c.Method == Standard && c.IsPlayerBetaName) ||
                            standardVerifiedUtc is DateTime at && nowUtc - at <= VerificationLifetime;
            if (otherName != null)
            {
                return new LaunchRecommendation(PlayerBeta, m, "Roblox's launcher started " + otherName.ProcessName + ".exe, not RobloxPlayerBeta.exe.",
                    MaximumCompatibilityReason);
            }

            if (!verified)
            {
                return new LaunchRecommendation(PlayerBeta, m,
                    needName ? NeedsPlayerBetaReason : "Standard Roblox Launch is not verified to start RobloxPlayerBeta.exe here yet.",
                    MaximumCompatibilityReason + (needName ? " Detected: " + toolNames + "." : " It is verified after a Standard launch is seen running."));
            }

            return new LaunchRecommendation(Standard, m, "Verified: Roblox's launcher starts RobloxPlayerBeta.exe on this PC.",
                "Third-party tools that look for RobloxPlayerBeta.exe see the client.");
        }

        if (m == PlayerBeta)
        {
            return needName
                ? new LaunchRecommendation(PlayerBeta, m, NeedsPlayerBetaReason + " Keep the RobloxPlayerBeta Launch.", "Detected: " + toolNames + ".")
                : new LaunchRecommendation(Enhanced, m, "No software that needs the RobloxPlayerBeta Launch was detected.",
                    "The Enhanced Launch adds FastFlags and mods and still runs as RobloxPlayerBeta.exe.");
        }

        if (!enhancedReady && RobloxLauncher.FindVanillaRobloxPlayerBetaPath() != null)
        {
            return new LaunchRecommendation(PlayerBeta, m, "The " + AppBrand.Name + " client copy cannot be prepared on this PC.", MaximumCompatibilityReason);
        }

        return new LaunchRecommendation(Enhanced, m, "Full compatibility: every feature applies; the client runs as RobloxPlayerBeta.exe.",
            needName ? "Detected " + toolNames + ": tools that look for the exe name see the " + AppBrand.Name + " client." : "No compatibility problem detected.");
    }

    /// <summary>For the diagnostic package (no paths; scrubbed).</summary>
    public static string ToText(string? method, LaunchValidationReport? report = null, LaunchRecommendation? recommendation = null,
        IReadOnlyList<RobloxProcessInfo>? clients = null, IReadOnlyList<ThirdPartyTool>? tools = null, string migrationNote = "")
    {
        report ??= ValidateDetailed(method, tools, clients);
        var sb = new StringBuilder();
        sb.AppendLine("LAUNCH METHOD");
        sb.AppendLine("Current: " + DisplayName(method) + (IsEnhanced(method) ? " (default)" : string.Empty));
        if (migrationNote.Length > 0) sb.AppendLine("Migrated: " + migrationNote);
        sb.AppendLine("Validation: " + report.Summary.Status + " - " + report.Summary.Detail);
        foreach (LaunchCheck c in report.Checks) sb.AppendLine("  [" + HealthScore.LevelTag(c.Level) + "] " + c.Name + ": " + c.Result + (c.Repair.Length > 0 && c.Level != HealthLevel.Good ? " | Repair: " + c.Repair : string.Empty));
        sb.AppendLine("Impact: " + Impact(method));
        if (recommendation != null)
        {
            sb.AppendLine();
            sb.AppendLine("RECOMMENDATION");
            sb.AppendLine("Recommended Launch Method: " + DisplayName(recommendation.Recommended));
            sb.AppendLine("Current Launch Method: " + DisplayName(recommendation.Current));
            sb.AppendLine("Reason: " + recommendation.Reason + " " + recommendation.Detail);
        }

        sb.AppendLine();
        sb.AppendLine("LAUNCH COMPATIBILITY MATRIX (Enhanced | RobloxPlayerBeta | Standard)");
        foreach (LaunchFeature f in Compatibility) sb.AppendLine("  " + f.Feature + ": " + f.Enhanced + " | " + f.PlayerBeta + " | " + f.Standard);

        sb.AppendLine();
        sb.AppendLine("DETECTED ROBLOX PROCESSES");
        if (clients == null || clients.Count == 0) sb.AppendLine("  None running.");
        else foreach (RobloxProcessInfo c in clients) sb.AppendLine("  " + c.ProcessName + ".exe · " + c.MethodText + " · " + c.Compatibility);

        sb.AppendLine("THIRD-PARTY TOOLS");
        if (tools == null || tools.Count == 0) sb.AppendLine("  None detected.");
        else foreach (ThirdPartyTool t in tools) sb.AppendLine("  " + t.Name + " (" + t.Kind + ")" + (t.NeedsPlayerBetaName ? " · looks for RobloxPlayerBeta.exe" : string.Empty));
        return DiagnosticReport.Sanitize(sb.ToString());
    }
}

// =========================================================================
// v2.9 Third-party tool detection (process names only; nothing is opened)
// =========================================================================

/// <summary>v2.9: a known third-party tool; NeedsPlayerBetaName when it finds Roblox by its exe name.</summary>
public sealed record ThirdPartyTool(string Name, string Kind, bool NeedsPlayerBetaName, IReadOnlyList<string> ProcessNames);

/// <summary>
/// v2.9: which known FPS counters, monitors, overlays, utilities and script tools run right now.
/// Reads only the process list (names): no tool is opened, read or changed. Never throws.
/// </summary>
public static class ThirdPartyTools
{
    public static readonly IReadOnlyList<ThirdPartyTool> Catalog = new[]
    {
        new ThirdPartyTool("RivaTuner (RTSS)", "FPS counter", true, new[] { "RTSS", "RTSSHooksLoader64" }),
        new ThirdPartyTool("MSI Afterburner", "Monitoring", true, new[] { "MSIAfterburner" }),
        new ThirdPartyTool("FPS Unlocker", "Utility", true, new[] { "rbxfpsunlocker" }),
        new ThirdPartyTool("AutoHotkey", "Scripts", true, new[] { "AutoHotkey", "AutoHotkey64", "AutoHotkeyU64", "AutoHotkeyU32", "AutoHotkey32" }),
        new ThirdPartyTool("OBS Studio", "Capture", true, new[] { "obs64", "obs32" }),
        new ThirdPartyTool("Discord", "Overlay", true, new[] { "Discord", "DiscordPTB", "DiscordCanary" }),
        new ThirdPartyTool("FPS Monitor", "FPS counter", true, new[] { "FPSMonitor" }),
        new ThirdPartyTool("CapFrameX", "FPS counter", false, new[] { "CapFrameX" }),
        new ThirdPartyTool("PresentMon", "FPS counter", false, new[] { "PresentMon", "PresentMon-x64", "PresentMonService" }),
        new ThirdPartyTool("NVIDIA overlay", "Overlay", false, new[] { "NVIDIA Overlay", "NVIDIA Share" }),
        new ThirdPartyTool("AMD Adrenalin overlay", "Overlay", false, new[] { "RadeonSoftware", "AMDRSServ" }),
        new ThirdPartyTool("Xbox Game Bar", "Overlay", false, new[] { "GameBar", "GameBarFTServer" }),
        new ThirdPartyTool("HWiNFO", "Monitoring", false, new[] { "HWiNFO64", "HWiNFO32" }),
        new ThirdPartyTool("Fraps", "FPS counter", false, new[] { "fraps", "fraps64" })
    };

    /// <summary>The catalog tools whose process runs now.</summary>
    public static IReadOnlyList<ThirdPartyTool> Detect()
    {
        DataAccessLog.Note("tools"); // v3.0 Data Access Viewer
        try
        {
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    running.Add(p.ProcessName);
                }
                catch
                {
                    // Exited meanwhile.
                }
                finally
                {
                    p.Dispose();
                }
            }

            return Catalog.Where(t => t.ProcessNames.Any(running.Contains)).ToList();
        }
        catch
        {
            return Array.Empty<ThirdPartyTool>();
        }
    }
}

// =========================================================================
// v2.9 Detection Compatibility: which Roblox game clients run, as which identity
// =========================================================================

/// <summary>v2.9: one running Roblox game client (the path is never kept).</summary>
public sealed record RobloxProcessInfo(int Pid, string ProcessName, string Method, string MethodText, string Compatibility, HealthLevel Level)
{
    public bool IsPlayerBetaName => string.Equals(ProcessName, ProcessHelper.RobloxProcessName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// v2.9: detects Roblox game clients by RobloxPlayerBeta.exe, by the "Roblox Game Client" file
/// description (so a renamed or future client identity is still found) and by the Microsoft Store
/// package. Reads the process list and, outside --no-background-tune / --layout-audit, each
/// candidate's image path with limited query rights (no memory access). Never throws.
/// </summary>
public static class RobloxProcessIdentity
{
    public const string GameClientDescription = "Roblox Game Client";

    /// <summary>Process names that are a Roblox game client (current and announced identities).</summary>
    public static readonly IReadOnlyList<string> GameProcessNames = new[] { ProcessHelper.RobloxProcessName, "RobloxPlayer", "RobloxGameClient" };

    /// <summary>Roblox programs that are not a game client.</summary>
    private static readonly HashSet<string> NotGame = new(StringComparer.OrdinalIgnoreCase)
    {
        "RobloxPlayerLauncher", "RobloxPlayerInstaller", "RobloxCrashHandler", "RobloxStudio", "RobloxStudioBeta", "RobloxStudioLauncherBeta", "RobloxStudioInstaller"
    };

    /// <summary>
    /// v3.0 Unified Roblox Client Identity: true when a process name is a Roblox game client
    /// (any identity in GameProcessNames). Every monitor uses this instead of comparing with
    /// "RobloxPlayerBeta" itself, so a renamed client is never silently missed.
    /// </summary>
    public static bool IsGameProcessName(string? processName) =>
        processName != null && GameProcessNames.Contains(processName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// v3.0: every running Roblox game client, by name (all GameProcessNames). The fast path every
    /// monitor uses (Process Tuner, Solo protection, Client Health, Session Tracking, Window
    /// Manager, Isolated Client Manager): it reads only the process list, like
    /// Process.GetProcessesByName did. The caller disposes the processes. Never throws.
    /// </summary>
    public static Process[] GetGameProcesses()
    {
        DataAccessLog.Note("processes"); // v3.0 Data Access Viewer
        var all = new List<Process>();
        foreach (string name in GameProcessNames)
        {
            try
            {
                all.AddRange(Process.GetProcessesByName(name));
            }
            catch
            {
                // No process list for this name.
            }
        }

        return all.ToArray();
    }

    /// <summary>v3.0: whether any Roblox game client runs (any identity). Never throws.</summary>
    public static bool AnyGameClientRunning()
    {
        Process[] processes = GetGameProcesses();
        foreach (Process p in processes) p.Dispose();
        return processes.Length > 0;
    }

    public static IReadOnlyList<RobloxProcessInfo> Detect(string? savedMethod)
    {
        var list = new List<RobloxProcessInfo>();
        if (LiveClientGuard.BackgroundTuneDisabled) return list; // automated checks open no Roblox process
        try
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string name = p.ProcessName;
                    bool known = GameProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase);
                    bool candidate = known || name.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Windows10Universal", StringComparison.OrdinalIgnoreCase);
                    if (!candidate || NotGame.Contains(name)) continue;

                    string? path = IsolatedClientManager.TryGetImagePath(p.Id);
                    if (!known && !IsGameClientImage(path)) continue;

                    list.Add(Describe(p, name, path, savedMethod));
                }
                catch
                {
                    // Exited or protected: skipped.
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // No process list.
        }

        return list.OrderBy(i => i.Pid).ToList();
    }

    private static bool IsGameClientImage(string? path)
    {
        if (path == null) return false;
        try
        {
            if (path.Contains("ROBLOXCORPORATION", StringComparison.OrdinalIgnoreCase)) return true; // Microsoft Store Roblox
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
            return string.Equals(v.FileDescription?.Trim(), GameClientDescription, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static RobloxProcessInfo Describe(Process p, string name, string? path, string? savedMethod)
    {
        string? method = RobloxLauncher.LaunchedBy(p.Id);
        bool isolated = IsolatedClientManager.IsIsolatedPath(path);
        if (method == null)
        {
            if (isolated) method = LaunchMethods.Enhanced;
            else
            {
                DateTime handOff = RobloxLauncher.LastStandardHandOffUtc;
                DateTime? started = null;
                try
                {
                    started = p.StartTime.ToUniversalTime();
                }
                catch
                {
                    // Not readable.
                }

                method = handOff != DateTime.MinValue && started is DateTime s && s >= handOff.AddSeconds(-5) ? LaunchMethods.Standard
                    : LaunchMethods.UsesStockClient(savedMethod) ? LaunchMethods.Parse(savedMethod)
                    : string.Empty;
            }
        }

        string methodText = method.Length == 0 ? "Outside " + AppBrand.Name : LaunchMethods.DisplayName(method);
        bool betaName = string.Equals(name, ProcessHelper.RobloxProcessName, StringComparison.OrdinalIgnoreCase);
        (string compat, HealthLevel level) = !betaName
            ? ("Limited · tools that look for RobloxPlayerBeta.exe miss it", HealthLevel.Warning)
            : isolated ? ("High · RobloxPlayerBeta.exe in " + AppBrand.Name + "'s folder", HealthLevel.Good)
            : ("Maximum · RobloxPlayerBeta.exe in Roblox's folder", HealthLevel.Good);
        return new RobloxProcessInfo(p.Id, name, method, methodText, compat, level);
    }
}
