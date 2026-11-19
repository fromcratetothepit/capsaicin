using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace StrugglzMedia;

/// <summary>
/// Artist photos for the Artist Showcase grid.
/// Looks the artist up on the free Deezer API (no key needed), caches the photo on disk in
/// %LocalAppData%\StrugglzMedia\ArtistArt, and remembers misses so it never asks twice.
/// </summary>
internal static class ArtistArtwork
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim OnlineGate = new(3);
    private static readonly string CacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StrugglzMedia", "ArtistArt");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Capsaicin/1.0 (Windows media center)");
        return client;
    }

    public static async Task<BitmapSource?> FetchArtistPhotoAsync(string artistName, int decodeWidth = 240)
    {
        string name = (artistName ?? "").Trim();
        if (name.Length == 0 || name.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Various Artists", StringComparison.OrdinalIgnoreCase))
            return null;

        string key = Hash(Normalize(name));
        string imgPath = Path.Combine(CacheDir, key + ".jpg");
        string missPath = Path.Combine(CacheDir, key + ".none");

        try
        {
            if (File.Exists(imgPath)) return DecodeFile(imgPath, decodeWidth);
            if (File.Exists(missPath)) return null;
        }
        catch { }

        await OnlineGate.WaitAsync();
        try
        {
            if (File.Exists(imgPath)) return DecodeFile(imgPath, decodeWidth);

            string? pictureUrl = await FindDeezerPictureAsync(name);
            await Task.Delay(150); // stay well under Deezer's rate limit

            Directory.CreateDirectory(CacheDir);
            if (pictureUrl is null)
            {
                await File.WriteAllTextAsync(missPath, "");
                return null;
            }

            byte[] bytes = await Http.GetByteArrayAsync(pictureUrl);
            if (bytes.Length < 500)
            {
                await File.WriteAllTextAsync(missPath, "");
                return null;
            }
            await File.WriteAllBytesAsync(imgPath, bytes);
            using var ms = new MemoryStream(bytes);
            return AlbumArtwork.Decode(ms, decodeWidth);
        }
        catch
        {
            return null; // network hiccup: don't write a miss marker, try again next launch
        }
        finally
        {
            OnlineGate.Release();
        }
    }

    private static async Task<string?> FindDeezerPictureAsync(string artistName)
    {
        string url = $"https://api.deezer.com/search/artist?q={Uri.EscapeDataString(artistName)}&limit=5";
        using var resp = await Http.GetAsync(url);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException("Deezer unavailable");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return null;

        string wanted = Normalize(artistName);
        foreach (var item in data.EnumerateArray())
        {
            string found = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (Normalize(found) != wanted) continue; // only accept an exact name match, never a guess

            foreach (var prop in new[] { "picture_xl", "picture_big", "picture_medium" })
            {
                if (item.TryGetProperty(prop, out var p) && p.GetString() is { Length: > 0 } pic &&
                    !pic.Contains("/artist//", StringComparison.Ordinal)) // Deezer's blank placeholder
                    return pic;
            }
        }
        return null;
    }

    private static string Normalize(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace("&", "and");
        if (s.StartsWith("the ")) s = s[4..];
        var sb = new StringBuilder();
        foreach (char c in s)
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    private static string Hash(string s) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..24].ToLowerInvariant();

    private static BitmapSource? DecodeFile(string path, int decodeWidth)
    {
        using var fs = File.OpenRead(path);
        return AlbumArtwork.Decode(fs, decodeWidth);
    }
}
