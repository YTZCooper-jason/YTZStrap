// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

// =========================================================================
// v2.8 Performance Intelligence: limiter detection and FPS diagnostics.
// Extends the v2.7 Gaming Performance analysis (it runs inside GamingPerformanceAnalyzer.Analyze on
// the same samples); it has no timer, storage or monitor of its own. Every input is a Windows-side
// measurement: system and per-core CPU load, the GPU's 3D engine load (Windows performance
// counters), free memory, the display mode and the live ping. Roblox's memory is never read and
// nothing is injected into Roblox.
// =========================================================================

/// <summary>v2.8: the primary display's current mode.</summary>
public sealed record DisplayModeInfo(int Width, int Height, int RefreshHz)
{
    public string Text => Width.ToString(CultureInfo.InvariantCulture) + " × " + Height.ToString(CultureInfo.InvariantCulture) +
                          (RefreshHz > 0 ? " @ " + RefreshHz.ToString(CultureInfo.InvariantCulture) + " Hz" : string.Empty);
}

/// <summary>v2.8: what most likely limits performance right now.</summary>
public enum PerformanceLimiter
{
    Measuring,
    Balanced,
    CpuLimited,
    GpuLimited,
    MemoryLimited,
    LatencyLimited,
    EngineLimited
}

/// <summary>v2.8: the likely bottleneck, why, how sure, and what to do.</summary>
public sealed record LimiterAnalysis(
    PerformanceLimiter Limiter,
    string Cause,
    int ConfidencePercent,
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> Evidence)
{
    public static readonly LimiterAnalysis Measuring = new(PerformanceLimiter.Measuring, "Collecting CPU, GPU and memory samples…", 0,
        Array.Empty<string>(), Array.Empty<string>());

    public string Name => PerformanceIntelligence.LimiterName(Limiter);

    public string ConfidenceText => PerformanceIntelligence.ConfidenceText(ConfidencePercent);
}

/// <summary>v2.8: the FPS Diagnostics card (estimated from system measurements; YTZStrap never reads Roblox's frames).</summary>
public sealed record FpsDiagnostics(
    int Potential,
    string PotentialText,
    int Stability,
    IReadOnlyList<string> LimitingFactors,
    int SystemImpactPoints,
    string SystemImpactText,
    int ConfidencePercent,
    DisplayModeInfo? Display)
{
    public static readonly FpsDiagnostics Measuring = new(0, "Measuring…", 0, Array.Empty<string>(), 0, "Measuring…", 0, null);
}

/// <summary>v2.8: one Performance Intelligence result (part of a GamingReport).</summary>
public sealed record PerformanceInsight(
    LimiterAnalysis Limiter,
    FpsDiagnostics Fps,
    int? CpuLoad,
    int? BusiestCore,
    int? GpuLoad,
    int Samples,
    bool InGame)
{
    public static readonly PerformanceInsight Empty = new(LimiterAnalysis.Measuring, FpsDiagnostics.Measuring, null, null, null, 0, false);

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("PERFORMANCE INTELLIGENCE (Windows-side measurements only; Roblox's memory is never read)");
        sb.AppendLine("Likely limiter: " + Limiter.Name + " (confidence " + Limiter.ConfidenceText + ", " + Limiter.ConfidencePercent + "%)" + (InGame ? "" : " - no game running"));
        sb.AppendLine("Cause: " + Limiter.Cause);
        foreach (string e in Limiter.Evidence) sb.AppendLine("  Measured: " + e);
        foreach (string a in Limiter.Actions) sb.AppendLine("  Suggested: " + a);
        sb.AppendLine();
        sb.AppendLine("FPS Diagnostics:");
        sb.AppendLine("  FPS Potential: " + Fps.Potential + " / 100 (" + Fps.PotentialText + ")");
        sb.AppendLine("  FPS Stability: " + Fps.Stability + " / 100");
        sb.AppendLine("  Limiting factors: " + (Fps.LimitingFactors.Count == 0 ? "none" : string.Join("; ", Fps.LimitingFactors)));
        sb.AppendLine("  System impact: " + Fps.SystemImpactText);
        sb.AppendLine("  Display: " + (Fps.Display?.Text ?? "unknown"));
        sb.AppendLine("  Performance confidence: " + PerformanceIntelligence.ConfidenceText(Fps.ConfidencePercent) + " (" + Fps.ConfidencePercent + "%, " + Samples + " samples)");
        return sb.ToString();
    }
}

