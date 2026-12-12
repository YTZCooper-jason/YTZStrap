## What's new in v2.8

v2.8 is the **Performance Intelligence & User Trust Update**. YTZStrap now explains *why* a PC performs the way it does, fixes what it can in one click, and proves every change with a measurement. Every optimization is still backed up, validated and reversible, and nothing in Roblox is read, patched, injected or changed.

### Performance Intelligence
- New page **Windows & Gaming > Intelligence**: the Gaming Performance Score, Gaming Readiness, the likely performance limiter, latency quality, FPS diagnostics, actionable recommendations and the Verification History on one screen. It reuses the existing health sampling and scoring; no new background work was added.
- The **Windows & Gaming** sub-navigation is now **Windows · Gaming · Intelligence · GPU & Profiles · Graphics**.

### Performance Limiter Detection
- Shows whether the PC is most likely **CPU Limited**, **GPU Limited**, **Memory Limited**, **Latency Limited**, **Engine Limited** or **Balanced**, with the cause, a confidence level and suggested actions.
- Uses Windows-side measurements only: CPU load and the busiest core, GPU 3D-engine load (Windows performance counters), memory pressure and the live ping. Roblox's memory is never inspected.

### FPS Diagnostics
- **FPS Potential**, **FPS Stability**, **Limiting Factors**, **System Impact** and **Performance Confidence**, estimated from CPU and GPU headroom, memory pressure, the display's refresh rate and resolution, and system state. YTZStrap never reads Roblox's frames.

### One-Click Recommendation Fixes
- Recommendations that YTZStrap can fix now have an **Apply Fix** button: Game Mode, hardware-accelerated GPU scheduling (HAGS), the power plan, the GPU profile, windowed game optimizations, variable refresh rate and Roblox's graphics preference.
- **Fix All Supported** applies every supported Windows setting in one run (one Administrator prompt at most).
- Each fix: your current values are saved and the backup validated, the change is applied (UAC only when Windows needs it), read back, and the score is recalculated. Fixes only add the one setting; nothing else is changed or reverted.
- Each recommendation shows its **estimated gain**, the **subsystem** it affects, its **status**, the **validation result** and an explanation of its impact.

### Graphics Preference Manager
- New page **Windows & Gaming > Graphics**: the detected GPUs (integrated and dedicated), Roblox's current assignment, the recommended one and its status.
- **Apply High Performance**, **Apply System Default**, **Validate Assignment** and **Restore Original Assignment** for both YTZStrap's Roblox client and the stock client. No Administrator prompt is needed.
- The original assignment is saved before any change and restored exactly (including "not configured").

### GPU Profile Expansion
- New supported setting: **Variable Refresh Rate for Games** (Windows' VRR optimization). It is backed up, validated and restorable like every other setting, and it is part of the Competitive and Maximum Performance profiles.
- The **GPU Optimizations** card on the Graphics page turns each GPU setting on by itself, measured before and after. No driver is patched and no binary is modified.

### Performance Verification
- After a **Windows Optimization**, a **Gaming Profile**, a **recommendation fix** or a **GPU change**, YTZStrap shows the Gaming and Readiness scores **Before**, **After** and the **Improvement** automatically.
- The last 25 measurements are kept in the **Verification History**.

### Launch Method
- New page **Appearance > Launch Method**: **YTZStrap Enhanced Launch (Recommended)**, the behavior of every earlier version, or **Standard Roblox Launch**, which starts Roblox's own installed client.
- Shows the current method, its impact, and a **Feature Compatibility** table (what each method keeps). **Validate** checks that the method can start Roblox; **Restore Default** switches back.
- The choice is saved in StrapData (included in Config Backup) and in the diagnostic package.

### Privacy & Security
- New page **About > Privacy & Security**: what YTZStrap accesses and why, what it stores (and how it is encrypted), what it never stores or sends, how account cookies are used for authentication, and how diagnostics, backups and reports are handled.

### Backup & Restore compatibility
- The Windows backup format moves to version 3. Older backups are migrated forward once and the original file is kept beside it; a v2.7 backup restores unchanged.
- Roblox's graphics preference is now backed up. Its paths are stored as `%LOCALAPPDATA%` / `%USERPROFILE%` tokens, never with a user name. The exported `.reg` restore file does not include them.
- Variable refresh rate shares Windows' DirectX value with windowed optimizations, so its backup is readable by v2.7 too.

### Diagnostics
- The diagnostic package now includes `Performance-Intelligence.txt`, `Launch-Method.txt` and `Verification-History.txt`, scrubbed like the rest.
