// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v1.7: StrapData\crash.log. Application.ThreadException and
/// AppDomain.CurrentDomain.UnhandledException are written here (and the updater's caught
/// failures), with every personal path and the Windows user name replaced by placeholders, so
/// the log can be shared in a bug report as-is. Capped at ~256 KB (the oldest half is dropped).
/// </summary>
public static class CrashLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();
    private static int _installed;

    public static string FilePath => Path.Combine(BootstrapLauncher.DataFolder, "crash.log");

    /// <summary>Hooks the WinForms and AppDomain handlers. Call before Application.Run.</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1) return;

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Write("UI thread", e.Exception);
            try
            {
                MessageBox.Show(
                    AppBrand.Name + " hit an unexpected error and recovered:\n\n" + Scrub(e.Exception.Message) +
                    "\n\nDetails were saved to StrapData\\crash.log (personal paths removed).",
                    AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch
            {
                // No UI available.
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write(e.IsTerminating ? "fatal" : "background", e.ExceptionObject as Exception ?? new Exception(Convert.ToString(e.ExceptionObject)));

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("unobserved task", e.Exception);
            e.SetObserved();
        };
    }

    public static void Write(string where, Exception ex)
    {
        try
        {
            var text = new StringBuilder()
                .Append("==== ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                .Append("  ").Append(AppBrand.Name).Append(" v").Append(AppBrand.Version)
                .Append("  ").Append(Environment.OSVersion.VersionString)
                .Append("  [").Append(where).Append("]\n")
                .Append(Scrub(ex.ToString())).Append("\n\n")
                .ToString();

            lock (Gate)
            {
                Directory.CreateDirectory(BootstrapLauncher.DataFolder);
                string path = FilePath;
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    string old = File.ReadAllText(path);
                    File.WriteAllText(path, old[(old.Length / 2)..], new UTF8Encoding(false));
                }

                File.AppendAllText(path, text, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Logging must never throw.
        }
    }

    /// <summary>Replaces profile / app-data paths, the machine name and the user name with placeholders.</summary>
    public static string Scrub(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var pairs = new List<(string Value, string Placeholder)>();
        void Add(string? value, string placeholder)
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Length >= 3) pairs.Add((value.TrimEnd('\\'), placeholder));
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "%DOCUMENTS%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "%DESKTOP%");
        Add(Environment.GetEnvironmentVariable("OneDrive"), "%ONEDRIVE%");
        Add(Path.GetTempPath(), "%TEMP%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
        Add(Environment.MachineName, "<machine>");
        Add(Environment.UserName, "<user>");

        // Longest first, so a profile path is replaced before the bare user name inside it.
        foreach ((string value, string placeholder) in pairs.OrderByDescending(p => p.Value.Length))
        {
            text = text.Replace(value, placeholder, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }
}
