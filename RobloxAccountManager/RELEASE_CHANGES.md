## What's new in v3.0

v3.0 is the **Trust Through Transparency Update**. It changes "trust me" into "see for yourself": everything YTZStrap does on your PC (every host it contacts, every file it keeps, everything it reads and every change it makes) is now visible, checkable and reversible inside the app. Every v2.9 feature, backup and restore keeps working, and nothing in Roblox is read, patched, injected or changed.

**Privacy promise.** YTZStrap never collects Discord tokens, browser passwords, browser autofill, Microsoft account credentials, personal files, documents or email contents. There is no telemetry, no analytics upload and no hidden reporting. Everything below is recorded only on your PC and is only shared when you choose to save a report yourself.

### New sidebar section: Security & Transparency
- Six pages in one place, in both Solo Strap and Multi-Alt: **Privacy**, **Transparency**, **Audit**, **Network**, **Data** and **Changes**.
- Privacy & Security and Transparency have moved here from About.

### Privacy Mode
- **Security & Transparency > Privacy**: one switch that turns off Discord Rich Presence, Discord webhook alerts, ipinfo.io region lookups, the automatic update check and the public DNS resolvers in the DNS Benchmark.
- It also hides aliases, usernames, place names, JobIds and server IPs on screen.
- It is enforced at the network layer: while it is on, any request to a host other than Roblox is blocked and listed in Network Activity as "Blocked (Privacy Mode)". **Check for Updates** still works when you press it.
- Turning it off restores each setting exactly as it was.

