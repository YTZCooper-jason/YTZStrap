# YTZStrap

**Roblox multi-account launcher, FastFlag engine and bootstrapper. Built by YTZ / Cooper_jason.**

[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/YTZCooper-jason/YTZStrap)](https://github.com/YTZCooper-jason/YTZStrap/releases/latest)

**Repository:** https://github.com/YTZCooper-jason/YTZStrap  ·  **Download:** https://github.com/YTZCooper-jason/YTZStrap/releases/latest

> Copyright (C) 2026 YTZ / Cooper_jason. YTZStrap is free software under the
> [GNU General Public License v3.0](LICENSE). If you fork or modify it, your version
> **must stay open source under GPL-3.0** and **must keep the credit "Built by YTZ / Cooper_jason"**
> in the LICENSE, this README, the source, and the in-app About page. See
> [License and credit](#license-and-credit).

---

## Features

- **Two modes:** Solo Strap (one account, Bloxstrap-style) and Multi-Alt Manager (many accounts at once).
- **FastFlag engine:** allowlisted FastFlag profiles, a config watchdog, Flag Packs, Safe Mode and a dry-run preview.
- **Bootstrapper:** can handle `roblox-player:` links, so **Play** on Roblox.com launches through YTZStrap with your profile and mods.
- **Mods & textures:** content mods, skyboxes, cursor and sound slots, the Potato Texture Stripper and the Roblox UI tint. Every change is backed up with SHA-256 checks and can be restored to vanilla.
- **Fonts & crosshair (v1.6):** swap Roblox's UI fonts for Segoe UI, Consolas, Calibri, Arial Rounded or your own .ttf, and design a shift-lock reticle (Dot, Cross, Ring, Diamond) in any color. Both restore to vanilla in one click.
- **Sound Pack Studio:** built-in presets are real Ogg Vorbis files; your own .ogg files work in all 8 slots.
- **Squad Routines (v1.6):** one click launches a group, tiles the windows, mutes the alts and starts Anti-AFK.
- **Smart Server Sniper (v1.6):** player-count range, preferred region, and skipping servers you joined in the last 24 hours.
- **Account status (v1.6):** Cookie Health, account age, Premium and last-played pills on every account.
- **.ytzpack (v1.6):** share your theme, sky, loading screen, crosshair, font and safe flag pack as one file. Accounts, cookies and webhooks are never included.
- **Self-healing theme (v1.7):** switching colors (e.g. Teal → Gold) automatically strips old icon-font color tables and neutralizes previously tinted UI art before the new color is applied. Repair / Reset Theme Cache stays as a manual fallback.
- **Full vanilla uninstall (v1.7):** uninstalling restores the UI theme, sky, loading screen, fonts, crosshair and cursors, sounds, potato textures and FastFlags, and gives `roblox-player:` back to Roblox. If Roblox is open it offers **Close Roblox & Restore Vanilla Files**.
- **Crash log (v1.7):** unexpected errors are saved to `StrapData\crash.log` with personal paths removed.
- **Safe self-update (v1.8):** "Launch Now" closes YTZStrap first; a small hidden helper then verifies the SHA-256 again, swaps in `Updates\YTZStrap-update.exe` and starts the new version, so the running program file is never replaced while it is open.
- **Flicker-free launches (v1.8):** the HUD sets "always on top" once instead of every second, the browser-launch splash steps aside as soon as Roblox starts, and window branding waits 20 s after a client starts and never repeats the same title or icon change.
- **Isolated YTZStrap client (v1.9):** YTZStrap clones the newest Roblox version into `%LocalAppData%\YTZStrap\Client\version-xxxx` (NTFS hardlinks for the big binaries, real copies of the content folders) and applies FastFlags, mods, sky, theme, fonts, crosshair and sounds only there. The stock Roblox folder, Roblox's own launcher and its updates always stay 100% vanilla. Old copies are pruned, and a one-time clean-up (also under Client Health > **Clean Stock Roblox**) restores anything v1.8 changed in stock.
- **Solo launches are always Main (v1.9):** every client a Solo launch starts (Solo Home, pins, the hopper/sniper, browser links in Solo mode, the cookie-less default client) is protected: Eco-Purge, the tuner, auto-minimize, tiling and auto-mute never touch it. The Live Clients grid marks it with a gold **★ MAIN** badge.
- **Smooth cursor (v1.9):** timer work (tuner, eco pass, auto-mute, window queries) runs off the UI thread, window queries time out after 100 ms on a busy game window, no affinity change, trim or audio sweep runs right after you switch windows, and every cursor texture keeps Roblox's exact size (64x64 / 32x32) as a 32-bit RGBA PNG.
- **Join Friend / Player (v1.9):** type `@username` (or a UserId / profile link) into Quick-Join, or use Accounts ▾ > Join Friend / Player…. YTZStrap finds the player with Roblox's Users and Presence APIs and joins their server.
- **Per-Game Profiles (v1.9):** bind a Flag Pack, Skybox and Color Theme to a PlaceId (Render & Profiles > Game Profiles…, saved in `StrapData\game_profiles.json`). They switch on automatically when that game launches.
- **Windows Optimization tab (v2.1):** six standard, documented Windows tweaks in both modes, each with a live Optimized / Windows Default pill: network throttling off (NetworkThrottlingIndex 0xffffffff, SystemResponsiveness 10), Nagle batching off on active IPv4 adapters (TcpNoDelay / TcpAckFrequency 1), MMCSS Games task high GPU / CPU / I/O priority, Win32PrioritySeparation 38, background Game DVR capture off, and the Ultimate / High Performance power plan. These change Windows only: no Roblox file, memory or packet is touched.
- **Consent, backup and 1-click restore (v2.1):** a consent dialog lists every change and needs your agreement, then Windows asks for Administrator (UAC) approval once. Your original values (including whether each existed) and power plan are saved to `StrapData\windows_system_backup.json` first; **Restore Windows Defaults**, or uninstalling YTZStrap, puts every one back exactly.
- **Native elevated optimizer (v2.2):** Apply and Restore now run YTZStrap.exe itself with Administrator rights (`--win-opt-apply` / `--win-opt-restore`), writing the registry with .NET and calling `powercfg.exe` directly: no PowerShell. Every step is guarded, so pressing **Optimize Windows for Gaming (Admin)** again is safe, reuses an existing Ultimate Performance plan instead of creating duplicates, and never closes the window. With all six active the button reads **Re-Apply Windows Optimization (Admin)**.
- **One clean version on disk (v2.2):** after an update or install, the previous `YTZStrap.exe.old`, any leftover `Updates\` files and older `YTZStrap-v*.Installer.exe` files in your Downloads folder are deleted right away.
- **Health Dashboard (v2.3):** a new sidebar page in both modes with a live **0-100 health score** (90-100 Excellent, 75-89 Good, 50-74 Needs Attention, 0-49 Poor) and colour-coded checks: power plan, Game Mode, timer resolution, RAM and uptime; the Roblox process, your protected Main client, its priority, EcoQoS and Solo Boost; DNS profile, live ping and connection; and the active profile, theme sync, isolated client, last Windows optimization and version. Every check is read-only, hover any row for the details and the recommended fix, and it only polls while the page is open.
- **Repair Wizard & Auto Heal (v2.4):** **Health & Diagnostics > Repair Wizard** lists every active issue with its severity, description, recommended fix and whether YTZStrap can repair it. **Fix Selected Issue** and **Fix All Safe Issues** use YTZStrap's own tools only (Solo Game Boost's timer and priority, Roblox UI theme sync, the isolated client); Windows Optimization repairs always ask first and go through Windows' UAC prompt. The optional **Automatically Repair Safe Issues** (Auto Heal) repairs each safe issue at most once a day and never switches a setting back on. Every repair is kept in a local history (StrapData\repair_history.json): no telemetry, no cloud sync.
- **Diagnostics & Maintenance (v2.5):** the sidebar section is now **Health & Diagnostics** with four pages. **Diagnostics** shows current health, the last hour's best / worst / average score and trend, graphs of the health score and repair activity, recent issues and repairs, and repair analytics. **Maintenance** adds scheduled maintenance (Disabled, Run at Startup, Daily, Weekly: health scan, diagnostics refresh, safe repairs with Auto Heal's limits, report), smart recommendations (reason, severity, suggested action; local rules only), and health snapshots you can save, load and compare. **Export Diagnostic Package** saves `YTZStrap-Diagnostic-Package-YYYYMMDD-HHMMSS.zip` with user and machine names, file paths and IP addresses removed. Nothing is uploaded.
- **Quality & History (v2.6):** a **History** page (Health & Diagnostics) shows Day / Week / Month health and repair trends from what is already stored on this PC (the live hour, saved snapshots, maintenance runs and the repair history). Recommendations now say how many score points each issue costs, are grouped by area and ordered by severity and impact. Health checks are lighter (one network scan per sample, background checks every 5 minutes), damaged settings and history files are kept as `.damaged` copies instead of being silently replaced, keyboard focus is easier to see, and new installs get a short Welcome.
- **Always opens when clicked (v2.2):** starting YTZStrap while it is already running brings the existing window to the front, even from the tray. If that instance is frozen and doesn't answer within 1.5 s, it is closed and the new one starts.
- **Presets tab (v2.0):** 1-click cards in both modes: Pure Performance & Low Latency (Competitive Pro), Potato Mode for All Alts, Maximum Graphics & Visuals, AFK Grind & Auto-Recovery, Clean Vanilla Safe Mode and Laptop & Battery Saver. A "Current Preset" pill shows on the Presets page and Solo Home.
- **Solo Game Boost (v2.0, on by default):** your Solo / Main game gets High priority, no Windows power throttling (EcoQoS) and a 1 ms Windows timer while it runs, plus one gentle memory trim 25 s after launch (never mid-game). Alts are never boosted.
- **Live server ping & server age (v2.0):** a TCP handshake to the game server every 5 s shows your real ping (e.g. `18 ms (Sydney, AU)`), falling back to Roblox's server-list average when the server filters it. The server age is a lower bound from when YTZStrap first saw that server.
- **Low Latency & Network page (v2.0):** a DNS benchmark (your DNS vs Cloudflare, Google and Quad9) and a read-only check of Wi-Fi vs cable, NetworkThrottlingIndex and Nagle, with instructions. Nothing is changed for you.
- **Upgraded F9 HUD (v2.0):** live ping, region, server age, boost status and session timer, with 50-100% opacity and a Compact / Standard scale.
- **Reconnect Server (v2.0):** rejoins the exact PlaceId + JobId of your current or last session from Solo Home.
- **Competitive Clarity sounds (v2.0):** crisp, instant hit and damage cues with quiet movement audio, in Sound Pack Studio.
- **Solo Strap by default (v2.0):** fresh installs start in Solo Strap; a saved mode is always kept.
- **Multi-account tools:** staggered group launch, Quick-Join, window grids, Auto-Rejoin, Anti-AFK, a process tuner, server tracking, Discord Rich Presence and webhook alerts.
- **Install and updates:** a single-file exe, a step-by-step first-run installer, a clean uninstaller, and an opt-in updater: a gold banner tells you about a new release, and nothing downloads until you choose to.
- **Trust Through Transparency (v3.0):** a new **Security & Transparency** section with Privacy Mode, a Security Audit and Transparency Score, a Network Activity Viewer, a Data Access Viewer and a System Change Ledger. **Appearance > Launches** adds Launch History, success statistics and a Live Launch Monitor. See [Privacy, security & transparency](#privacy-security--transparency).
- **Launch methods (v2.8–v3.0):** **Enhanced** (default) gives the full YTZStrap experience. **RobloxPlayerBeta Launch** gives maximum third-party compatibility and is the closest to normal Roblox: in its default **Compatibility Mode**, the stock client runs exactly as Roblox started it, with no window renaming, no Fullscreen edit to Roblox's settings file and no tuning, memory trim, timer or affinity changes. **Compatibility + Tuning** keeps the performance systems but still leaves the window and Roblox's settings alone. **Standard Launch** gives the official Roblox launcher experience. Appearance > Launch Method shows a matrix of exactly what differs between them.

## Privacy, security & transparency

YTZStrap is built so you never have to take its word for anything. Every claim below can be checked in the app, under **Security & Transparency**.

**Never collected:** Discord tokens, browser passwords, browser autofill, Microsoft account credentials, personal files, documents or email contents. **No telemetry, no analytics uploads, no hidden reporting.**

| What | How it is handled |
|---|---|
| Roblox cookies (`.ROBLOSECURITY`) | Only for accounts you add. Encrypted with Windows DPAPI for your Windows account, plus an optional AES-256-GCM password lock (PBKDF2, 600,000 rounds). Sent only to roblox.com, to get a one-time login ticket for each launch you start. |
| Hosts contacted | Roblox (launch, accounts, servers, thumbnails); GitHub (update check, and the download only after **Update Now**); and, only when you turn them on, ipinfo.io (server region), Discord (webhooks) and public DNS resolvers (DNS Benchmark). Every request is listed in **Network Activity**, which records host, feature, method, status, duration and size, and never cookies, headers, tokens or bodies. |
| Files kept | All next to the exe and in `StrapData`, listed with size, purpose and protection in **Data Access**. Histories hold aliases and places, never cookies or tickets. |
| Data read | Roblox's install folder and logs, process names, the registry entries it manages, GPU information and Windows performance counters, each listed with why and when in **Data Access**. Never Roblox's memory. |
| Changes made | Windows settings, Roblox's GPU preference, the `roblox-player:` handler, the client copy and the install. Each one is listed in the **System Change Ledger** with **Restore This Change**, and the original is saved first. **Preview Uninstall** shows exactly what Uninstall puts back. |
| Reports | Diagnostic packages and the **Transparency Report** (`Transparency_Report.md` / `.html`) are made only when you ask and saved where you choose. They are scrubbed of user and machine names, paths, IP addresses, cookies and tokens, and account and place names are masked. |

- **Privacy Mode** is one switch. It turns off Discord Rich Presence, webhooks, ipinfo.io lookups, the automatic update check and the public DNS tests, and hides aliases, usernames, place names, JobIds and server IPs on screen. While it is on, any request to a host other than Roblox is blocked and listed. Turning it off restores every setting exactly.
- **Security Audit** checks cookie encryption, password lock strength, backup and restore integrity, folder permissions, release integrity (SHA-256 against the published release), the link handler and documented-host compliance. Each check is Pass, Warning or Failure, with a recommendation. The audit fails if the app ever contacts an undocumented host or keeps an undocumented file. The **Transparency Score** (0-100) summarizes what you can see and verify.
- The **Transparency** and **Privacy** pages are generated from the same host and file lists the code uses, so the documentation cannot drift from what the app does.

## Download and install

1. Download **`YTZStrap-v<version>.Installer.exe`** (for example `YTZStrap-v2.6.Installer.exe`) from the
   [latest release](https://github.com/YTZCooper-jason/YTZStrap/releases/latest). It's a single
   standalone file, and you **don't need to install .NET**.
2. Run it. On the first run the installer offers to:
   - install to `%LocalAppData%\YTZStrap\YTZStrap.exe` for your Windows user only (no admin needed),
   - add Start Menu and Desktop shortcuts,
   - register the `roblox-player:` handler so that Play on Roblox.com opens YTZStrap,
   - copy accounts and settings that are next to the downloaded exe.
3. **Install** shows each step as it happens: creating the folder, installing the exe, registering
   `roblox-player:` and creating the shortcuts. When it's done you choose **Launch YTZStrap** or **Close**.
   YTZStrap also appears in **Settings > Apps > Installed apps**. The installed file is always
   `YTZStrap.exe`, so shortcuts and the `roblox-player:` link keep working across updates.

### Portable mode

Choose **Run Portable** in the installer, or start `YTZStrap.exe --portable`. YTZStrap then runs
from its own folder and keeps all its data there. A `YTZStrap.portable` file in that folder stores
this choice. Delete that file to see the installer again.

### Uninstall

You can uninstall in two ways: **About > Updates & Install > Uninstall YTZStrap**, or
**Settings > Apps > YTZStrap > Uninstall**. The uninstaller works in this order:

1. **It restores vanilla Roblox first.** Modded textures, sounds, fonts, the crosshair, the skybox and the Roblox UI tint
   come back from their verified backups, and the `ClientAppSettings.json` file that YTZStrap wrote
   is removed.
2. It gives `roblox-player:` back to Roblox and removes the shortcuts and the Apps & features entry.
3. It deletes `YTZStrap.exe`. Your accounts, settings and backups are kept unless you tick
   *Also delete my accounts, settings and backups*.

If some Roblox files can't be restored (for example because Roblox is still running), the
uninstaller stops and asks you first. It never deletes the backups those files still need.

## Updates

YTZStrap checks https://github.com/YTZCooper-jason/YTZStrap/releases out of the box. You can point it at
another repository (a fork) on **About > Updates & Install**. It never downloads or restarts anything
on its own:

1. On startup (you can turn this off), or when you press **Check for Updates**, it reads the latest
   **published** release. Drafts and pre-releases are skipped.
2. When that release is newer, a gold banner appears across the top of the window:
   *New Update Available: YTZStrap vX.Y is ready — [View & Update] [Later]*. The Updates card is
   highlighted too.
3. **View & Update** opens the update window. It shows *Current → Available*, the release notes, and
   **Download & Update**, which runs these steps with a progress bar (percentage, MB and MB/s):
   1. connecting to GitHub Releases,
   2. downloading `YTZStrap-vX.Y.Installer.exe`,
   3. verifying its size, its Windows program header and its SHA-256 (against the digest GitHub
      publishes for the asset, when there is one),
   4. staging it in `Updates\` next to the exe.
4. **Launch YTZStrap vX.Y Now** swaps it in for `YTZStrap.exe` and restarts. **Close & Launch Later**
   keeps it staged, and the banner offers it again. **Skip This Version** hides that release from the
   startup check.

YTZStrap sends GitHub no account data, just the release request with the user agent
`YTZStrap-Updater/<version>`.

## Building from source

You need the .NET 10 SDK on Windows. Run this in the `RobloxAccountManager` project folder:

```powershell
dotnet build                 # debug build
dotnet build -c Release --no-incremental   # must report 0 warnings, 0 errors
dotnet publish -c Release                   # bin\Release\net10.0-windows\publish\YTZStrap.exe
```

The publish step makes one self-contained `YTZStrap.exe` (`PublishSingleFile`, `SelfContained`,
`win-x64`). The .NET runtime, Windows Forms and the WebView2 loader are bundled inside it.

When you run the app from Visual Studio with the debugger attached, it runs in place without the
installer.

### Publishing a release (so the updater finds it)

1. Bump `<Version>`, `<AssemblyVersion>`, `<FileVersion>` (`2.6.0.0`) and `<InformationalVersion>`
   (`2.6`) in `RobloxAccountManager.csproj`. Every title, badge, the installer, the updater and the
   tray read the version from there.
2. Run `dotnet publish -c Release`. Besides the normal publish folder, this writes
   `YTZStrap-v2.6.Installer.exe` to `Desktop\YTZStrap-Release\` and `OneDrive\Desktop\YTZStrap-Release\`,
   and removes older `YTZStrap*.exe` files there. It also writes a ready-to-paste `RELEASE_NOTES.md`
   next to it: the version header, the changes from `RELEASE_CHANGES.md` (edit that file before each
   release), the file size and SHA-256, and installation instructions. (Change the folders with
   `-p:YtzReleaseExportDirs="<a>;<b>"`, or turn this off with `-p:YtzSkipReleaseExport=true`.)
3. Create a release on https://github.com/YTZCooper-jason/YTZStrap/releases/new tagged **`v2.6`**
   and attach **`YTZStrap-v2.6.Installer.exe`**. The updater accepts any `.exe` asset whose name starts with
   `YTZStrap`. Paste `RELEASE_NOTES.md` as the release description: YTZStrap shows it in the update window.

## Command-line options

| Option | What it does |
|---|---|
| `--portable` | Runs from the exe's folder without the installer. |
| `--uninstall` | Opens the uninstaller (this is what Apps & features uses). |
| `--solo` / `--multialt` | Starts in Solo Strap or Multi-Alt Manager mode. |
| `--no-background-tune` | Never changes running Roblox clients and never launches Roblox (for automated checks). |
| `--layout-audit=<folder>` | Screenshots and checks every page, writes a report and exits. |
| `--win-opt-apply "<backup.json>"` / `--win-opt-restore "<backup.json>"` | Internal (v2.2): the elevated Windows Optimization helper the app starts itself through UAC. No window; it only accepts `windows_system_backup.json` and only writes the six documented Windows settings. |

## License and credit

**YTZStrap: Built by YTZ / Cooper_jason. Copyright (C) 2026 YTZ / Cooper_jason.**

This program is free software. You can redistribute it and/or modify it under the terms of the
**GNU General Public License v3.0** as published by the Free Software Foundation. It is
distributed WITHOUT ANY WARRANTY. See [LICENSE](LICENSE) for the full text.

The license includes these additional terms (GPL-3.0 section 7):

- **Keep the credit.** The attribution "Built by YTZ / Cooper_jason" and the copyright notice must
  stay intact in the LICENSE, this README, the source files that carry it, and the in-app About
  page (including its License page). You may add your own credit next to it, but you may not
  remove or replace it.
- **Stay open source.** Every fork, modification or derivative work you distribute must be
  licensed as a whole under GPL-3.0, with its complete source code available.
- **Mark your changes.** A modified version must be clearly marked as changed. It must not claim to
  be the original YTZStrap or to be endorsed by YTZ / Cooper_jason.

YTZStrap isn't affiliated with, endorsed by or sponsored by Roblox Corporation. "Roblox" is a
trademark of Roblox Corporation.
