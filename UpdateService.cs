using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Capsaicin;

/// <summary>A published Capsaicin release on GitHub.</summary>
internal sealed record ReleaseInfo(Version Version, string Tag, string DownloadUrl, long SizeBytes, string Notes, string PageUrl);

/// <summary>
/// Updates come from GitHub Releases (https://github.com/fromcratetothepit/capsaicin/releases):
/// each release is tagged like "v0.3.1" and has Capsaicin-Setup.exe attached.
/// On the developer's PC, a freshly built dist\Capsaicin-Setup.exe is also offered (matched by build id).
/// </summary>
internal static class UpdateService
{
    public const string RepoOwner = "fromcratetothepit";
    public const string RepoName = "capsaicin";
    public const string InstallerAssetName = "Capsaicin-Setup.exe";
    public static readonly string ReleasesPage = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private const string BuildIdFileName = "build-id.txt";

    private static readonly HttpClient Http = CreateClient();

    // Developer build folders. The first is today's project path; the others cover a future folder rename.
    private static readonly string[] DevDistFolders =
    [
        @"C:\Projects\Strugglz Media\StrugglzMediaFoundation\dist",
        @"C:\Projects\Capsaicin\dist",
        @"C:\Projects\capsaicin\dist"
    ];

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Capsaicin/{CurrentVersionText}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion => Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    public static string CurrentVersionText => CurrentVersion.ToString(3);

    /// <summary>Latest published (non-draft, non-prerelease) release, or null if GitHub can't be reached / has none.</summary>
    public static async Task<ReleaseInfo?> GetLatestReleaseAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var resp = await Http.GetAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest", cts.Token);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!TryParseVersion(tag, out var version)) return null;

            string notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            string page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.Equals(InstallerAssetName, StringComparison.OrdinalIgnoreCase)) continue;

                    string url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                    long size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long sz) ? sz : 0;
                    if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        return new ReleaseInfo(version, tag, url, size, notes, page);
                }
            }
        }
        catch { }
        return null;
    }

    public static bool IsNewer(ReleaseInfo? release) => release is not null && release.Version > CurrentVersion;

    /// <summary>Downloads the release installer to %TEMP% and returns its path.</summary>
    public static async Task<string> DownloadInstallerAsync(ReleaseInfo release, IProgress<double>? progress)
    {
        string target = Path.Combine(Path.GetTempPath(), $"Capsaicin-Setup-{release.Version.ToString(3)}.exe");
        string partial = target + ".part";

        using (var resp = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? release.SizeBytes;

            await using var input = await resp.Content.ReadAsStreamAsync();
            await using var output = File.Create(partial);
            byte[] buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }

            if (total > 0 && done != total)
                throw new IOException("The download was incomplete. Please try again.");
        }

        File.Move(partial, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Developer PC only: a dist\Capsaicin-Setup.exe whose build id differs from the running app's,
    /// i.e. a build that hasn't been installed yet. Null on everyone else's PC.
    /// </summary>
    public static string? FindUninstalledLocalBuild()
    {
        foreach (string folder in DevDistFolders)
        {
            try
            {
                string installer = Path.Combine(folder, InstallerAssetName);
                if (!File.Exists(installer)) continue;

                string stampFile = Path.Combine(folder, "Capsaicin-Setup." + BuildIdFileName);
                string? localBuildId = File.Exists(stampFile) ? File.ReadAllText(stampFile).Trim() : null;
                if (string.IsNullOrEmpty(localBuildId)) continue;

                if (!string.Equals(localBuildId, RunningBuildId, StringComparison.OrdinalIgnoreCase))
                    return installer;
            }
            catch { }
        }
        return null;
    }

    /// <summary>Build id written next to Capsaicin.exe by installer\Build-Installer.ps1.</summary>
    public static string RunningBuildId
    {
        get
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, BuildIdFileName);
                return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            }
            catch
            {
                return "";
            }
        }
    }

    private static bool TryParseVersion(string tag, out Version version)
    {
        string clean = tag.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOfAny(['-', '+', ' ']);
        if (dash > 0) clean = clean[..dash];
        if (Version.TryParse(clean, out var parsed))
        {
            version = Normalize(parsed);
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
}
