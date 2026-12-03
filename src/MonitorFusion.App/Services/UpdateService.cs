using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using MonitorFusion.Core;

namespace MonitorFusion.App.Services;

/// <summary>A newer release on GitHub.</summary>
internal sealed record UpdateInfo(Version Version, string Tag, string InstallerUrl, string InstallerName, long Size, string? Sha256, string PageUrl);

/// <summary>
/// Looks for a newer MonitorFusion on the fork's GitHub releases and installs it: the installer
/// is downloaded to the temp folder, checked against the SHA-256 GitHub publishes for it, and
/// started; MonitorFusion then closes so the installer can replace its files.
/// Only api.github.com and GitHub's download servers are contacted, with a generic user agent.
/// </summary>
internal static class UpdateService
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/mathace/MonitorFusion/releases/latest";
    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MonitorFusion-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>The latest release if it is newer than this build; null when up to date.</summary>
    public static async Task<UpdateInfo?> CheckAsync(Version? current = null)
    {
        current ??= CurrentVersion;
        using var response = await Http.GetAsync(LatestReleaseUrl);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        string tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= current) return null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? string.Empty;
            if (!name.StartsWith("MonitorFusion-Setup", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

            string? sha = asset.TryGetProperty("digest", out var d) && d.GetString() is { } digest &&
                          digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
            return new UpdateInfo(latest, tag,
                asset.GetProperty("browser_download_url").GetString() ?? string.Empty, name,
                asset.TryGetProperty("size", out var s) ? s.GetInt64() : 0, sha,
                root.TryGetProperty("html_url", out var page) ? page.GetString() ?? string.Empty : string.Empty);
        }
        return null;   // a release without an installer
    }

    /// <summary>Downloads and checks the installer, starts it and closes MonitorFusion.</summary>
    public static async Task InstallAsync(UpdateInfo update, IProgress<double>? progress = null)
    {
        if (!update.InstallerUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) &&
            !update.InstallerUrl.StartsWith("https://objects.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Loc.T("The installer is not hosted on GitHub."));

        string folder = Path.Combine(Path.GetTempPath(), "MonitorFusion-update");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, Path.GetFileName(update.InstallerName));

        using (var response = await Http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? update.Size;
            await using var input = await response.Content.ReadAsStreamAsync();
            await using var output = File.Create(path);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (update.Sha256 != null)
        {
            await using var file = File.OpenRead(path);
            string actual = Convert.ToHexString(await SHA256.HashDataAsync(file));
            if (!actual.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException(Loc.T("The downloaded installer does not match the one published on GitHub, so it was deleted."));
            }
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();   // free our files for the installer
    }

    /// <summary>Starts a fresh copy of MonitorFusion that waits for this one to exit, then exits.</summary>
    public static void RestartApp()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return;
        Process.Start(new ProcessStartInfo(exe, $"--wait-for {Environment.ProcessId}") { UseShellExecute = false });
        System.Windows.Application.Current.Shutdown();
    }
}
