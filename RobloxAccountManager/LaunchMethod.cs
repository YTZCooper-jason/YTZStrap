// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>v2.8: whether a launch method can start Roblox right now.</summary>
public sealed record LaunchMethodValidation(bool Ready, HealthLevel Level, string Status, string Detail);

/// <summary>v2.8: one row of the Feature Compatibility table.</summary>
public sealed record LaunchFeature(string Feature, string Enhanced, string Standard, bool KeptInStandard);

/// <summary>
/// v2.8 Launch Method Selection. "Enhanced" (the default, the behavior of every earlier version)
/// starts YTZStrap's isolated copy of the Roblox client, which carries FastFlags and mods; stock
/// Roblox is never modified. "Standard" starts Roblox's own installed client (account launches
/// with the same login ticket, browser links through Roblox's own handler), so nothing YTZStrap
/// puts into its client copy applies, while everything that works on a running Roblox process
/// (Process Tuner, Solo Game Boost, sessions, health and Gaming Performance) still does. The choice
/// is one value in strap_settings.json (backed up by Config Backup); Restore Default puts the
/// Enhanced method back.
/// </summary>
public static class LaunchMethods
{
    public const string Enhanced = "Enhanced";
    public const string Standard = "Standard";

    public static string Parse(string? value) => string.Equals(value?.Trim(), Standard, StringComparison.OrdinalIgnoreCase) ? Standard : Enhanced;

    public static bool IsStandard(string? value) => Parse(value) == Standard;

    public static string DisplayName(string? method) => IsStandard(method) ? "Standard Roblox Launch" : AppBrand.Name + " Enhanced Launch";

    public static string Summary(string? method) => IsStandard(method)
        ? "Roblox's own installed client and launch flow. " + AppBrand.Name + " logs you in and still tunes, tracks and measures the game."
        : AppBrand.Name + "'s own client copy with your FastFlags, mods and theme; stock Roblox untouched.";

    /// <summary>What changes for each feature (honest: nothing is claimed for Standard that it does not do).</summary>
    public static readonly IReadOnlyList<LaunchFeature> Compatibility = new[]
    {
        new LaunchFeature("Account launches (multi-account)", "Yes", "Yes, same login ticket", true),
        new LaunchFeature("FastFlag Engine & graphics profiles", "Yes", "No: Roblox's own settings", false),
        new LaunchFeature("Mods, sky, fonts, sounds, loading screen", "Yes", "No: stock content", false),
        new LaunchFeature("Roblox UI theme", "Yes", "No", false),
        new LaunchFeature("Process Tuner & Solo Game Boost", "Yes", "Yes", true),
        new LaunchFeature("Sessions, ping, HUD & Discord", "Yes", "Yes", true),
        new LaunchFeature("Health, Gaming Performance & Intelligence", "Yes", "Yes", true),
        new LaunchFeature("Browser (roblox.com) joins", AppBrand.Name + " bootstrapper", "Roblox's own handler", true)
    };

    /// <summary>The effect of the method in one line.</summary>
    public static string Impact(string? method) => IsStandard(method)
        ? Compatibility.Count(f => !f.KeptInStandard) + " client features are off; launches, tuning, sessions and diagnostics stay on."
        : "Full compatibility: every " + AppBrand.Name + " feature applies to the client it starts.";

    /// <summary>Whether the method can start Roblox now (file checks only; never clones or starts anything). Never throws.</summary>
    public static LaunchMethodValidation Validate(string? method)
    {
        try
        {
            string? stock = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (IsStandard(method))
            {
                return stock != null
                    ? new LaunchMethodValidation(true, HealthLevel.Good, "Ready", "Roblox's own client is installed and will be started.")
                    : new LaunchMethodValidation(false, HealthLevel.Critical, "Roblox not installed", "Install Roblox from roblox.com/download; links then go to Roblox's own installer.");
            }

            if (stock == null)
            {
                return new LaunchMethodValidation(false, HealthLevel.Critical, "Roblox not installed", "Install Roblox first: the " + AppBrand.Name + " client is copied from it.");
            }

            return IsolatedClientManager.GetCurrentIsolatedPath() != null
                ? new LaunchMethodValidation(true, HealthLevel.Good, "Ready", "The client copy matches the installed Roblox.")
                : new LaunchMethodValidation(true, HealthLevel.Warning, "Ready (prepared at launch)", "The " + AppBrand.Name + " client is copied from the newest Roblox version at the next launch.");
        }
        catch (Exception ex)
        {
            return new LaunchMethodValidation(false, HealthLevel.Warning, "Not checked", ex.Message);
        }
    }

    /// <summary>For the diagnostic package (no paths).</summary>
    public static string ToText(string? method)
    {
        LaunchMethodValidation v = Validate(method);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("LAUNCH METHOD");
        sb.AppendLine("Current: " + DisplayName(method) + (IsStandard(method) ? "" : " (default)"));
        sb.AppendLine("Validation: " + v.Status + " - " + v.Detail);
        sb.AppendLine("Impact: " + Impact(method));
        foreach (LaunchFeature f in Compatibility) sb.AppendLine("  " + f.Feature + ": Enhanced " + f.Enhanced + " | Standard " + f.Standard);
        return DiagnosticReport.Sanitize(sb.ToString());
    }
}
