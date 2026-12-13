## What's new in v2.9

v2.9 is the **Performance Intelligence Refinement & Launch Compatibility Update**, based on real-world v2.8 usage and feedback. It adds a third launch method for maximum compatibility with third-party tools, explains and validates every launch, and makes Performance Intelligence clearer. Every v2.8 feature, backup and restore keeps working. As before, every optimization is backed up, validated and reversible, and nothing in Roblox is read, patched, injected or changed.

### Three launch methods
- **Appearance > Launch Method** now offers **YTZStrap Enhanced Launch (Recommended)**, **RobloxPlayerBeta Launch** and **Standard Roblox Launch**.
- **RobloxPlayerBeta Launch** (new) starts the stock `RobloxPlayerBeta.exe` directly: traditional Roblox behavior and maximum compatibility with FPS counters, monitoring tools, overlays, external utilities, scripts and anything that looks for `RobloxPlayerBeta.exe`.
- **Standard Roblox Launch** now uses Roblox's own launcher workflow: your account's login link is handed to Roblox's registered handler / `RobloxPlayerLauncher.exe`. In Multi-Alt, a second client starts `RobloxPlayerBeta.exe` directly while another one runs, because Roblox's launcher can stop on its own update lock.
- **Enhanced Launch** is unchanged and still the default.
- **Upgrading from v2.8:** the v2.8 "Standard Roblox Launch" started `RobloxPlayerBeta.exe` directly, so it now shows as **RobloxPlayerBeta Launch**. The behavior is the same, and the page notes the migration.

### Launch Compatibility Matrix
- Before you switch, you can compare the three methods side by side: Multi-Alt, Diagnostics, Analytics, Performance Tracking, RobloxPlayerBeta Detection, Browser Links, Standard Roblox Experience, Third-Party Tool Compatibility, and FastFlags & mods.
- When you switch, the confirmation lists exactly what changes.

### RobloxPlayerBeta Compatibility Fallback
- **Appearance > Compatibility** shows the **Recommended Launch Method**, the **Current Launch Method** and the **Reason For Recommendation**.
- If YTZStrap cannot verify that the Standard Roblox Launch starts `RobloxPlayerBeta.exe` on your PC, it recommends the RobloxPlayerBeta Launch: *"Detected software may require RobloxPlayerBeta.exe. RobloxPlayerBeta Launch is recommended for maximum compatibility."* A Standard launch counts as verified once its client has been seen running as `RobloxPlayerBeta.exe`.
- **Use Recommended** switches in one click and asks you first.

### Launch Validation
- **Validate** now runs six checks: Roblox installation (missing or broken), launch target, launch path (missing, empty or invalid), browser links (including another YTZStrap copy's bootstrapper), third-party tools and running clients.
- Each problem comes with a **repair recommendation**.

### Detection Compatibility
- Detects Roblox game clients by `RobloxPlayerBeta.exe`, by the **Roblox Game Client** file description (so a renamed or future client identity is still found) and by the Microsoft Store package.
- For each running client, the page shows the **Detected Process Name**, the **Detected Launch Method** and the **Expected Compatibility**.
- Detects known FPS counters, monitors, overlays, capture tools and script tools from process names only. Nothing is opened or changed.

### Graphics assignment
- **Windows & Gaming > Graphics** now shows the **Current GPU**, **Recommended GPU**, **Expected Impact** and **Validation Status**.
- Improved integrated/dedicated GPU detection: AMD APUs with a 512 MB carve-out and Intel Core Ultra "Arc Graphics" are now correctly identified as integrated.
- **Validation:** while Roblox runs, Windows' GPU engine counters (already sampled for Performance Intelligence) show which GPU the game is really rendering on, so a mismatch can be detected.

### Performance Intelligence
- New page **Windows & Gaming > Insights**.
- **Why am I CPU / GPU / memory / latency / engine limited?** Each limiter is explained, along with this PC's reading against its threshold.
- **Performance Confidence** shows what it is made of: samples, game running, GPU counter, per-core counter and the margin over the next limiter.

### Performance Trend Tracking
- **Historical Trends** for the Gaming Score, Readiness Score, FPS Stability and Latency Quality: now, 24 hours, 7 days, 30 days and the direction.
- Built only from existing data: the snapshot store, the Verification History and the live analysis. No new background service was added. Snapshots now also store FPS Stability and Latency Quality; older snapshots still load.

### Hardware-specific recommendations
- Recommendations for **NVIDIA**, **AMD** and **Intel** (driver age, Optimus / switchable graphics, APU video memory, Intel graphics levels, Arc Resizable BAR, Low Latency Mode / Anti-Lag, GPU scheduling). Each one shows the reason, expected impact, validation result and current status. Settings that only the driver panel can read are clearly labeled **Manual**.

### Security & privacy
- New page **About > Transparency** covers launch methods, backup handling, data usage, cookie authentication, diagnostics handling, config backups and report generation.

### Performance profiles
- All profiles (Balanced, Competitive, Maximum Performance, Streaming, Custom) were reviewed. Every change is measured, validated and reversible. The new `Profile-Review.txt` in the diagnostic package shows this for each setting. No profile injects a DLL, patches memory, modifies a Roblox binary or touches the Roblox process.

### Backup & restore compatibility
- The launch method is still one value in `strap_settings.json`, included in Config Backup. Restoring a v2.8 backup migrates "Standard" to the RobloxPlayerBeta Launch. A version that cannot read a newer value uses its Enhanced default.
- The Windows backup format is unchanged (version 3): v2.7 and v2.8 backups restore unchanged.

### Diagnostics
- `Launch-Method.txt` now includes every validation check, the recommendation, the detected processes and tools, and the matrix.
- New files, scrubbed like the rest: `Graphics-Assignment.txt`, `Performance-Trends.txt`, `Hardware-Recommendations.txt` and `Profile-Review.txt`.