/// <summary>v2.8: the limiter and FPS rules (pure functions over a GamingReport and the recent loads).</summary>
public static class PerformanceIntelligence
{
    /// <summary>How many recent samples the averages use (one per health sample: 3 s on an open page).</summary>
    public const int Window = 10;

    public static string LimiterName(PerformanceLimiter limiter) => limiter switch
    {
        PerformanceLimiter.CpuLimited => "CPU Limited",
        PerformanceLimiter.GpuLimited => "GPU Limited",
        PerformanceLimiter.MemoryLimited => "Memory Limited",
        PerformanceLimiter.LatencyLimited => "Latency Limited",
        PerformanceLimiter.EngineLimited => "Engine Limited",
        PerformanceLimiter.Balanced => "Balanced",
        _ => "Measuring…"
    };

    public static string ConfidenceText(int percent) => percent >= 75 ? "High" : percent >= 50 ? "Medium" : percent > 0 ? "Low" : "--";

    private static double? Average(IReadOnlyList<int> values) => values.Count == 0 ? null : values.TakeLast(Window).Average();

    /// <summary>Limiter detection and FPS diagnostics for one report.</summary>
    public static PerformanceInsight Analyze(GamingReport report, GamingInputs inputs)
    {
        if (report.TakenUtc == DateTime.MinValue) return PerformanceInsight.Empty;

        double? cpu = Average(inputs.RecentCpuLoads) ?? inputs.CpuLoadPercent;
        double? core = Average(inputs.RecentCoreLoads) ?? inputs.BusiestCorePercent;
        double? gpu = Average(inputs.RecentGpuLoads) ?? inputs.GpuLoadPercent;
        int samples = Math.Max(inputs.RecentCpuLoads.Count, inputs.RecentGpuLoads.Count);
        bool inGame = inputs.InGame;

        if (cpu == null && gpu == null && core == null)
        {
            return PerformanceInsight.Empty with { Fps = FpsOf(report, null, null, null, inputs.Display, 0, LimiterAnalysis.Measuring) };
        }

        HealthItem? ram = report.Get(HealthCheckId.AvailableRam);
        bool memCritical = ram?.Level == HealthLevel.Critical;
        bool memWarning = ram?.Level == HealthLevel.Warning;
        LatencyAnalysis latency = report.Latency;
        double cpuCore = core ?? cpu ?? 0;

        static string P(double? v) => v is double d ? ((int)Math.Round(d)).ToString(CultureInfo.InvariantCulture) + "%" : "n/a";

        var evidence = new List<string>
        {
            "CPU " + P(cpu) + " overall, busiest core " + P(core),
            "GPU 3D engine " + (gpu == null ? "not reported by Windows" : P(gpu)),
            "Free memory " + (ram?.Value ?? "unknown")
        };
        if (latency.AveragePingMs is int ping) evidence.Add("Ping " + ping + " ms, jitter " + (latency.JitterMs ?? 0) + " ms, " + latency.LossPercent + "% lost");

        // Each candidate: how saturated its resource is (0-100). The strongest wins.
        var candidates = new List<(PerformanceLimiter Limiter, double Strength)>();
        if (memCritical) candidates.Add((PerformanceLimiter.MemoryLimited, 95));
        else if (memWarning) candidates.Add((PerformanceLimiter.MemoryLimited, 70));

        if (gpu is double g && g >= 75 && g >= cpuCore - 5)
        {
            candidates.Add((PerformanceLimiter.GpuLimited, g >= 95 ? 95 : g >= 85 ? 82 : 62));
        }

        if (core is double c && c >= 85 || cpu is double t && t >= 75)
        {
            double strength = (core ?? 0) >= 95 || (cpu ?? 0) >= 90 ? 94 : (core ?? 0) >= 85 ? 80 : 60;
            if (gpu is not double gg || gg < cpuCore + 5) candidates.Add((PerformanceLimiter.CpuLimited, strength));
        }

        if (inGame && latency.Level == HealthLevel.Critical) candidates.Add((PerformanceLimiter.LatencyLimited, 84));
        else if (inGame && latency.Level == HealthLevel.Warning) candidates.Add((PerformanceLimiter.LatencyLimited, 58));

        if (inGame && !memCritical && !memWarning && (gpu ?? 0) < 60 && cpuCore < 75 && (cpu ?? 0) < 70)
        {
            candidates.Add((PerformanceLimiter.EngineLimited, gpu == null ? 45 : 56));
        }

        PerformanceLimiter[] order = { PerformanceLimiter.MemoryLimited, PerformanceLimiter.GpuLimited, PerformanceLimiter.CpuLimited, PerformanceLimiter.LatencyLimited, PerformanceLimiter.EngineLimited };
        (PerformanceLimiter limiter, double strongest) = candidates.Count == 0
            ? (PerformanceLimiter.Balanced, 50.0)
            : candidates.OrderByDescending(x => x.Strength).ThenBy(x => Array.IndexOf(order, x.Limiter)).First();

        // Confidence: more samples, a running game and both counters available make the reading surer;
        // a clear margin over the runner-up adds to it.
        double runnerUp = candidates.Where(x => x.Limiter != limiter).Select(x => x.Strength).DefaultIfEmpty(0).Max();
        int confidence = (int)Math.Round(Math.Clamp(
            (samples >= 8 ? 30 : samples >= 4 ? 22 : 12) +
            (inGame ? 25 : 5) +
            (gpu != null ? 15 : 0) +
            (core != null ? 10 : 0) +
            Math.Min(20, Math.Max(0, strongest - runnerUp) / 2), 5, 98));

        string driverFix = report.Get(HealthCheckId.GpuDriver) is { Level: HealthLevel.Warning or HealthLevel.Critical } ? "Update the graphics driver (it is outdated)" : string.Empty;
        string idle = inGame ? string.Empty : " No game is running, so this is the PC's state before you play.";
        int hz = inputs.Display?.RefreshHz ?? 0;

        LimiterAnalysis analysis = limiter switch
        {
            PerformanceLimiter.MemoryLimited => new LimiterAnalysis(limiter,
                "Only " + (ram?.Value ?? "a little memory") + " is free: Windows pages memory to disk, which causes stutter." + idle, confidence,
                new[] { "Close unused programs, browser tabs or alts", "Restart Roblox after very long sessions" }, evidence),
            PerformanceLimiter.GpuLimited => new LimiterAnalysis(limiter,
                "The GPU's 3D engine is busy " + P(gpu) + " of the time: frames wait for the graphics card." + idle, confidence,
                new[] { "Lower Roblox's graphics quality or the window size", "Close other GPU users (video, capture, overlays)",
                        report.Gpu.Hybrid ? "Make sure Roblox uses the dedicated GPU (Graphics page)" : string.Empty, driverFix }
                    .Where(a => a.Length > 0).ToList(), evidence),
            PerformanceLimiter.CpuLimited => new LimiterAnalysis(limiter,
                "The busiest CPU core is at " + P(core) + " (all cores " + P(cpu) + "): the game's main thread waits for CPU time." + idle, confidence,
                new[] { "Close background programs (Task Manager > Processes, sort by CPU)",
                        report.Get(HealthCheckId.PowerPlan) is { Level: HealthLevel.Warning } ? "Use a performance power plan (one-click fix)" : string.Empty,
                        report.Get(HealthCheckId.GameMode) is { Level: HealthLevel.Warning } ? "Turn Game Mode on (one-click fix)" : string.Empty,
                        "Lower graphics quality: fewer draw calls for the CPU" }
                    .Where(a => a.Length > 0).ToList(), evidence),
            PerformanceLimiter.LatencyLimited => new LimiterAnalysis(limiter,
                "The PC has headroom, but the connection (" + latency.ConnectionQuality.ToLowerInvariant() + ") sets how smooth the game feels.", confidence,
                new[] { "Use a network cable instead of Wi-Fi", "Pause downloads and streams", "Hop to a closer server" }, evidence),
            PerformanceLimiter.EngineLimited => new LimiterAnalysis(limiter,
                "CPU and GPU both have headroom: the frame rate is set by Roblox itself (its frame-rate cap, V-Sync or the game's own work).", confidence,
                new[] { hz > 0 ? "Set Roblox's Maximum Frame Rate up to your " + hz + " Hz display (Engine & FastFlags)" : "Raise Roblox's Maximum Frame Rate (Engine & FastFlags)",
                        "Nothing on the PC side is holding the game back" }, evidence),
            _ => new LimiterAnalysis(PerformanceLimiter.Balanced,
                "No single resource is saturated: CPU, GPU, memory and network all have headroom." + idle, confidence,
                new[] { "No action needed" }, evidence)
        };

        return new PerformanceInsight(analysis, FpsOf(report, cpu, core, gpu, inputs.Display, confidence, analysis),
            cpu is double cc ? (int)Math.Round(cc) : null, core is double co ? (int)Math.Round(co) : null, gpu is double gv ? (int)Math.Round(gv) : null,
            samples, inGame);
    }

