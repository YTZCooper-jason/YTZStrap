## What's new in v2.7

v2.7 turns YTZStrap from a Windows Optimization Suite into a **Windows + Gaming Performance Suite**. Every optimization can be measured, validated and undone, and nothing in Roblox is read, patched, injected or changed.

### Windows & Gaming
- The **Windows Optimization** section is now **Windows & Gaming**, with three pages: **Windows Optimization**, **Gaming Performance** and **GPU & Profiles**. It works in both Solo Strap and Multi-Alt.

### Gaming Performance
- **Gaming Performance Score** (0-100, the same bands as the Health Score), based on the power plan, Game Mode, hardware-accelerated GPU scheduling (HAGS), driver age, the GPU profile, Roblox's graphics preference, windowed game optimizations, free memory, background CPU load and latency quality.
- **Gaming Readiness Score**: whether the PC is ready to play right now (memory, background load, network, Roblox installed, driver and restore capability).
- **FPS Stability Analysis**: the system factors that cause frame-time spikes (CPU load swings, memory pressure, a power-saving plan, a coarse timer, background capture). YTZStrap never reads Roblox's frames.
- **Latency Analysis**: average ping, jitter, packet loss, a stability score, connection quality and region quality, from the existing 5-second live ping.
- **Score History** for the last hour. Saved snapshots now also keep the Gaming Performance and Readiness scores.
- **Recommendations** for Game Mode off, HAGS off, a power plan mismatch, an outdated driver, an unoptimized GPU profile, memory pressure, background load and an unstable connection. Each one shows its severity, what it affects and its expected gain in points.

### GPU Detection
- Detects **NVIDIA, AMD and Intel** GPUs and shows the model, the driver version (with NVIDIA's own numbering), the driver's age, dedicated and shared VRAM, and Roblox's Windows graphics preference.
- Read only, using DXGI and the driver registry. No extra components are installed.

### Gaming Performance Profiles
- **Balanced**, **Competitive**, **Maximum Performance**, **Streaming** and **Custom** (you tick the settings).
- New Windows settings: **Game Mode**, **hardware-accelerated GPU scheduling** and **optimizations for windowed games**, next to the six existing Windows optimizations.
- Each profile shows what it changes and its expected impact before you apply it.
- **Applying is backed up and validated.** Your current values are saved first and the backup is checked. Nothing changes unless every value has an exact saved original. Windows asks for Administrator approval once.
- **Performance Verification**: the score is measured before and after, with a snapshot on each side (for example Before 74, After 91, Improvement +17). Every setting is read back and counted as verified.
- **Validate** reads the profile back from Windows and checks the backup, without changing anything. **Restore Originals** puts every setting back.

### Backup & Restore Health
- New checks for the **Windows Optimization backup**, the **GPU optimization backup**, the **snapshot store** and the **repair history**. A warning appears when restoring is compromised.
- **Backups are migrated forward.** An older backup is converted once to the new format, and the original file is kept beside it. A future version never invalidates an earlier backup.
- **Restore without YTZStrap.** **Export Restore File** saves a standard Windows `.reg` file that puts your original values back with any version of YTZStrap, or none.
- The diagnostic package now includes `Gaming-Performance.txt` and `Backup-Restore-Health.txt`, scrubbed like the rest.

### FPS unlocker retired
- The FastFlag FPS unlocker (`DFIntTaskSchedulerTargetFps`) is retired, because Roblox no longer honors it reliably and it cannot be measured. The flag is no longer written, and it is removed from existing profiles. Your FPS cap is kept.
- The FPS cap now uses only Roblox's own **Maximum Frame Rate** setting: 60, 75, 120, 144, 165 or 240.

### Privacy
- GPU, driver and latency details hold no user names, paths or IP addresses. The Roblox path in Windows' graphics preference is never shown or stored. Server regions are shown by name only.
