YTZStrap
Roblox multi-account launcher, bootstrapper, gaming optimisation suite, diagnostics platform and performance intelligence tool. Built by YTZ / Cooper_jason.

YTZStrap is an open-source Windows application focused on Roblox account management, launching, performance optimisation, diagnostics, maintenance and transparency.

Features include:

Multi-account management
Solo Strap & Multi-Alt modes
Multiple launch methods
FastFlag management
Performance Intelligence
Windows & gaming optimisation
GPU optimisation and graphics management
Diagnostics & maintenance
Repair & backup systems
Health monitoring
Launch compatibility tools
Privacy & transparency features
Core Principles
Performance Through Measurement
YTZStrap focuses on measurable improvements rather than placebo optimisations.

Trust Through Transparency
Users should understand what YTZStrap accesses, stores, changes and transmits.

Backup Before Modification
Supported changes are backed up before being applied.

Restore Before Optimisation
Supported changes should be reversible and recoverable.

Transparency & Security
YTZStrap is designed around transparency.

What YTZStrap May Access
✅ Roblox installation files

✅ Roblox logs

✅ Roblox authentication cookies (for account-management features)

✅ Windows gaming settings

✅ GPU and hardware information

✅ Performance metrics

✅ Roblox account information required for supported features

What YTZStrap Does NOT Access
❌ Discord tokens

❌ Browser passwords

❌ Browser autofill data

❌ Microsoft account credentials

❌ Personal documents

❌ Desktop files

❌ Email accounts

❌ Personal photos or unrelated user data

Roblox Authentication Cookies
YTZStrap uses Roblox authentication cookies for supported account-management features such as:

Multi-account management
Account verification
Roblox API authentication
Authentication cookies are:

✅ Stored locally

✅ Protected using Windows DPAPI encryption

✅ Never displayed in full

✅ Scrubbed from diagnostics and exports

✅ Never intentionally uploaded by YTZStrap

Open Source
YTZStrap is released under GPL-3.0.

Anyone can:

Review the source code
Audit how authentication works
Verify what data is stored
Verify what data is transmitted
Build the project themselves
Users should never need to rely on trust alone.

AI-Assisted Development
YTZStrap is developed using AI-assisted tooling alongside traditional software development.

AI assists with:

Feature implementation
Refactoring
Documentation
Code review
Roadmap planning
Project direction, architecture, testing, release management, quality control and publishing decisions are managed by YTZ / Cooper_jason.

All public releases are reviewed before publication.

Future Direction
YTZStrap's future is built around three pillars:

Performance
Compatibility
Transparency
The planned v3.0 Transparency Update expands:

Security Audits
Network Activity Visibility
Data Access Reporting
Transparency Reports
Privacy Controls
System Change Tracking
Trust Through Transparency
See Everything.
Hide Nothing.
Verify Everything.

## v3.0: Trust Through Transparency

- **Trust Through Transparency (v3.0):** a new **Security & Transparency** section with Privacy Mode, a Security Audit and Transparency Score, a Network Activity Viewer, a Data Access Viewer and a System Change Ledger. **Appearance > Launches** adds Launch History, success statistics and a Live Launch Monitor.
- **Launch methods (v2.8–v3.0):** **Enhanced** (default) gives the full YTZStrap experience. **RobloxPlayerBeta Launch** gives maximum third-party compatibility and is the closest to normal Roblox: in its default **Compatibility Mode**, the stock client runs exactly as Roblox started it, with no window renaming, no Fullscreen edit to Roblox's settings file and no tuning, memory trim, timer or affinity changes. **Compatibility + Tuning** keeps the performance systems but still leaves the window and Roblox's settings alone. **Standard Launch** gives the official Roblox launcher experience. Appearance > Launch Method shows a matrix of exactly what differs between them.

### Privacy, security & transparency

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

YTZStrap is not affiliated with, endorsed by, sponsored by or associated with Roblox Corporation.

"Roblox" is a trademark of Roblox Corporation.

YTZStrap is an independent open-source community project developed by YTZ / Cooper_jason.
