// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>v1.3: what the GitHub Releases check found.</summary>
public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string Repository,
    string CurrentVersion,
    string? LatestVersion,
    string? TagName,
    string? ReleaseName,
    string? ReleaseNotes,
    string? ReleaseUrl,
    DateTimeOffset? PublishedAt,
    string? AssetName,
    string? AssetUrl,
    long AssetSize,
    string? AssetSha256,
    string Message);

/// <summary>v1.5: bytes received so far and the expected total (0 when GitHub did not say).</summary>
public readonly record struct DownloadProgress(long Bytes, long Total);

/// <summary>v1.5: a downloaded, SHA-256 verified update that waits in the Updates folder until the user launches it.</summary>
public sealed record StagedUpdate(string Version, string FilePath, string Sha256, long Size, string? ReleaseUrl, string? ReleaseNotes);

/// <summary>
/// v1.3, reworked in v1.5: the opt-in updater, backed by GitHub Releases.
///
/// 1. Check: GET https://api.github.com/repos/&lt;owner&gt;/&lt;repo&gt;/releases/latest (no token,
///    so the public 60 requests/hour limit applies; drafts and pre-releases are never offered).
///    The repository is YTZCooper-jason/YTZStrap unless the user set another one. The tag
///    ("v1.6" or "1.6") is compared with AppBrand.Version. The asset is YTZStrap-v&lt;version&gt;.exe,
///    else YTZStrap.exe, else any .exe whose name starts with YTZStrap.
/// 2. Nothing happens on its own: the app shows a banner, and only "View &amp; Update" opens
///    UpdateProgressForm, which downloads to the Updates folder next to the exe, verifies the
///    size, the MZ header and the SHA-256 (GitHub's published digest when there is one), and
///    stages the file as Updates\YTZStrap-v&lt;version&gt;.exe with Updates\staged.json.
/// 3. Only "Launch YTZStrap vX.Y Now" swaps it in: the running YTZStrap.exe (for the installed
///    copy %LocalAppData%\YTZStrap\YTZStrap.exe, so shortcuts and roblox-player: keep working)
///    becomes YTZStrap.exe.old, the staged file takes its name, and it is started with
///    --updated-from=&lt;pid&gt;. "Close &amp; Launch Later" leaves the staged file where it is.
///
/// Nothing is sent to GitHub except the request itself (User-Agent "YTZStrap-Updater/&lt;version&gt;").
/// </summary>
public static class UpdateManager
{
    /// <summary>v1.5: the official repository, used whenever the user has not set another one.</summary>
    public const string DefaultGitHubRepo = "YTZCooper-jason/YTZStrap";

    public const string UpdatedFromArgument = "--updated-from=";

    private const string DownloadSuffix = ".download";
    private const string PartSuffix = ".part";
    private const string OldSuffix = ".old";
    public const string StagedExeName = "YTZStrap-update.exe"; // v1.8
    private const string SwapScriptName = "ytz-swap.ps1";       // v1.8
    private const string SwapLogName = "update-swap.log";       // v1.8
    private const string StagingFolderName = "Updates";
    private const string StagedManifestName = "staged.json";

