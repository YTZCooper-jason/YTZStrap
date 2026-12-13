// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

// =========================================================================
// v2.9 Performance Intelligence refinement. Pure functions over what already exists: the
// GamingReport every health sample produces, the snapshot store, the Verification History and
// the GPU report. No timer, storage or monitor of its own.
// =========================================================================

/// <summary>v2.9: "Why am I CPU limited?" and its answer for this PC right now.</summary>
public sealed record LimiterExplanation(PerformanceLimiter Limiter, string Question, string Why, string Measured, bool Current, bool Near);

/// <summary>v2.9: one part of the Performance Confidence (points of the maximum).</summary>
public sealed record ConfidencePart(string Name, int Points, int Max, string Text);

public static class PerformanceExplanations
{
    public static readonly PerformanceLimiter[] Explained =
    {
        PerformanceLimiter.CpuLimited, PerformanceLimiter.GpuLimited, PerformanceLimiter.MemoryLimited, PerformanceLimiter.LatencyLimited, PerformanceLimiter.EngineLimited
    };

    private static string P(int? v) => v is int x ? x + "%" : "n/a";

    /// <summary>The five explanations, with this sample's reading against each limiter's threshold.</summary>
    public static IReadOnlyList<LimiterExplanation> For(GamingReport report)
    {
        PerformanceInsight i = report.Insight;
        PerformanceLimiter current = i.Limiter.Limiter;
        HealthItem? ram = report.Get(HealthCheckId.AvailableRam);
        LatencyAnalysis l = report.Latency;
        bool measured = current != PerformanceLimiter.Measuring;

        var list = new List<LimiterExplanation>();
        foreach (PerformanceLimiter limiter in Explained)
        {
            (string why, string reading, bool near) = limiter switch
            {
                PerformanceLimiter.CpuLimited => ("The game's main thread runs on one core; at 85%+ on that core frames wait for the CPU.",
                    "Busiest core " + P(i.BusiestCore) + ", all cores " + P(i.CpuLoad) + " · limit 85% core / 75% total",
                    i.BusiestCore >= 70 || i.CpuLoad >= 60),
                PerformanceLimiter.GpuLimited => ("When the GPU's 3D engine is busy 75%+ of the time, each frame waits for the graphics card.",
                    "GPU 3D " + P(i.GpuLoad) + " · limit 75%", i.GpuLoad >= 60),
                PerformanceLimiter.MemoryLimited => ("With little free memory Windows pages to disk, and a page fault in a frame is a stutter.",
                    "Free memory " + (ram?.Value ?? "unknown") + (ram == null ? string.Empty : ram.Level == HealthLevel.Critical ? " · very low" : ram.Level == HealthLevel.Warning ? " · low" : " · enough"),
                    ram?.Level == HealthLevel.Warning),
                PerformanceLimiter.LatencyLimited => ("The PC keeps up, but the connection's ping, jitter or loss decides how smooth the game feels.",
                    l.AveragePingMs is int ms ? "Ping " + ms + " ms, jitter " + (l.JitterMs ?? 0) + " ms, " + l.LossPercent + "% lost · " + l.ConnectionQuality : "Measured in a game",
                    l.Level == HealthLevel.Warning),
                _ => ("CPU and GPU both have headroom, so Roblox's own frame cap, V-Sync or the game itself sets the frame rate.",
                    "GPU " + P(i.GpuLoad) + ", core " + P(i.BusiestCore) + " · both below 60-75% while in game", i.InGame && (i.GpuLoad ?? 100) < 70)
            };

            bool isCurrent = measured && current == limiter;
            list.Add(new LimiterExplanation(limiter, "Why am I " + PerformanceIntelligence.LimiterName(limiter).Replace(" Limited", string.Empty, StringComparison.Ordinal) + " limited?",
                why, reading, isCurrent, !isCurrent && near));
        }

        return list;
    }