    /// <summary>Headroom of a resource: 100 below 60% load, falling to 0 at 100%; unknown counts as 70.</summary>
    public static double Headroom(double? load) => load is not double l ? 70 : l < 60 ? 100 : Math.Clamp(100 - (l - 60) * 2.5, 0, 100);

    private static FpsDiagnostics FpsOf(GamingReport report, double? cpu, double? core, double? gpu, DisplayModeInfo? display, int confidence, LimiterAnalysis limiter)
    {
        HealthItem? ram = report.Get(HealthCheckId.AvailableRam);
        double memPenalty = ram?.Level == HealthLevel.Critical ? 30 : ram?.Level == HealthLevel.Warning ? 12 : 0;
        int potential = cpu == null && gpu == null && core == null
            ? 0
            : (int)Math.Round(Math.Clamp(Math.Min(Headroom(gpu), Headroom(core ?? cpu)) * 0.7 + report.FrameStability * 0.3 - memPenalty, 0, 100));

        int hz = display?.RefreshHz ?? 0;
        string text = potential == 0 && limiter.Limiter == PerformanceLimiter.Measuring ? "Measuring…"
            : potential >= 80 ? "High" + (hz > 0 ? " · " + hz + " Hz within reach" : string.Empty)
            : potential >= 55 ? "Moderate" + (hz > 0 ? " · may fall below " + hz + " Hz" : string.Empty)
            : "Limited" + (hz > 0 ? " · likely below " + hz + " Hz" : string.Empty);

        int impact = MaintenanceRecommender.PointsLost(report.Items, HealthCheckId.PowerPlan, HealthCheckId.GameMode, HealthCheckId.Hags, HealthCheckId.GpuProfile,
            HealthCheckId.WindowedOptimizations, HealthCheckId.VariableRefreshRate, HealthCheckId.BackgroundLoad, HealthCheckId.AvailableRam, HealthCheckId.GraphicsPreference);
        string impactText = impact == 0 ? "None · no system setting costs points"
            : (impact <= 8 ? "Low" : impact <= 20 ? "Moderate" : "High") + " · costs " + impact + " pt" + (impact == 1 ? "" : "s");

        var factors = new List<string>();
        if (limiter.Limiter is not (PerformanceLimiter.Balanced or PerformanceLimiter.Measuring)) factors.Add(limiter.Name);
        factors.AddRange(report.FrameFactors);

        return new FpsDiagnostics(potential, text, report.FrameStability, factors, impact, impactText, confidence, display);
    }
}

