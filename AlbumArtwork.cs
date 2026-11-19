using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace StrugglzMedia;

internal static class AlbumArtwork
{
    private static readonly string[] PriorityCoverNames = ["cover", "folder", "front", "album", "artwork", "thumb", "scan"];
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".bmp"];
    private static readonly HashSet<string> ImageExtSet = new(ImageExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, BitmapSource?> ThumbnailCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim OnlineFetchGate = new(4);

    private static readonly string DiskCacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StrugglzMedia",
        "CoverCache");

    // Regexes to clean folder names like "07. Adore (1998)", "1993 Thor Arise", "10 Years - Division (2008)", "1967-1970 [Disc 2]"
    private static readonly Regex LeadingYearOrNumber = new(@"^(?:(?:\d{4}\s*[-._]?\s*)|(?:\(?\d{1,3}\)?\s*[-._]+\s*))", RegexOptions.Compiled);
    private static readonly Regex TrailingParensOrBrackets = new(@"\s*(?:\([^)]*\)|\[[^\]]*\])\s*$", RegexOptions.Compiled);
    private static readonly Regex PureNumberOrDisc = new(@"^(?:\(?\d{1,3}\)?|disc\s*\d+|cd\s*\d+|singles\s*&\s*unsorted|unknown\s*artist)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static AlbumArtwork()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("CapsaicinMedia/1.0");
    }

    public static BitmapSource? Read(string trackPath, int decodeWidth = 800)
    {
        if (string.IsNullOrWhiteSpace(trackPath)) return null;

        var embedded = ReadEmbedded(trackPath, decodeWidth);
        if (embedded is not null) return embedded;

        var directory = Path.GetDirectoryName(trackPath);
        if (directory is null) return null;

        return ReadFolderImage(directory, decodeWidth);
    }

    public static byte[]? ReadRawBytes(string trackPath)
    {
        if (string.IsNullOrWhiteSpace(trackPath)) return null;
        try
        {
            using var track = TagLib.File.Create(trackPath, TagLib.ReadStyle.None);
            var pic = track.Tag.Pictures.OrderByDescending(p => p.Type == TagLib.PictureType.FrontCover).FirstOrDefault();
            if (pic?.Data?.Data is { Length: > 0 } data)
                return data;
        }
        catch { }

        var directory = Path.GetDirectoryName(trackPath);
        if (directory is null) return null;

        var imgPath = FindBestFolderImagePath(directory);
        if (imgPath is not null)
        {
            try { return File.ReadAllBytes(imgPath); } catch { }
        }

        return null;
    }

    public static BitmapSource? ReadThumbnail(string trackPath, int decodeWidth = 240)
    {
        if (string.IsNullOrWhiteSpace(trackPath)) return null;
        var directory = Path.GetDirectoryName(trackPath) ?? trackPath;
        if (ThumbnailCache.TryGetValue(directory, out var cached) && cached is not null)
            return cached;

        // 1. Check folder cover first for speed, then embedded tag art
        var cover = (Directory.Exists(directory) ? ReadFolderImage(directory, decodeWidth) : null)
                    ?? ReadEmbedded(trackPath, decodeWidth);

        if (cover is not null)
        {
            ThumbnailCache[directory] = cover;
        }

        return cover;
    }

    public static (string CleanArtist, string CleanAlbum, string CleanTitle) CleanMetadataForCoverSearch(
        string? rawArtist,
        string? rawAlbum,
        string? rawTitle,
        string? trackPath = null)
    {
        string artist = (rawArtist ?? "").Trim();
        string album = (rawAlbum ?? "").Trim();
        string title = (rawTitle ?? "").Trim();

        // If title or filename contains "Artist - Song" (e.g., "02. Job for a Cowboy - Reduced to Mere Filth"), extract real artist & song!
        if (!string.IsNullOrEmpty(trackPath))
        {
            string stem = Path.GetFileNameWithoutExtension(trackPath);
            stem = LeadingYearOrNumber.Replace(stem, "").Trim();
            int dashIdx = stem.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 1)
            {
                string fileArtist = stem[..dashIdx].Trim();
                string fileSong = stem[(dashIdx + 3)..].Trim();
                if (string.IsNullOrEmpty(artist) || PureNumberOrDisc.IsMatch(artist))
                    artist = fileArtist;
                if (string.IsNullOrEmpty(title) || title.Contains(" - "))
                    title = fileSong;
            }
        }

        if (title.Contains(" - "))
        {
            int dashIdx = title.IndexOf(" - ", StringComparison.Ordinal);
            string leftArtist = LeadingYearOrNumber.Replace(title[..dashIdx], "").Trim();
            string rightSong = title[(dashIdx + 3)..].Trim();
            if ((string.IsNullOrEmpty(artist) || PureNumberOrDisc.IsMatch(artist)) && !PureNumberOrDisc.IsMatch(leftArtist))
                artist = leftArtist;
            title = rightSong;
        }

        // If album contains "Artist - Album" (e.g. "10 Years - Division (2008)"), split it!
        if (album.Contains(" - "))
        {
            string strippedAlbum = LeadingYearOrNumber.Replace(album, "").Trim();
            int dashIdx = strippedAlbum.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 1)
            {
                string left = strippedAlbum[..dashIdx].Trim();
                string right = strippedAlbum[(dashIdx + 3)..].Trim();
                if (string.IsNullOrEmpty(artist) || PureNumberOrDisc.IsMatch(artist))
                    artist = left;
                if (!string.IsNullOrEmpty(right))
                    album = right;
            }
        }

        // Clean leading years/numbers and trailing (1998) / [Disc 2] from album
        album = LeadingYearOrNumber.Replace(album, "").Trim();
        while (TrailingParensOrBrackets.IsMatch(album))
        {
            string next = TrailingParensOrBrackets.Replace(album, "").Trim();
            if (string.IsNullOrEmpty(next) || next == album) break;
            album = next;
        }

        if (PureNumberOrDisc.IsMatch(artist)) artist = "";
        if (PureNumberOrDisc.IsMatch(album)) album = "";
        title = LeadingYearOrNumber.Replace(title, "").Trim();

        return (artist, album, title);
    }

    public static async Task<BitmapSource?> FetchOnlineCoverAsync(
        string? rawArtist,
        string? rawAlbum,
        string? rawTitle,
        string? trackPath,
        int decodeWidth = 600)
    {
        var (artist, album, title) = CleanMetadataForCoverSearch(rawArtist, rawAlbum, rawTitle, trackPath);
        if (string.IsNullOrWhiteSpace(artist) && string.IsNullOrWhiteSpace(album) && string.IsNullOrWhiteSpace(title))
            return null;

        string cacheKey = $"{artist.ToLowerInvariant()}|{album.ToLowerInvariant()}|{(string.IsNullOrEmpty(album) ? title.ToLowerInvariant() : "")}";
        string cacheFile = GetDiskCacheFilePath(cacheKey);

        // 1. Check permanent disk cache first
        if (File.Exists(cacheFile))
        {
            try
            {
                using var fs = File.OpenRead(cacheFile);
                var cachedBmp = Decode(fs, decodeWidth);
                if (cachedBmp is not null)
                {
                    if (!string.IsNullOrEmpty(trackPath))
                    {
                        var dir = Path.GetDirectoryName(trackPath);
                        if (!string.IsNullOrEmpty(dir) && decodeWidth <= 300)
                            ThumbnailCache[dir] = cachedBmp;
                    }
                    return cachedBmp;
                }
            }
            catch { }
        }

        await OnlineFetchGate.WaitAsync();
        try
        {
            // Re-check disk cache after acquiring gate
            if (File.Exists(cacheFile))
            {
                try
                {
                    using var fs = File.OpenRead(cacheFile);
                    var cachedBmp = Decode(fs, decodeWidth);
                    if (cachedBmp is not null) return cachedBmp;
                }
                catch { }
            }

            byte[]? imageBytes = null;

            // 2. Try iTunes Album Search API (fast CDN, fuzzy matching, 600x600 high-res cover art)
            if (!string.IsNullOrWhiteSpace(album))
            {
                string term = string.IsNullOrWhiteSpace(artist) ? album : $"{artist} {album}";
                imageBytes = await QueryItunesArtworkBytesAsync(term, "album");
            }

            // 3. Fallback to iTunes Song Search API if album search didn't match or album name was generic/missing
            if (imageBytes is null && !string.IsNullOrWhiteSpace(title))
            {
                string term = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} {title}";
                imageBytes = await QueryItunesArtworkBytesAsync(term, "song");
            }

            // 4. Fallback to artist-only album art if needed
            if (imageBytes is null && !string.IsNullOrWhiteSpace(artist))
            {
                imageBytes = await QueryItunesArtworkBytesAsync(artist, "album");
            }

            if (imageBytes is { Length: > 256 })
            {
                try
                {
                    Directory.CreateDirectory(DiskCacheDir);
                    await File.WriteAllBytesAsync(cacheFile, imageBytes);
                }
                catch { }

                using var ms = new MemoryStream(imageBytes, writable: false);
                var bmp = Decode(ms, decodeWidth);
                if (bmp is not null && !string.IsNullOrEmpty(trackPath))
                {
                    var dir = Path.GetDirectoryName(trackPath);
                    if (!string.IsNullOrEmpty(dir))
                        ThumbnailCache[dir] = bmp;
                }
                return bmp;
            }
        }
        catch { }
        finally
        {
            OnlineFetchGate.Release();
        }

        return null;
    }

    private static async Task<byte[]?> QueryItunesArtworkBytesAsync(string searchTerm, string entity)
    {
        try
        {
            string url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(searchTerm)}&media=music&entity={entity}&limit=3";
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var item in results.EnumerateArray())
            {
                if (item.TryGetProperty("artworkUrl100", out var artProp))
                {
                    string? artUrl = artProp.GetString();
                    if (!string.IsNullOrWhiteSpace(artUrl))
                    {
                        // Upgrade 100x100 thumbnail URL to crisp 600x600 high-resolution cover art
                        string hiResUrl = artUrl.Replace("100x100bb", "600x600bb");
                        return await Http.GetByteArrayAsync(hiResUrl);
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static string GetDiskCacheFilePath(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string hex = Convert.ToHexString(hash)[..24].ToLowerInvariant();
        return Path.Combine(DiskCacheDir, hex + ".jpg");
    }

    private static string? FindBestFolderImagePath(string directory)
    {
        if (!Directory.Exists(directory)) return null;

        // 1. Check priority cover names first
        foreach (var name in PriorityCoverNames)
        foreach (var extension in ImageExtensions)
        {
            var path = Path.Combine(directory, name + extension);
            if (File.Exists(path)) return path;
        }

        // 2. Scan any image file (.jpg, .jpeg, .png, .webp, .bmp) in the album directory (preferring larger files over small thumbnails)
        try
        {
            var candidate = Directory.EnumerateFiles(directory)
                .Where(f =>
                {
                    var fn = Path.GetFileName(f);
                    return !fn.StartsWith('.') && ImageExtSet.Contains(Path.GetExtension(fn));
                })
                .Select(f => new FileInfo(f))
                .Where(fi => fi.Length > 1024)
                .OrderByDescending(fi => fi.Length)
                .FirstOrDefault();

            if (candidate is not null)
                return candidate.FullName;
        }
        catch { }

        // 3. If this is a "Disc 1" / "CD 1" subfolder, check the parent album directory too
        try
        {
            string folderName = Path.GetFileName(directory);
            if (folderName.StartsWith("Disc", StringComparison.OrdinalIgnoreCase) ||
                folderName.StartsWith("CD", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(directory);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    foreach (var name in PriorityCoverNames)
                    foreach (var extension in ImageExtensions)
                    {
                        var path = Path.Combine(parent, name + extension);
                        if (File.Exists(path)) return path;
                    }
                }
            }
        }
        catch { }

        return null;
    }

    private static BitmapSource? ReadFolderImage(string directory, int decodeWidth)
    {
        var bestPath = FindBestFolderImagePath(directory);
        if (bestPath is null) return null;

        try
        {
            using var stream = File.OpenRead(bestPath);
            return Decode(stream, decodeWidth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static BitmapSource? ReadEmbedded(string trackPath, int decodeWidth)
    {
        try
        {
            using var track = TagLib.File.Create(trackPath, TagLib.ReadStyle.None);
            foreach (var picture in track.Tag.Pictures.OrderByDescending(
                picture => picture.Type == TagLib.PictureType.FrontCover))
            {
                using var stream = new MemoryStream(picture.Data.Data, writable: false);
                var cover = Decode(stream, decodeWidth);
                if (cover is not null) return cover;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or TagLib.CorruptFileException or TagLib.UnsupportedFormatException
            or ArgumentException or InvalidOperationException)
        {
        }

        return null;
    }

    internal static BitmapSource? Decode(Stream stream, int decodeWidth = 800)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodeWidth;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException
            or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
