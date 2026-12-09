## What's new

### Isolated YTZStrap client
- YTZStrap now runs its own copy of Roblox: the newest stock version is cloned to `%LocalAppData%\YTZStrap\Client\version-xxxx`. Large binaries are NTFS hardlinks (a plain copy if hardlinks are not possible). `content`, `ExtraContent`, `PlatformContent` and `ClientSettings` are real copies.
- FastFlags, mods, skybox, the UI theme, loading screen, fonts, crosshair, cursors, sounds and the Potato Stripper are applied **only to that copy**. The stock Roblox folder, Roblox's own launcher and its updates always see 100% vanilla files.
- Every YTZStrap launch starts the isolated client: Solo, Multi-Alt, Squad Routines, the Server Sniper and browser `roblox-player:` links. When a new Roblox version arrives it is cloned automatically and older copies are pruned (never one that is running).
- One-time clean-up: on the first start, YTZStrap offers to restore anything v1.8 changed in the stock folder from its SHA-256-verified backups. You can run it any time from Client Health > **Clean Stock Roblox**.
- The uninstaller deletes `%LocalAppData%\YTZStrap\Client` and gives `roblox-player:` back to stock Roblox.

### Solo launches are always Main
- Every client a Solo launch starts is protected as Main: Solo Home, pinned experiences, the hopper/sniper, browser links in Solo mode and the cookie-less default client. Eco-Purge, the process tuner, auto-minimize, tiling and auto-mute never touch it.
- The Live Clients grid marks it with a gold **★ MAIN** badge.

### Fixed: cursor freezing / hitching
- The tuner, eco pass and auto-mute timers now do their Win32 and audio work off the UI thread. Window-title queries time out after 100 ms instead of waiting on a busy game window.
- No affinity change, working-set trim or audio sweep runs in the first seconds after you switch windows.
- Custom cursors (ArrowCursor, ArrowFarCursor, MouseLockedCursor) are always written at Roblox's exact size (64x64 / 32x32) as 32-bit RGBA PNGs. This covers Mods quick slots, the crosshair designer and the UI tint.

### New
- **Join Friend / Player:** type `@username` (or a UserId or profile link) into Quick-Join, or use Accounts ▾ > Join Friend / Player…. YTZStrap finds the player through Roblox's Users and Presence APIs and joins their server. When Roblox does not share the server, it uses Roblox's own follow join.
- **Per-Game Profiles:** bind a Flag Pack, Skybox and Color Theme to a PlaceId (Render & Profiles > Game Profiles…, saved in `StrapData\game_profiles.json`). They switch on automatically when that game launches, including from browser links.

> Updating from v1.8: on the first start YTZStrap prepares its client copy (a few seconds; hardlinks use almost no extra disk space) and asks once whether to clean the stock Roblox folder.