// =========================================================================
// v2.8 One-Click Recommendation Fixes (Enhanced Recommendation Engine)
// =========================================================================

/// <summary>v2.8: how a recommendation is fixed in one click.</summary>
public enum FixKind
{
    None,
    WindowsSetting,
    GraphicsPreference
}

/// <summary>
/// v2.8: the one-click repair behind a recommendation. Every fix goes through WindowsOptimizer:
/// backed up first, validated, read back after, restorable (Restore Originals or the .reg file).
/// </summary>
public sealed record RecommendationFix(
    string RecommendationId,
    FixKind Kind,
    IReadOnlyList<WinTweak> Tweaks,
    string Subsystem,
    string Explanation,
    bool NeedsAdmin,
    bool NeedsRestart)
{
    public string AccessText => (NeedsAdmin ? "Administrator approval (UAC)" : "no Administrator prompt") + (NeedsRestart ? ", restart to finish" : string.Empty);
}

public static class RecommendationFixes
{
    private static readonly RecommendationFix[] All =
    {
        new("gaming-game-mode", FixKind.WindowsSetting, new[] { WinTweak.GameMode }, "Windows",
            "Turns Windows Game Mode on: the game in front gets CPU and GPU priority and Windows Update waits.", false, false),
        new("gaming-hags", FixKind.WindowsSetting, new[] { WinTweak.Hags }, "GPU",
            "Turns hardware-accelerated GPU scheduling on: the GPU queues its own work, lowering frame latency.", true, true),
        new("gaming-power", FixKind.WindowsSetting, new[] { WinTweak.PowerPlan }, "CPU",
            "Activates the Ultimate / High Performance power plan so CPU clocks do not drop mid-game.", true, false),
        new("gaming-gpu-profile", FixKind.WindowsSetting, new[] { WinTweak.Mmcss, WinTweak.GameDvr }, "GPU",
            "Recommended GPU profile: high GPU and CPU priority for games, and no background Game Bar recording.", true, false),
        new("gaming-windowed", FixKind.WindowsSetting, new[] { WinTweak.WindowedOptimizations }, "GPU",
            "Turns Windows' optimizations for windowed games on: flip-model presentation, lower input latency.", false, false),
        new("gaming-vrr", FixKind.WindowsSetting, new[] { WinTweak.VariableRefreshRate }, "Display",
            "Turns Windows' Variable refresh rate on for games without native VRR support (G-SYNC / FreeSync displays).", false, false),
        new("gaming-gpu-preference", FixKind.GraphicsPreference, Array.Empty<WinTweak>(), "GPU",
            "Assigns Roblox to the dedicated GPU (Windows graphics preference: High performance).", false, false)
    };

