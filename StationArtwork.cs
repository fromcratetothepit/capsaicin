using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace StrugglzMedia;

/// <summary>
/// Station artwork for internet radio:
///  - SomaFM: official 512px channel logo + live "now playing" (artist / title / album) from somafm.com/songs/{id}.json
///  - Any other station: logo (favicon) looked up on the free Radio Browser directory by stream URL, then by name.
/// </summary>
internal static class StationArtwork
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, BitmapSource?> LogoCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex SomaPlsId = new(@"^([a-z0-9]+?)(?:\d{2,3})?\.pls$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Capsaicin/1.0 (Windows media center)");
        return client;
    }

    /// <summary>True for internet radio URLs; false for Jellyfin library streams (those get normal track art).</summary>
    public static bool IsInternetRadio(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri)) return false;
        string s = source;
        bool looksLikeJellyfin =
            s.Contains("/Audio/", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("/Videos/", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("api_key=", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("ApiKey=", StringComparison.OrdinalIgnoreCase);
        return (uri.Scheme == "http" || uri.Scheme == "https") && !looksLikeJellyfin;
    }

    /// <summary>"http://ice1.somafm.com/metal-128-mp3" → "metal"; "https://api.somafm.com/groovesalad256.pls" → "groovesalad".</summary>
    public static string? GetSomaFmChannelId(string streamUrl)
    {
        if (!Uri.TryCreate(streamUrl, UriKind.Absolute, out var uri)) return null;
        if (!uri.Host.EndsWith("somafm.com", StringComparison.OrdinalIgnoreCase)) return null;

        string seg = uri.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? "";
        if (seg.Length == 0) return null;

        var pls = SomaPlsId.Match(seg);
        if (pls.Success) return pls.Groups[1].Value.ToLowerInvariant();

        int dash = seg.IndexOf('-');
        string id = dash > 0 ? seg[..dash] : seg;
        return id.Length > 0 ? id.ToLowerInvariant() : null;
    }

    public static async Task<BitmapSource?> FetchStationLogoAsync(string streamUrl, string? stationName)
    {
        if (LogoCache.TryGetValue(streamUrl, out var cached)) return cached;

        BitmapSource? logo = null;
        string? somaId = GetSomaFmChannelId(streamUrl);
        if (somaId is not null)
        {
            logo = await DownloadImageAsync($"https://api.somafm.com/logos/512/{somaId}512.png")
                ?? await DownloadImageAsync($"https://api.somafm.com/logos/256/{somaId}256.png")
                ?? await DownloadImageAsync($"https://api.somafm.com/img/{somaId}120.png");
        }

        logo ??= await FetchRadioBrowserLogoAsync(
            $"https://all.api.radio-browser.info/json/stations/byurl?url={Uri.EscapeDataString(streamUrl)}");

        if (logo is null && !string.IsNullOrWhiteSpace(stationName))
        {
            logo = await FetchRadioBrowserLogoAsync(
                $"https://all.api.radio-browser.info/json/stations/byname/{Uri.EscapeDataString(stationName.Trim())}?limit=5&order=votes&reverse=true");
        }

        LogoCache[streamUrl] = logo;
        return logo;
    }

    /// <summary>Current SomaFM song (artist, title, album) or null if unavailable.</summary>
    public static async Task<(string Artist, string Title, string Album)?> FetchSomaFmNowPlayingAsync(string channelId)
    {
        try
        {
            using var resp = await Http.GetAsync($"https://somafm.com/songs/{channelId}.json");
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var song in songs.EnumerateArray())
            {
                string artist = Str(song, "artist");
                string title = Str(song, "title");
                if (artist.Length == 0 && title.Length == 0) continue;
                return (artist, title, Str(song, "album"));
            }
        }
        catch { }
        return null;
    }

    private static string Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "").Trim() : "";

    private static async Task<BitmapSource?> FetchRadioBrowserLogoAsync(string apiUrl)
    {
        try
        {
            using var resp = await Http.GetAsync(apiUrl);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

            foreach (var station in doc.RootElement.EnumerateArray())
            {
                string favicon = Str(station, "favicon");
                if (favicon.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    var img = await DownloadImageAsync(favicon);
                    if (img is not null && img.PixelWidth >= 48) return img;
                }
            }
        }
        catch { }
        return null;
    }

    private static async Task<BitmapSource?> DownloadImageAsync(string url)
    {
        try
        {
            byte[] bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length < 100) return null;
            using var ms = new MemoryStream(bytes);
            return AlbumArtwork.Decode(ms, 600);
        }
        catch { return null; }
    }
}