    /// <summary>What the Performance Confidence is made of (the same rule as PerformanceIntelligence.Analyze).</summary>
    public static IReadOnlyList<ConfidencePart> Confidence(PerformanceInsight i)
    {
        if (i.Limiter.Limiter == PerformanceLimiter.Measuring) return Array.Empty<ConfidencePart>();
        int samples = i.Samples >= 8 ? 30 : i.Samples >= 4 ? 22 : 12;
        int game = i.InGame ? 25 : 5;
        int gpu = i.GpuLoad != null ? 15 : 0;
        int core = i.BusiestCore != null ? 10 : 0;
        int margin = Math.Clamp(i.Limiter.ConfidencePercent - samples - game - gpu - core, 0, 20);
        return new[]
        {
            new ConfidencePart("Samples", samples, 30, i.Samples + " sample" + (i.Samples == 1 ? "" : "s") + (i.Samples >= 8 ? " · full window" : " · collecting")),
            new ConfidencePart("Game Running", game, 25, i.InGame ? "Yes · in-game reading" : "No · start a game for an in-game reading"),
            new ConfidencePart("GPU Counter", gpu, 15, i.GpuLoad != null ? "Reported by Windows" : "Not reported by Windows"),
            new ConfidencePart("Per-Core Counter", core, 10, i.BusiestCore != null ? "Reported by Windows" : "Not reported by Windows"),
            new ConfidencePart("Clear Margin", margin, 20, margin >= 15 ? "Clear lead over the next limiter" : margin >= 5 ? "Some lead over the next limiter" : "Close to another limiter")
        };
    }
}

// =========================================================================
// v2.9 Performance Trend Tracking
// =========================================================================

/// <summary>v2.9: one tracked metric over time (null where no data exists for a window).</summary>
public sealed record TrendMetric(string Name, int? Now, int? Day, int? Week, int? Month, int Points)
{
    /// <summary>Now against the 30-day (else 7-day) average: "↑ +6", "↓ −3", "→ 0", or "--".</summary>
    public string TrendText
    {
        get
        {
            int? baseline = Month ?? Week;
            if (Now is not int n || baseline is not int b || Points < 2) return Points < 2 ? "Not enough data" : "--";
            int d = n - b;
            return d >= 2 ? "↑ +" + d + " improving" : d <= -2 ? "↓ −" + (-d) + " declining" : "→ steady";
        }
    }

    public int Direction => Now is int n && (Month ?? Week) is int b && Points >= 2 ? Math.Sign(n - b) * (Math.Abs(n - b) >= 2 ? 1 : 0) : 0;
}