### Security Audit
- **Security & Transparency > Audit** checks the security claims instead of just stating them:
  - cookie encryption (DPAPI, with no clear-text cookie on disk)
  - password lock strength
  - backup integrity
  - restore integrity
  - folder permissions
  - release integrity (the running exe's SHA-256 against the published release)
  - the `roblox-player:` link handler
  - documented-host compliance
- Every result is **Pass**, **Warning** or **Failure**. Each warning comes with a recommendation; click it to go to the fix.
- The audit only reads. It never changes anything.

### Transparency Score
- A score from 0 to 100 in the Health Score design language, built from a seven-item checklist:
  - ✓ Documented Hosts
  - ✓ Documented Storage
  - ✓ Encrypted Cookies
  - ✓ Scrubbed Exports (a live self-test of the scrubber)
  - ✓ Verified Changes
  - ✓ Network Activity Recorded
  - ✓ Verified Release

### Network Activity Viewer
- **Security & Transparency > Network** lists every request YTZStrap makes: time, host, feature, method, status, duration and size.
- It never records cookies, headers, tokens, authorization data or bodies.
- Requests are grouped by host and by feature, with a 24-hour summary and statistics for the last 7 days. A host that is not on the documented list is highlighted in red.
- Kept for 30 days in `StrapData`, and can be exported.

### Data Access Viewer
- **Security & Transparency > Data** lists every file and folder YTZStrap keeps, with its type, size, purpose, last change and protection.
- It also shows every kind of data YTZStrap reads (Roblox's install folder and logs, process names, the registry, GPU information, performance counters, ping, its own logs), with why and when it was last read.
- It reads names, sizes and dates only. The inventory can be exported.

### System Change Ledger
- **Security & Transparency > Changes** lists every change YTZStrap made on this PC:
  - Windows optimisations and the power plan
  - Roblox's graphics preference
  - the launch handler
  - the mods / FastFlags client copy
  - themes
  - the gaming profile
  - the install
- Each change shows what changed, when, why and whether a restore is available.
- **Restore This Change** undoes one change, using the same restores as before (for example, the Windows restore with its UAC prompt).
- **Preview Uninstall** shows step by step what Uninstall will put back, without changing anything.

### Launch History & Statistics
- New page **Appearance > Launches**. Every launch is recorded, whatever started it: the app, a browser link or the default client. Each record has the time, account, place, method, process, launch and join result, and the failure reason.
- **Launch Statistics** shows the success rate overall, for the last 7 and 30 days, by method and by account, the median time to the Roblox process and to in-game, and the most common failures.
- **Live Launch Monitor** shows the newest launch stage by stage, with timings: Ticket Requested, Launch Started, Process Detected, Window Detected and Joined Server. Join detection uses Roblox's own log, which YTZStrap already reads.
- Browser-link launches from the bootstrapper are now recorded too (in v2.9 they were lost).

### RobloxPlayerBeta Launch: the most stock-like method
- **Appearance > Launch Method** has a new setting, **RobloxPlayerBeta Launch Mode**:
  - **Compatibility Mode (Default).** The stock `RobloxPlayerBeta.exe` runs exactly as Roblox started it. There is no window title or icon change, no edit to Roblox's `GlobalBasicSettings_13.xml` (the Fullscreen=false edit is skipped), no process tuning, no memory trim, no timer, priority, EcoQoS or affinity change, and no auto-minimize, auto-mute or tiling.
  - **Compatibility + Tuning.** Process Tuner, Solo Game Boost, Eco-Purge and Auto-Mute apply as before. There is still no branding and no Fullscreen edit, so the client keeps Roblox's own identity.
- Both modes apply to app launches, Solo launches and browser links started by the bootstrapper. The mark is kept in the existing `main_pids.json`, so no new file or background service is added.
- Enhanced Launch and Standard Launch are unchanged: every YTZStrap feature still applies to them.
- **Launch Compatibility Matrix.** A new first row states each method's experience: Enhanced = full YTZStrap experience; RobloxPlayerBeta = maximum third-party compatibility, closest to normal Roblox; Standard = official Roblox launcher experience. New rows cover the window title & icon, the Roblox settings file, and process tuning.
- **Launch History** records each launch's mode. Its tooltip, the Live Launch Monitor and the Transparency Report list exactly what differed from a normal Roblox start. The Launch Method page and its confirmation do the same.

### Fixed: the saved launch method was ignored at start-up
- The pages were built before `strap_settings.json` was loaded, so every launch from the app used the built-in **Enhanced** default, whatever was selected (the page still showed the saved choice). This affected account launches, Solo launches and the Solo default client. Browser links were not affected: the link handler reads the settings itself.
- The same ordering problem also switched a saved **Privacy Mode** off after every restart, and reset the **RobloxPlayerBeta Launch Mode** to Compatibility. Some controls also showed defaults instead of your settings: HUD corner, opacity and scale; Snipe region; Solo Game Boost; Auto Heal; maintenance schedule and tasks; the Gaming Profile; GPU and graphics verification; the Privacy page.
- Changing one maintenance task box could save the default task list over your real one, because the boxes were showing defaults. Fixed by the same refresh.
- Browser links (the separate bootstrapper process) now apply Privacy Mode too.
- The launch method, RobloxPlayerBeta mode and Privacy Mode now apply immediately after the settings load (and after a Config Backup import), and those controls are refreshed. The layout audit now checks that the saved values are the ones in effect.

### Launch executable recording and validation
- **Launch History** records the executable that actually ran: its name, its folder (as `%LocalAppData%\…`, never your user path), whether it was **Stock Roblox** or the **Isolated Client**, and the launch method and mode. The table has a **Client** column; the row tooltip and the Live Launch Monitor show every detail. The same information is in the Transparency Report (new **Launch Executables** section) and in diagnostic packages (new `Launch-Validation.txt`).
- **⚠ Launch Method Mismatch:** when the saved method is RobloxPlayerBeta Launch but the newest launch since you chose it ran the isolated client, the Launch Method page, Validate, the report and the diagnostics say so (Expected: Stock Roblox, Actual: Isolated Client).
- **Browser link ownership:** the Launch Method page and Validate warn when another YTZStrap installation, another version, or a removed copy owns `roblox-player:`. In that case browser launches do not follow this copy's settings. **Register This Version** makes links open this copy (the same registration as the Appearance bootstrapper switch).

### Standard Launch hand-off tracking
- When the Standard Roblox Launch hands the launch to Roblox's launcher, the client that appears is found (by its parent process, or by start time).
- That client is attributed to the launch, verified as a Standard launch at once, and gets Solo Protection like the other methods.

### Unified client identity
- Process Tuner, Solo Protection, Client Health, Session Tracking, Window Manager, the Isolated Client Manager and the rest now all identify Roblox game clients the same way (`RobloxProcessIdentity`), instead of each matching `RobloxPlayerBeta` by itself.

### Transparency Report
- **Transparency Report** (on the Audit page) saves `Transparency_Report.md` and `Transparency_Report.html`, readable without YTZStrap. They contain:
  - launch statistics
  - the security audit and Transparency Score
  - the network summary and documented hosts
  - data stored and read
  - system changes
  - the privacy settings in force
- Both files are scrubbed by the diagnostic export's rules: no user or machine names, paths, IP addresses, cookies or tokens. Account and place names are masked.
- Diagnostic packages gain Launch-History, Network-Activity, Data-Access, Change-Ledger, Security-Audit, Documented-Hosts-And-Files and Privacy-Mode entries.

### Generated, validated transparency pages
- The Transparency page is now generated from the same lists the code uses: documented hosts, files, launch methods and settings.
- The Security Audit fails if YTZStrap ever contacts an undocumented host or keeps an undocumented file, so the documentation cannot quietly drift from the code.

### Transparency Wizard and Learn More
- On first run (and on the first start of v3.0), a short wizard explains:
  - what YTZStrap accesses
  - why Roblox cookies are needed
  - what is and is not stored
  - how encryption works

  It is written as education, not legal text.
- **Learn More** ("Why Does YTZStrap Need This?") on each Security & Transparency page and on Launches answers What, Why, Stored?, Uploaded? and Encrypted? for ROBLOSECURITY, Graphics Assignment, Launch History, the Network Viewer, Privacy Mode and more.

### Notes
- No new background service. The trust pages refresh only while they are open, and the logs are small, local files in `StrapData` (`launch_history.jsonl`, `network_activity-*.jsonl`, `data_access.json`).
- The sidebar is 4 px wider and its buttons 4 px shorter, so the twelve sections fit in the same window size.