    private static readonly Regex RepoPattern = new(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(NetworkActivityHandler.Wrap(new SocketsHttpHandler // v3.0: Network Activity
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        }, TrustCatalog.FeatureUpdates))
        {
            Timeout = Timeout.InfiniteTimeSpan // Per request (CancellationToken) instead.
        };

        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("YTZStrap-Updater", AppBrand.Version));
        return client;
    }

    public static string ExecutablePath => Environment.ProcessPath ?? Application.ExecutablePath;

    /// <summary>v1.5: Updates\ next to the exe (same volume, so launching the update is a rename).</summary>
    public static string StagingFolder => Path.Combine(Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory, StagingFolderName);

    /// <summary>v1.5: "YTZStrap-v1.6.exe", the release asset and staged file name for a version.</summary>
    public static string ReleaseExeName(string version) => Path.GetFileNameWithoutExtension(AppBrand.ExeName) + "-v" + version + ".exe";

    /// <summary>v1.6: "YTZStrap-v1.6.Installer.exe", the name published releases use (preferred asset).</summary>
    public static string ReleaseInstallerName(string version) => Path.GetFileNameWithoutExtension(AppBrand.ExeName) + "-v" + version + ".Installer.exe";

    // =====================================================================
    // Repository slug
    // =====================================================================

    /// <summary>
    /// "owner/repo" from what the user pasted: owner/repo, github.com/owner/repo,
    /// https://github.com/owner/repo(.git)(/releases...). Null when it is not a GitHub repository.
    /// </summary>
    public static string? NormalizeRepository(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        string text = input.Trim().Trim('"', '\'', '<', '>');

        int host = text.IndexOf("github.com", StringComparison.OrdinalIgnoreCase);
        if (host >= 0)
        {
            text = text[(host + "github.com".Length)..];
        }

        text = text.TrimStart('/', ':');

        string[] parts = text.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;

        string owner = parts[0];
        string repo = parts[1];
        int cut = repo.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) repo = repo[..cut];
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repo = repo[..^4];

        string slug = owner + "/" + repo;
        return RepoPattern.IsMatch(slug) ? slug : null;
    }

    /// <summary>v1.5: the repository to use: the user's own one when set, else YTZCooper-jason/YTZStrap.</summary>
    public static string EffectiveRepository(string? configured) => NormalizeRepository(configured) ?? DefaultGitHubRepo;

    public static string RepositoryUrl(string repository) => "https://github.com/" + repository;

    public static string ReleasesPageUrl(string repository) => RepositoryUrl(repository) + "/releases";

    // =====================================================================
    // Versions
    // =====================================================================

    /// <summary>"v1.4", "1.4.2", "YTZStrap-v1.4" -> 1.4 / 1.4.2. Null when no version is in it.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        Match match = Regex.Match(text, @"(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?", RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        int Part(int i) => match.Groups[i].Success && int.TryParse(match.Groups[i].Value, out int v) ? v : 0;
        return new Version(Part(1), Part(2), Part(3), Part(4));
    }

    public static Version CurrentVersion => ParseVersion(AppBrand.Version) ?? new Version(0, 0, 0, 0);

    public static string Short(Version version)
    {
        if (version.Revision > 0) return version.ToString(4);
        if (version.Build > 0) return version.ToString(3);
        return version.ToString(2);
    }

    // =====================================================================
    // Check
    // =====================================================================

    public static async Task<UpdateCheckResult> CheckAsync(string? repositoryInput, CancellationToken ct = default)
    {
        string current = AppBrand.Version;
        string repository = EffectiveRepository(repositoryInput);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + repository + "/releases/latest");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using HttpResponseMessage response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Fail(repository, current,
                    "No published release found for " + repository + " yet (or the repository is private or misspelled).");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return Fail(repository, current, "GitHub rate limit reached (60 checks per hour without sign-in). Try again later.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Fail(repository, current, "GitHub answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
            }

            string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return ParseRelease(repository, current, json);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(repository, current, "GitHub did not answer within 20 seconds.");
        }
        catch (HttpRequestException ex)
        {
            return Fail(repository, current, "Could not reach GitHub: " + ex.Message);
        }
        catch (JsonException)
        {
            return Fail(repository, current, "GitHub sent a release that could not be read.");
        }
    }

    private static UpdateCheckResult ParseRelease(string repository, string current, string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string? tag = GetString(root, "tag_name");
        string? name = GetString(root, "name");
        string? body = GetString(root, "body");
        string? url = GetString(root, "html_url");
        DateTimeOffset? published = root.TryGetProperty("published_at", out JsonElement p) && p.ValueKind == JsonValueKind.String &&
                                    DateTimeOffset.TryParse(p.GetString(), out DateTimeOffset when) ? when : null;

        Version? latest = ParseVersion(tag) ?? ParseVersion(name);
        if (latest == null)
        {
            return Fail(repository, current, "The latest release (" + (tag ?? "no tag") + ") has no version number in its tag, such as v1.6.");
        }

        string latestText = Short(latest);

        // v1.5 asset choice: YTZStrap-v<version>.exe, then YTZStrap.exe, then any YTZStrap*.exe.
        string? assetName = null, assetUrl = null, sha256 = null;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            string prefix = Path.GetFileNameWithoutExtension(AppBrand.ExeName);
            JsonElement? pick = null;
            int pickRank = int.MaxValue;

            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string? n = GetString(asset, "name");
                if (n == null || !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                // v1.6: YTZStrap-vX.Y.Installer.exe first, then the v1.5 name, then YTZStrap.exe, then any YTZStrap*.exe.
                int rank = string.Equals(n, ReleaseInstallerName(latestText), StringComparison.OrdinalIgnoreCase) ? 0
                    : string.Equals(n, ReleaseExeName(latestText), StringComparison.OrdinalIgnoreCase) ? 1
                    : string.Equals(n, AppBrand.ExeName, StringComparison.OrdinalIgnoreCase) ? 2
                    : 3;

                if (rank < pickRank)
                {
                    pick = asset;
                    pickRank = rank;
                }
            }

            if (pick is JsonElement chosen)
            {
                assetName = GetString(chosen, "name");
                assetUrl = GetString(chosen, "browser_download_url");
                assetSize = chosen.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long size) ? size : 0;

                // GitHub publishes "digest": "sha256:<hex>" for release assets.
                string? digest = GetString(chosen, "digest");
                if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    sha256 = digest["sha256:".Length..].Trim().ToLowerInvariant();
                }
            }
        }

        bool newer = latest > CurrentVersion;
        string message;

        if (!newer)
        {
            message = "You have the latest version (" + AppBrand.DisplayVersion + "; newest release v" + latestText + ").";
        }
        else if (assetUrl == null)
        {
            message = "v" + latestText + " is out, but its release has no YTZStrap .exe to download. Get it from the releases page.";
        }
        else
        {
            message = "New Update Available: " + AppBrand.Name + " v" + latestText + " is ready (you have " + AppBrand.DisplayVersion + ").";
        }

        return new UpdateCheckResult(true, newer, repository, current, latestText, tag, name, body, url, published,
            assetName, assetUrl, assetSize, sha256, message);
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static UpdateCheckResult Fail(string repository, string current, string message)
    {
        return new UpdateCheckResult(false, false, repository, current, null, null, null, null, null, null,
            null, null, 0, null, message);
    }

    // =====================================================================
    // Download, verify, stage (only from UpdateProgressForm, after the user asked for it)
    // =====================================================================

    /// <summary>Step 2: downloads the release exe to Updates\&lt;asset&gt;.part. Returns its path.</summary>
    public static async Task<string> DownloadAsync(UpdateCheckResult release, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (release.AssetUrl == null) throw new InvalidOperationException("The release has no .exe to download.");
        if (!release.AssetUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The download link is not HTTPS.");
        }

        Directory.CreateDirectory(StagingFolder);
        string target = Path.Combine(StagingFolder, ReleaseExeName(release.LatestVersion ?? "0") + PartSuffix);
        TryDelete(target);

        try
        {
            using HttpResponseMessage response = await Http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? release.AssetSize;

            await using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            byte[] buffer = new byte[81920];
            long read = 0;
            int n;
            progress?.Report(new DownloadProgress(0, total));
            while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                read += n;
                progress?.Report(new DownloadProgress(read, total));
            }
        }
        catch
        {
            TryDelete(target);
            throw;
        }

        return target;
    }

    /// <summary>
    /// Step 3: size, MZ header and SHA-256 (against GitHub's digest when it published one).
    /// Returns the file's SHA-256. Deletes the file and throws when anything is wrong.
    /// </summary>
    public static string Verify(string path, UpdateCheckResult release)
    {
        try
        {
            var info = new FileInfo(path);
            if (release.AssetSize > 0 && info.Length != release.AssetSize)
            {
                throw new InvalidDataException("The download is incomplete (" + info.Length + " of " + release.AssetSize + " bytes).");
            }

            using FileStream stream = File.OpenRead(path);
            if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
            {
                throw new InvalidDataException("The download is not a Windows program.");
            }

            stream.Position = 0;
            string actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.IsNullOrEmpty(release.AssetSha256) && !string.Equals(actual, release.AssetSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The download does not match the SHA-256 that GitHub published for it.");
            }

            return actual;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>Step 4: renames the verified download to Updates\YTZStrap-update.exe and records it in staged.json.</summary>
    public static StagedUpdate Stage(string verifiedPath, UpdateCheckResult release, string sha256)
    {
        string version = release.LatestVersion ?? "0";
        string staged = Path.Combine(StagingFolder, StagedExeName); // v1.8: one fixed name for the swapper

        // Only one staged update at a time.
        foreach (string old in SafeFiles(StagingFolder, "*.exe"))
        {
            if (!string.Equals(old, staged, StringComparison.OrdinalIgnoreCase)) TryDelete(old);
        }

        TryDelete(staged);
        MoveWithRetry(verifiedPath, staged); // v1.7: antivirus scans hold a new .exe for a moment

        var update = new StagedUpdate(version, staged, sha256, new FileInfo(staged).Length, release.ReleaseUrl, release.ReleaseNotes);
        string json = JsonSerializer.Serialize(new StagedManifest
        {
            Version = update.Version,
            FileName = Path.GetFileName(staged),
            Sha256 = update.Sha256,
            Size = update.Size,
            ReleaseUrl = update.ReleaseUrl,
            ReleaseNotes = update.ReleaseNotes
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(StagingFolder, StagedManifestName), json, new UTF8Encoding(false));
        return update;
    }

    private sealed class StagedManifest
    {
        public string Version { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public long Size { get; set; }
        public string? ReleaseUrl { get; set; }
        public string? ReleaseNotes { get; set; }
    }

    /// <summary>v1.5: the update a "Close &amp; Launch Later" left staged, when it is newer than this version.</summary>
    public static StagedUpdate? FindStaged()
    {
        try
        {
            string manifest = Path.Combine(StagingFolder, StagedManifestName);
            if (!File.Exists(manifest)) return null;

            StagedManifest? data = JsonSerializer.Deserialize<StagedManifest>(File.ReadAllText(manifest));
            if (data == null || data.FileName.Length == 0 || data.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;

            string file = Path.Combine(StagingFolder, data.FileName);
            Version? version = ParseVersion(data.Version);
            if (version == null || version <= CurrentVersion || !File.Exists(file)) return null;
            if (new FileInfo(file).Length != data.Size) return null;
            // v1.7: a manifest without a valid SHA-256 cannot be re-verified before the swap.
            if (string.IsNullOrWhiteSpace(data.Sha256) || data.Sha256.Length != 64) return null;

            return new StagedUpdate(Short(version), file, data.Sha256, data.Size, data.ReleaseUrl, data.ReleaseNotes);
        }
        catch
        {
            return null;
        }
    }

    // =====================================================================
    // Launch (only from "Launch YTZStrap vX.Y Now")
    // =====================================================================

    /// <summary>
    /// v1.8: safe post-exit swap. The running YTZStrap.exe is never renamed or overwritten while
    /// it runs (a single-file .NET app still reads its own bundle, and lazily loaded assemblies such
    /// as System.Text.Encoding.CodePages then fail with FileNotFoundException at shutdown).
    /// This re-checks the staged Updates\YTZStrap-update.exe against its SHA-256, writes a small
    /// swapper script next to it and starts it hidden and detached. The swapper waits for this
    /// process to exit, verifies the SHA-256 again, replaces YTZStrap.exe (keeping YTZStrap.exe.old
    /// until the new version starts, with a retry loop for files still held by Windows) and starts
    /// the new version. The caller must close the app right after this returns true.
    /// </summary>
    public static bool LaunchStaged(StagedUpdate update, out string message)
    {
        string exe = ExecutablePath;

        if (string.IsNullOrEmpty(update.Sha256))
        {
            DiscardStaged();
            message = "The staged update has no recorded SHA-256, so it was deleted. Download it again.";
            return false;
        }

        try
        {
            using FileStream stream = OpenReadWithRetry(update.FilePath);
            string actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.Equals(actual, update.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                stream.Dispose();
                DiscardStaged();
                message = "The staged update changed on disk since it was verified, so it was deleted. Download it again.";
                return false;
            }
        }
        catch (Exception ex)
        {
            message = "Could not read the staged update: " + ex.Message;
            return false;
        }

        if (!CanWriteNextTo(exe))
        {
            message = "Cannot replace " + Path.GetFileName(exe) + " in its folder. If it is in a protected folder such as Program Files, " +
                      "install " + AppBrand.Name + " to your user folder instead.";
            return false;
        }

        try
        {
            string script = Path.Combine(StagingFolder, SwapScriptName);
            File.WriteAllText(script, BuildSwapScript(exe, update.FilePath, update.Sha256, Environment.ProcessId), new UTF8Encoding(true));

            string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo
            {
                FileName = File.Exists(powershell) ? powershell : "powershell.exe",
                WorkingDirectory = StagingFolder,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script })
            {
                start.ArgumentList.Add(arg);
            }

            using Process? swapper = Process.Start(start);
            if (swapper == null) throw new InvalidOperationException("the update helper did not start");
        }
        catch (Exception ex)
        {
            message = "Could not start the update helper (" + ex.Message + "). The update stays staged: try again.";
            return false;
        }

        InstallManager.RefreshUninstallEntry();
        message = "Closing " + AppBrand.Name + " to install v" + update.Version + "; it starts again in a moment...";
        return true;
    }

    private static bool CanWriteNextTo(string exe)
    {
        try
        {
            string folder = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
            string probe = Path.Combine(folder, ".ytz-write-test-" + Environment.ProcessId);
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The swapper: plain PowerShell, disk operations only. It logs (no paths) to
    /// Updates\update-swap.log and always ends by starting YTZStrap.exe: the new version after a
    /// successful swap, otherwise the version that was already there.
    /// </summary>
    private static string BuildSwapScript(string exe, string staged, string sha256, int pid)
    {
        static string Q(string value) => "'" + value.Replace("'", "''") + "'";

        return
            "# " + AppBrand.Name + " update helper (written by " + AppBrand.Name + "; deletes itself when done).\r\n" +
            "$ErrorActionPreference = 'Stop'\r\n" +
            "$oldPid = " + pid + "\r\n" +
            "$exe = " + Q(exe) + "\r\n" +
            "$new = " + Q(staged) + "\r\n" +
            "$backup = $exe + '" + OldSuffix + "'\r\n" +
            "$sha = " + Q(sha256.ToLowerInvariant()) + "\r\n" +
            "$folder = Split-Path -LiteralPath $new\r\n" +
            "$log = Join-Path $folder '" + SwapLogName + "'\r\n" +
            "$manifest = Join-Path $folder '" + StagedManifestName + "'\r\n" +
            "function Write-SwapLog([string]$m) { try { Add-Content -LiteralPath $log -Value ((Get-Date -Format 's') + '  ' + $m) } catch { } }\r\n" +
            "\r\n" +
            "# 1. Wait for the running version to exit (up to 2 minutes).\r\n" +
            "try { $p = Get-Process -Id $oldPid -ErrorAction Stop; if (-not $p.WaitForExit(120000)) { Write-SwapLog 'The previous version did not exit within 2 minutes; the update stays staged.'; exit 1 } } catch { }\r\n" +
            "Start-Sleep -Milliseconds 400\r\n" +
            "\r\n" +
            "# 2. Verify, then replace (File.Replace keeps the previous exe as the .old backup).\r\n" +
            "$ok = $false\r\n" +
            "try {\r\n" +
            "    $actual = (Get-FileHash -LiteralPath $new -Algorithm SHA256).Hash.ToLowerInvariant()\r\n" +
            "    if ($actual -ne $sha) { Write-SwapLog 'SHA-256 mismatch: the staged update was not installed.' }\r\n" +
            "    else {\r\n" +
            "        for ($i = 1; $i -le 40 -and -not $ok; $i++) {\r\n" +
            "            try {\r\n" +
            "                if (Test-Path -LiteralPath $exe) {\r\n" +
            "                    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force }\r\n" +
            "                    [System.IO.File]::Replace($new, $exe, $backup, $true)\r\n" +
            "                } else {\r\n" +
            "                    Move-Item -LiteralPath $new -Destination $exe -Force\r\n" +
            "                }\r\n" +
            "                $ok = $true\r\n" +
            "            } catch {\r\n" +
            "                if (-not (Test-Path -LiteralPath $exe) -and (Test-Path -LiteralPath $backup)) { try { Move-Item -LiteralPath $backup -Destination $exe -Force } catch { } }\r\n" +
            "                Start-Sleep -Milliseconds 250\r\n" +
            "            }\r\n" +
            "        }\r\n" +
            "        if ($ok) { Remove-Item -LiteralPath $manifest -Force -ErrorAction SilentlyContinue }\r\n" +
            "        else { Write-SwapLog 'The program file stayed locked for 10 seconds; the previous version was kept and the update stays staged.' }\r\n" +
            "    }\r\n" +
            "} catch { Write-SwapLog ('Update helper error: ' + $_.Exception.GetType().Name) }\r\n" +
            "\r\n" +
            "# 3. v2.2: one clean version on disk: the previous exe (.old) and every *.old next to it are\r\n" +
            "#    deleted at once (brief retry while Windows Defender releases its handle), and the Updates\r\n" +
            "#    staging folder is emptied before the new version starts.\r\n" +
            "if ($ok) {\r\n" +
            "    $exeFolder = Split-Path -LiteralPath $exe\r\n" +
            "    for ($i = 1; $i -le 10; $i++) {\r\n" +
            "        $left = @(Get-ChildItem -LiteralPath $exeFolder -Filter '" + Path.GetFileNameWithoutExtension(AppBrand.ExeName) + "*" + OldSuffix + "' -File -Force -ErrorAction SilentlyContinue)\r\n" +
            "        if ($left.Count -eq 0) { break }\r\n" +
            "        foreach ($f in $left) { try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { } }\r\n" +
            "        Start-Sleep -Milliseconds 150\r\n" +
            "    }\r\n" +
            "    foreach ($f in @(Get-ChildItem -LiteralPath $folder -File -Force -ErrorAction SilentlyContinue)) {\r\n" +
            "        if ($f.FullName -ne $PSCommandPath) { try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { } }\r\n" +
            "    }\r\n" +
            "}\r\n" +
            "\r\n" +
            "# 4. Start YTZStrap again (the new version when the swap worked).\r\n" +
            "try { if (Test-Path -LiteralPath $exe) { Start-Process -FilePath $exe -ArgumentList ('" + UpdatedFromArgument + "' + $oldPid) -WorkingDirectory (Split-Path -LiteralPath $exe) } } catch { Write-SwapLog 'Could not start the program again.' }\r\n" +
            "Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue\r\n";
    }

    /// <summary>Deletes the staged update (a "Skip" or a failed re-check).</summary>
    public static void DiscardStaged()
    {
        foreach (string file in SafeFiles(StagingFolder, "*")) TryDelete(file);
        TryDeleteFolderIfEmpty(StagingFolder);
    }

    // =====================================================================
    // Start-up helpers (Program.Main)
    // =====================================================================

    /// <summary>
    /// Started by LaunchStaged (or the installer): wait (up to 30 s) for the previous process to
    /// exit, so it has released ROBLOX_singletonMutex before this one takes it.
    /// </summary>
    public static void WaitForPreviousProcess(string[] args)
    {
        foreach (string arg in args)
        {
            if (!arg.StartsWith(UpdatedFromArgument, StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(arg[UpdatedFromArgument.Length..], out int pid) || pid <= 0 || pid == Environment.ProcessId) continue;

            try
            {
                using Process previous = Process.GetProcessById(pid);
                previous.WaitForExit(30000);
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }

    /// <summary>
    /// Deletes YTZStrap.exe.old / .download left by an update, interrupted downloads, and a
    /// staged update that is not newer than this version (it has been launched). Never throws.
    /// </summary>
    public static void CleanupLeftovers()
    {
        string exe = ExecutablePath;
        DeleteWithRetry(exe + OldSuffix);
        DeleteWithRetry(exe + DownloadSuffix);

        foreach (string part in SafeFiles(StagingFolder, "*" + PartSuffix)) TryDelete(part);

        if (Directory.Exists(StagingFolder) && FindStaged() == null) DiscardStaged();
    }

    /// <summary>
    /// v2.2: the fast clean-up pass at every start, so only one version is ever on disk:
    /// <list type="bullet">
    /// <item>every *.old file next to the running exe and in %LocalAppData%\YTZStrap\;</item>
    /// <item>every leftover file in Updates\ (both folders), unless it holds a verified update that
    /// is newer than this version and still waits to be launched ("Close &amp; Launch Later");</item>
    /// <item>with includeDownloads: YTZStrap-v*.Installer.exe files in the Downloads folder (top level
    /// only) whose version is lower than the running one.</item>
    /// </list>
    /// Each delete is retried briefly (Windows Defender may still hold a just-swapped exe). Never throws.
    /// </summary>
    public static void StartupSweep(bool includeDownloads)
    {
        try
        {
            // A portable copy may sit in a shared folder: there only YTZStrap's own *.old files go.
            string? exeFolder = Path.GetDirectoryName(ExecutablePath);
            if (exeFolder != null)
            {
                foreach (string old in SafeFiles(exeFolder, Path.GetFileNameWithoutExtension(AppBrand.ExeName) + "*" + OldSuffix)) DeleteWithRetry(old);
            }

            // The install folder is YTZStrap's own: every *.old and every Updates\ leftover goes.
            string installFolder = InstallManager.InstallFolder;
            if (Directory.Exists(installFolder))
            {
                foreach (string old in SafeFiles(installFolder, "*" + OldSuffix)) DeleteWithRetry(old);

                string updates = Path.Combine(installFolder, StagingFolderName);
                bool isActiveStaging = string.Equals(Path.GetFullPath(updates).TrimEnd('\\'), Path.GetFullPath(StagingFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                if (!(isActiveStaging && FindStaged() != null))
                {
                    foreach (string file in SafeFiles(updates, "*")) DeleteWithRetry(file);
                    TryDeleteFolderIfEmpty(updates);
                }
            }

            if (includeDownloads) DeleteOlderInstallersInDownloads();
        }
        catch
        {
            // The next start tries again.
        }
    }

    /// <summary>
    /// v2.2: deletes YTZStrap-v*.Installer.exe files directly in the user's Downloads folder whose
    /// version is lower than the running version (never the running exe, never sub-folders).
    /// Returns how many were deleted. Never throws.
    /// </summary>
    public static int DeleteOlderInstallersInDownloads()
    {
        int deleted = 0;
        try
        {
            string? downloads = DownloadsFolder();
            if (downloads == null) return 0;

            string prefix = Path.GetFileNameWithoutExtension(AppBrand.ExeName) + "-v";
            Version current = CurrentVersion;
            foreach (string file in SafeFiles(downloads, prefix + "*.Installer.exe"))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".Installer.exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(ExecutablePath), StringComparison.OrdinalIgnoreCase)) continue;

                string versionText = name[prefix.Length..^".Installer.exe".Length];
                if (!Regex.IsMatch(versionText, @"^\d+(\.\d+){0,3}$", RegexOptions.CultureInvariant)) continue;

                Version? version = ParseVersion(versionText);
                if (version == null || version >= current) continue;

                if (DeleteWithRetry(file)) deleted++;
            }
        }
        catch
        {
            // Nothing else to do.
        }

        return deleted;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The user's Downloads folder (FOLDERID_Downloads, so a moved Downloads folder is found too).</summary>
    private static string? DownloadsFolder()
    {
        try
        {
            if (SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out IntPtr raw) == 0 && raw != IntPtr.Zero)
            {
                try
                {
                    string? path = System.Runtime.InteropServices.Marshal.PtrToStringUni(raw);
                    if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) return path;
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(raw);
                }
            }
        }
        catch
        {
            // Fall back below.
        }

        string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(fallback) ? fallback : null;
    }

    /// <summary>v2.2: File.Delete with a brief retry (5 tries, ~0.75 s) while a scanner releases its handle. True when the file is gone.</summary>
    internal static bool DeleteWithRetry(string path)
    {
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return true;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return true;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            if (attempt < 5) Thread.Sleep(50 * attempt);
        }

        return !File.Exists(path);
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// v1.7: File.Move that waits out short sharing violations (Windows Defender / SmartScreen
    /// scanning a freshly written .exe, the indexer, a closing handle): 8 tries over ~2.5 s.
    /// </summary>
    private static void MoveWithRetry(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(from, to);
                return;
            }
            catch (IOException) when (attempt < 8 && File.Exists(from))
            {
                Thread.Sleep(80 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < 8 && File.Exists(from))
            {
                Thread.Sleep(80 * attempt);
            }
        }
    }

    private static FileStream OpenReadWithRetry(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }
            catch (IOException) when (attempt < 8 && File.Exists(path))
            {
                Thread.Sleep(80 * attempt);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Still in use (the old process has not exited yet): removed on the next start.
        }
    }

    private static void TryDeleteFolderIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch
        {
            // Ignore.
        }
    }

    /// <summary>Opens a link in the default browser. Never throws.</summary>
    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true })?.Dispose();
        }
        catch
        {
            // No browser registered.
        }
    }
}
