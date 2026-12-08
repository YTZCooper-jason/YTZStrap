using System.Reflection;

namespace RobloxAccountManager;

/// <summary>
/// The app brand in one place (window titles, sidebar, splash, About, Discord, tray, webhooks,
/// message boxes and branded Roblox windows all read it). v1.1: the brand is YTZStrap again
/// (Phase 10 had called it "YTZ Gold"; the Obsidian Black &amp; Gold color design stays the
/// default). Internal names (StrapData\, ModsBackup\, strap_settings.json, the exe name and the
/// roblox-player: handler) are unchanged, so existing configs and backups load as before.
/// Versions are short from v1.1 on: v1.1, v1.2, v1.3 ...
/// </summary>
public static class AppBrand
{
    public const string Name = "YTZStrap";

    /// <summary>The Phase 10 brand (kept for anything that has to recognise it, such as an
    /// older branded Roblox window title).</summary>
    public const string PreviousName = "YTZ Gold";
    public const string Credit = "Built by YTZ / Cooper_jason";
    public const string Tagline = "Roblox multi-account launcher";
    public const string Description = "Roblox multi-account launcher, FastFlag engine and bootstrapper";

    /// <summary>v1.3: the exe name (single-file publish, the installer and the updater use it).</summary>
    public const string ExeName = "YTZStrap.exe";

    // v1.3: license. YTZStrap is free software under the GNU GPL v3 with an additional term
    // (GPL-3.0 section 7(b)) that the author credit is kept. See LICENSE in the repository.
    public const string License = "GPL-3.0";
    public const string LicenseName = "GNU General Public License v3.0";
    public const string LicenseUrl = "https://www.gnu.org/licenses/gpl-3.0.html";
    public const string Copyright = "Copyright (C) 2026 YTZ / Cooper_jason";

    /// <summary>The notice shown on the About page and in the installer.</summary>
    public const string LicenseNotice =
        Copyright + ". " + Credit + ".\n\n" +
        "YTZStrap is free software: you can redistribute it and/or modify it under the terms of " +
        "the GNU General Public License as published by the Free Software Foundation, version 3 " +
        "of the License (GPL-3.0). It is distributed WITHOUT ANY WARRANTY; without even the " +
        "implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.\n\n" +
        "If you fork, modify or redistribute YTZStrap:\n" +
        "•  your version must stay open source under GPL-3.0, with its full source code available;\n" +
        "•  the credit \"" + Credit + "\" and this copyright notice must be kept intact in the " +
        "source, the LICENSE and README files, and the About page (GPL-3.0 section 7(b));\n" +
        "•  modified versions must be clearly marked as changed and must not claim to be the original.";

    /// <summary>The short version from the .csproj InformationalVersion ("1.1"), without a
    /// +commit suffix.</summary>
    public static string Version
    {
        get
        {
            Assembly assembly = typeof(AppBrand).Assembly;
            string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }

            return assembly.GetName().Version?.ToString(2) ?? "0.0"; // Never hard-coded: the .csproj version is the only source.
        }
    }

    /// <summary>"v1.1": how the version is shown everywhere in the UI.</summary>
    public static string DisplayVersion => "v" + Version;

    /// <summary>"YTZStrap v1.1" for title bars.</summary>
    public static string WindowTitle => Name + " " + DisplayVersion;
}