    public static RecommendationFix? For(string recommendationId) => All.FirstOrDefault(f => f.RecommendationId == recommendationId);

    /// <summary>"Apply Supported Gaming Settings": every Windows-setting fix among these recommendations, in one run.</summary>
    public static List<WinTweak> SupportedSettings(IEnumerable<MaintenanceRecommendation> recommendations) => recommendations
        .Select(r => For(r.Id)).Where(f => f is { Kind: FixKind.WindowsSetting }).SelectMany(f => f!.Tweaks).Distinct().OrderBy(t => t).ToList();
}

/// <summary>v2.8: a recommendation with its one-click repair, current status and last validation.</summary>
public sealed record ActionableRecommendation(MaintenanceRecommendation Recommendation, RecommendationFix? Fix, string Status, string Validation, HealthLevel StatusLevel)
{
    /// <summary>The recommendations of a report, with each fix's status and the latest verification of it.</summary>
    public static List<ActionableRecommendation> From(IReadOnlyList<MaintenanceRecommendation> recommendations, IReadOnlyList<GamingVerificationRecord> history)
    {
        var list = new List<ActionableRecommendation>();
        foreach (MaintenanceRecommendation r in recommendations)
        {
            RecommendationFix? fix = RecommendationFixes.For(r.Id);
            GamingVerificationRecord? last = history.Where(h => h.FixId == r.Id).OrderByDescending(h => h.AtUtc).FirstOrDefault();
            string validation = last == null ? (fix == null ? "Manual step" : "Not applied yet")
                : last.Validated >= last.Expected && last.Expected > 0 ? "Verified " + last.Validated + "/" + last.Expected + " · " + last.Before + " → " + last.After
                : "Not verified (" + last.Validated + "/" + last.Expected + ")" + (last.RestartNeeded ? ", restart pending" : string.Empty);
            bool open = r.Id != "gaming-all-good";
            string status = !open ? "OK" : fix == null ? "Manual" : last != null && last.RestartNeeded && last.Validated >= last.Expected ? "Restart" : "Fixable";
            HealthLevel level = !open ? HealthLevel.Good : r.Severity == RecommendationSeverity.Critical ? HealthLevel.Critical : HealthLevel.Warning;
            list.Add(new ActionableRecommendation(r, fix, status, validation, level));
        }

        return list;
    }

    /// <summary>Tooltip: estimated gain, subsystem, the repair, its validation and the impact.</summary>
    public string Explain() =>
        Recommendation.Title + "\n" + Recommendation.Reason + "\n" +
        "Subsystem: " + (Fix?.Subsystem ?? Recommendation.Area) + (Recommendation.Effect.Length > 0 ? "  ·  affects " + Recommendation.Effect : string.Empty) + "\n" +
        "Estimated gain: " + (Recommendation.Impact > 0 ? Recommendation.GainText + " Gaming Performance" : "none measurable") + "\n" +
        (Fix != null ? "One-click repair: " + Fix.Explanation + " (" + Fix.AccessText + "). Backed up first, read back after, restorable." : "Repair: " + Recommendation.SuggestedAction) + "\n" +
        "Validation: " + Validation;
}