/// <summary>
/// v2.9: the trends of Gaming Score, Readiness Score, FPS Stability and Latency Quality, built from
/// the existing data only: the snapshot store (every snapshot, including the ones taken before and
/// after each measured change), the Verification History and the live analysis (the current
/// session's score history). Nothing new is sampled, stored or scheduled.
/// </summary>
public static class PerformanceTrends
{
    public static readonly TimeSpan Day = TimeSpan.FromDays(1);
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);
    public static readonly TimeSpan Month = TimeSpan.FromDays(30);

    public static IReadOnlyList<TrendMetric> Build(GamingReport latest, IEnumerable<(DateTime AtUtc, int Score)> liveScores,
        IReadOnlyList<HealthSnapshotRecord> snapshots, IReadOnlyList<GamingVerificationRecord> verification, DateTime nowUtc)
    {
        bool sampled = latest.TakenUtc != DateTime.MinValue;

        var score = new List<(DateTime, int)>();
        score.AddRange(liveScores);
        score.AddRange(snapshots.Where(s => s.GamingScore is int).Select(s => (s.TakenUtc, s.GamingScore!.Value)));
        score.AddRange(verification.SelectMany(v => new[] { (v.AtUtc.AddSeconds(-1), v.Before), (v.AtUtc, v.After) }));

        var readiness = new List<(DateTime, int)>();
        readiness.AddRange(snapshots.Where(s => s.GamingReadiness is int).Select(s => (s.TakenUtc, s.GamingReadiness!.Value)));
        readiness.AddRange(verification.SelectMany(v => new[] { (v.AtUtc.AddSeconds(-1), v.ReadinessBefore), (v.AtUtc, v.ReadinessAfter) }));
        if (sampled) readiness.Add((latest.TakenUtc, latest.Readiness));

        var fps = snapshots.Where(s => s.FpsStability is int).Select(s => (s.TakenUtc, s.FpsStability!.Value)).ToList();
        if (sampled) fps.Add((latest.TakenUtc, latest.FrameStability));

        var latency = snapshots.Where(s => s.LatencyQuality is int).Select(s => (s.TakenUtc, s.LatencyQuality!.Value)).ToList();
        if (latest.Latency.StabilityScore is int ls) latency.Add((latest.TakenUtc, ls));

        return new[]
        {
            Metric("Gaming Score", sampled ? latest.Score : null, score, nowUtc),
            Metric("Readiness Score", sampled ? latest.Readiness : null, readiness, nowUtc),
            Metric("FPS Stability", sampled ? latest.FrameStability : null, fps, nowUtc),
            Metric("Latency Quality", latest.Latency.StabilityScore, latency, nowUtc)
        };
    }

    private static TrendMetric Metric(string name, int? now, List<(DateTime AtUtc, int Value)> points, DateTime nowUtc)
    {
        List<(DateTime AtUtc, int Value)> valid = points.Where(p => p.AtUtc <= nowUtc.AddMinutes(5) && nowUtc - p.AtUtc <= Month).ToList();
        int? Avg(TimeSpan window)
        {
            List<int> v = valid.Where(p => nowUtc - p.AtUtc <= window).Select(p => Math.Clamp(p.Value, 0, 100)).ToList();
            return v.Count == 0 ? null : (int)Math.Round(v.Average());
        }

        return new TrendMetric(name, now ?? valid.OrderByDescending(p => p.AtUtc).Select(p => (int?)p.Value).FirstOrDefault(), Avg(Day), Avg(Week), Avg(Month), valid.Count);
    }

    public static string ToText(IReadOnlyList<TrendMetric> trends)
    {
        var sb = new StringBuilder("PERFORMANCE TRENDS (snapshots, Verification History and the live analysis)").AppendLine();
        static string V(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "--";
        foreach (TrendMetric t in trends)
        {
            sb.AppendLine("  " + t.Name + ": now " + V(t.Now) + ", 24 h " + V(t.Day) + ", 7 days " + V(t.Week) + ", 30 days " + V(t.Month) + " · " + t.TrendText + " (" + t.Points + " points)");
        }

        return sb.ToString();
    }
}

// =========================================================================
// v2.9 Hardware-Specific Recommendations (NVIDIA, AMD, Intel)
// =========================================================================

/// <summary>v2.9: a recommendation for this PC's GPU: why, the expected impact, how it is validated and its status.</summary>
public sealed record HardwareRecommendation(string Id, GpuVendor Vendor, string Title, string Reason, string ExpectedImpact, string Validation, string Status, HealthLevel Level);

/// <summary>
/// v2.9: recommendations per GPU maker. Each is validated by something YTZStrap can read
/// (the driver date, the graphics preference, the GPU engine counters, the video memory, the
/// HAGS setting). Settings only the driver's own control panel can read are labeled "Manual".
/// Nothing in a driver is changed.
/// </summary>
public static class HardwareRecommendations
{
    public const int DriverWarningDays = 180;

