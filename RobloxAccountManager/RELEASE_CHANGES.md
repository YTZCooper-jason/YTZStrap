## What's new

### Presets tab
- A new **Presets** item in the sidebar, in both Solo Strap and Multi-Alt, with 1-click cards. Each card has a plain-English description, tags, a status pill and an **Apply Preset** button:
  - **Pure Performance & Low Latency (Competitive Pro):** Solo Game Boost, the Competitive Clean flags (D3D11, no MSAA, no grass) with Voxel lighting, the Pure Void Black sky, a crisp neon Shift-Lock crosshair and Competitive Clarity audio.
  - **Potato Mode for All Alts:** Potato textures and the minimal Multi-Alt Potato flags for Alt / Farm launches, Auto Eco-Purge (400 MB cap, Efficiency Mode, Eco cores), muted background alts and 2x2 / grid tiling after a group launch. Your Main / Solo account stays at full speed.
  - **Maximum Graphics & Visuals:** full-resolution textures, the Ultra Visuals flags with Future lighting and Ultra textures, the Midnight Nebula sky, YTZ Gold UI & logo sync, and Solo Game Boost.
  - **AFK Grind & Auto-Recovery:** Anti-AFK jump loop with random jitter, Auto-Rejoin, the frozen-game watchdog, Auto-Cycle every 240 minutes and muted background alts.
  - **Clean Vanilla Safe Mode:** vanilla textures, sky, fonts, crosshair and sounds, and strict allowlist-only flags. Your YTZ Gold theme and window names are kept.
  - **Laptop & Battery Saver:** a 60 FPS cap, Voxel lighting, balanced textures, Solo Game Boost off and Auto Eco-Purge on.
- A **Current Preset** pill shows at the top of the Presets page and on Solo Home. The Solo Home "Beginner Presets" menu lists the new presets too.

### Low-latency Solo engine
- **Solo Game Boost** is on by default, with a switch on Solo Home and on the new **Low Latency & Network** page. While a Solo / Main client runs, it gets:
  - High priority, with Windows power throttling (EcoQoS) switched off for the game process.
  - A 1 ms Windows timer, released as soon as the game closes or YTZStrap exits.
  - One gentle memory trim 25 s after launch, never mid-game.
  - Alts are never boosted, and `--no-background-tune` turns all of this off.
- **Live server ping:** YTZStrap reads the game server's address from Roblox's own log and times a TCP handshake to it every 5 s, off the UI thread with a 1.5 s timeout. It shows your real ping (e.g. `18 ms (Sydney, AU)`). If the server filters it, Roblox's server-list average is shown instead.
- **Server age:** a lower-bound estimate from when YTZStrap first saw the server (server lists, joins and your session history), labelled "Likely fresh" or "Older server".
- **DNS Latency Benchmark:** times Roblox host-name lookups on your current DNS, Cloudflare (1.1.1.1), Google (8.8.8.8) and Quad9 (9.9.9.9), and explains how to switch. Nothing is changed for you.
- **Windows Network Check (read only):** Wi-Fi vs cable, NetworkThrottlingIndex, SystemResponsiveness and Nagle, each with clear instructions.

### HUD & Solo Home
- **F9 HUD:** shows live ping, region, server age, Solo Boost status (BOOST ON) and the session timer. New opacity (50–100%) and Compact / Standard scale controls are on the Sessions page.
- **Reconnect Server** on Solo Home, next to Hop to New Server and Snipe: rejoins the exact PlaceId + JobId of your current or last session. An open client of the same account is closed first.
- **Competitive Clarity** sound preset in Sound Pack Studio: crisp, instant hit and damage cues with quiet movement audio.
- **Solo Strap is now the default on fresh installs.** A saved mode is always kept.