    public static IReadOnlyList<HardwareRecommendation> For(GamingReport report, GraphicsPreferenceStatus graphics, DateTime nowUtc)
    {
        var list = new List<HardwareRecommendation>();
        GpuReport gpu = report.Gpu;
        GpuAdapterInfo? primary = gpu.Primary;
        if (primary == null) return list;

        string vendor = primary.VendorName;
        int? age = primary.DriverAgeDays(nowUtc);
        bool hags = report.Settings.FirstOrDefault(s => s.Id == WinTweak.Hags) is { Optimized: true };
        bool hagsAvailable = report.Settings.FirstOrDefault(s => s.Id == WinTweak.Hags) is { Available: true };

        // Every maker: the driver's age (read from Windows' driver record).
        string driverTool = primary.Vendor switch
        {
            GpuVendor.Nvidia => "the NVIDIA app or nvidia.com/drivers",
            GpuVendor.Amd => "AMD Software: Adrenalin Edition or amd.com/support",
            GpuVendor.Intel => "Intel Driver & Support Assistant or intel.com",
            _ => "the GPU maker's site"
        };
        list.Add(age is int days && days > DriverWarningDays
            ? new HardwareRecommendation(primary.Vendor + "-driver", primary.Vendor, "Update the " + vendor + " driver",
                "The driver is " + days + " days old; newer ones fix stutter and crashes.", "Medium · stability", "Driver age " + days + " days", "Update", HealthLevel.Warning)
            : new HardwareRecommendation(primary.Vendor + "-driver", primary.Vendor, vendor + " driver is current",
                "Released " + (age is int d ? d + " days ago" : "on an unknown date") + "; updates: " + driverTool + ".", "None", "Driver age " + (age is int a ? a + " days" : "unknown"),
                age == null ? "Manual" : "OK", age == null ? HealthLevel.NotApplicable : HealthLevel.Good));

        switch (primary.Vendor)
        {
            case GpuVendor.Nvidia:
                if (gpu.Hybrid)
                {
                    list.Add(new HardwareRecommendation("nvidia-optimus", GpuVendor.Nvidia, "Run Roblox on the NVIDIA GPU",
                        "Optimus laptops may start games on the integrated GPU.", "High · FPS",
                        graphics.Validation, graphics.ValidationLevel == HealthLevel.Good ? "OK" : "Fixable", graphics.ValidationLevel));
                }

                list.Add(new HardwareRecommendation("nvidia-low-latency", GpuVendor.Nvidia, "NVIDIA Low Latency Mode: On",
                    "No Reflex in Roblox; the NVIDIA Control Panel setting shortens the frame queue.", "Low · latency",
                    "Manual · not readable", "Manual", HealthLevel.NotApplicable));
                break;

            case GpuVendor.Amd:
                if (primary.Integrated)
                {
                    long mb = primary.DedicatedVideoBytes / (1024 * 1024);
                    list.Add(new HardwareRecommendation("amd-uma", GpuVendor.Amd, "Raise the APU's UMA frame buffer (BIOS)",
                        "An APU uses a slice of RAM as video memory; 2 GB+ avoids stutter.", "Medium · stutter",
                        "Video memory " + mb + " MB", mb >= 2048 ? "OK" : "Manual", mb >= 2048 ? HealthLevel.Good : HealthLevel.Warning));
                }
                else if (gpu.Hybrid)
                {
                    list.Add(new HardwareRecommendation("amd-switchable", GpuVendor.Amd, "Run Roblox on the Radeon GPU",
                        "Switchable graphics may start games on the integrated GPU.", "High · FPS",
                        graphics.Validation, graphics.ValidationLevel == HealthLevel.Good ? "OK" : "Fixable", graphics.ValidationLevel));
                }

                list.Add(new HardwareRecommendation("amd-anti-lag", GpuVendor.Amd, "Radeon Anti-Lag: On",
                    "Set in AMD Software: paces the CPU to the GPU for lower input latency.", "Low · latency",
                    "Manual · not readable", "Manual", HealthLevel.NotApplicable));
                break;

            case GpuVendor.Intel:
                if (primary.Integrated)
                {
                    list.Add(new HardwareRecommendation("intel-igpu-quality", GpuVendor.Intel, "Use Roblox graphics level 1-4 on Intel graphics",
                        "Intel graphics share memory with the CPU; lower levels keep FPS steady.", "High · FPS",
                        "FPS Potential " + (report.Insight.Fps.Potential > 0 ? report.Insight.Fps.Potential + " / 100" : "measuring"),
                        report.Insight.Fps.Potential >= 80 ? "OK" : "Recommended", report.Insight.Fps.Potential >= 80 ? HealthLevel.Good : HealthLevel.Warning));
                }
                else
                {
                    list.Add(new HardwareRecommendation("intel-arc-rebar", GpuVendor.Intel, "Resizable BAR on (BIOS) for Intel Arc",
                        "Intel Arc cards lose much of their speed without Resizable BAR.", "High · FPS",
                        "Manual · not readable", "Manual", HealthLevel.NotApplicable));
                }

                break;
        }

        if (hagsAvailable && primary.Vendor != GpuVendor.Unknown)
        {
            list.Add(new HardwareRecommendation("gpu-hags", primary.Vendor, "GPU scheduling (HAGS) for " + vendor,
                "Lets current " + vendor + " drivers schedule their own work: lower frame latency.", "Low · latency",
                "Read back: " + (hags ? "on" : "off"), hags ? "OK" : "Fixable", hags ? HealthLevel.Good : HealthLevel.Warning));
        }

        return list;
    }

    public static string ToText(IReadOnlyList<HardwareRecommendation> list)
    {
        var sb = new StringBuilder("HARDWARE-SPECIFIC RECOMMENDATIONS").AppendLine();
        if (list.Count == 0) sb.AppendLine("  No GPU detected.");
        foreach (HardwareRecommendation r in list)
        {
            sb.AppendLine("  [" + r.Status + "] " + r.Title + " - " + r.Reason + " Expected impact: " + r.ExpectedImpact + ". Validation: " + r.Validation + ".");
        }

        return sb.ToString();
    }
}

// =========================================================================
// v2.9 Performance Profile review
// =========================================================================

/// <summary>
/// v2.9: a review of every Gaming Profile against the performance principle: each change is a
/// WindowsOptimizer setting, so it is measured (score before and after, a Verification History
/// entry), validated (read back after it is applied) and reversible (saved first, restored by
/// Restore Originals or the exported .reg file). No profile injects a DLL, patches memory, changes
/// a Roblox binary or touches the Roblox process.
/// </summary>
public static class ProfileReview
{
    private static HealthCheckId? ScoredBy(WinTweak t) => t switch
    {
        WinTweak.GameMode => HealthCheckId.GameMode,
        WinTweak.Hags => HealthCheckId.Hags,
        WinTweak.PowerPlan => HealthCheckId.PowerPlan,
        WinTweak.Mmcss or WinTweak.GameDvr => HealthCheckId.GpuProfile,
        WinTweak.WindowedOptimizations => HealthCheckId.WindowedOptimizations,
        WinTweak.VariableRefreshRate => HealthCheckId.VariableRefreshRate,
        _ => null
    };

    public static string ToText(IEnumerable<WinTweak> custom)
    {
        var sb = new StringBuilder("PERFORMANCE PROFILE REVIEW (measurable · validated · reversible)").AppendLine();
        var known = new HashSet<WinTweak>(WindowsOptimizer.AllTweaks.Select(t => t.Id));
        foreach (GamingProfileId id in Enum.GetValues<GamingProfileId>())
        {
            GamingProfile p = GamingProfiles.Get(id, custom);
            int scored = p.Tweaks.Count(t => ScoredBy(t) != null);
            bool reversible = p.Tweaks.All(known.Contains);
            sb.AppendLine("  " + p.Name + ": " + p.Tweaks.Count + " setting" + (p.Tweaks.Count == 1 ? "" : "s") +
                          " · measured: score before / after (" + scored + " scored directly, the rest read back)" +
                          " · validated: read back after applying · reversible: " + (reversible ? "yes (backup, Restore Originals, .reg)" : "NO"));
            foreach (WinTweak t in p.Tweaks)
            {
                sb.AppendLine("      " + GamingProfiles.ShortTitle(t) + (ScoredBy(t) is HealthCheckId h ? " (scored: " + h + ")" : " (read back; not scored)"));
            }
        }

        sb.AppendLine("  Never: DLL injection, memory patching, Roblox binary modification or Roblox process manipulation.");
        return sb.ToString();
    }
}
