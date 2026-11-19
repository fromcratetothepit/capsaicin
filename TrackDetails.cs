using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Capsaicin;

internal sealed record ReleaseMatch(Guid Id, string Label, string Year = "", string Country = "", string Format = "");
internal sealed record LyricLine(TimeSpan Time, string Text);

internal sealed record TrackDetails(
    string Title,
    string Artist,
    string Album,
    string AlbumArtist,
    uint Year,
    string Genre,
    string Lyrics,
    IReadOnlyList<LyricLine> TimedLyrics,
    int SampleRate,
    int BitsPerSample,
    int Channels)
{
    public static TrackDetails Read(string path)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        string artist = "", album = "", albumArtist = "", genre = "", lyrics = "";
        uint year = 0;
        int sampleRate = 0, bits = 0, channels = 0;
        try
        {
            using var track = TagLib.File.Create(path);
            title = track.Tag.Title ?? title;
            artist = track.Tag.FirstPerformer ?? "";
            album = track.Tag.Album ?? "";
            albumArtist = track.Tag.FirstAlbumArtist ?? artist;
            year = track.Tag.Year;
            genre = track.Tag.FirstGenre ?? "";
            lyrics = track.Tag.Lyrics ?? "";
            sampleRate = track.Properties.AudioSampleRate;
            bits = track.Properties.BitsPerSample;
            channels = track.Properties.AudioChannels;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            TagLib.CorruptFileException or TagLib.UnsupportedFormatException or ArgumentException)
        {
        }

        var lrcPath = Path.ChangeExtension(path, ".lrc");
        try
        {
            if (File.Exists(lrcPath) && new FileInfo(lrcPath).Length <= 256 * 1024)
            {
                var local = File.ReadAllText(lrcPath);
                if (!string.IsNullOrWhiteSpace(local)) lyrics = local;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var lines = ParseLrc(lyrics);
        return new TrackDetails(
            title,
            artist,
            album,
            albumArtist,
            year,
            genre,
            lines.Count == 0 ? lyrics : string.Join(Environment.NewLine, lines.Select(line => line.Text)),
            lines,
            sampleRate,
            bits,
            channels);
    }

    public static List<LyricLine> ParseLrc(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<LyricLine>();
        const string timestamp = @"\[(\d{1,4}):([0-5]\d)(?:[.:](\d{1,3}))?\]";
        var offsetTag = Regex.Match(text, @"\[offset:\s*([+-]?\d+)\]", RegexOptions.IgnoreCase);
        int.TryParse(offsetTag.Groups[1].Value, out int offset);
        var lines = new List<LyricLine>();
        foreach (var line in text.Split('\n'))
        {
            var stamps = Regex.Matches(line, timestamp);
            if (stamps.Count == 0) continue;
            var lyric = line[(stamps[^1].Index + stamps[^1].Length)..].Trim();
            foreach (Match stamp in stamps)
            {
                var minutes = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = int.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture);
                var fraction = int.Parse(stamp.Groups[3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
                var time = TimeSpan.FromMilliseconds(minutes * 60_000d + seconds * 1_000d + fraction + offset);
                lines.Add(new LyricLine(time, lyric));
            }
        }
        return lines.OrderBy(line => line.Time).ToList();
    }
}

internal static class MusicBrainz
{
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 5 * 1024 * 1024
    };
    private static readonly SemaphoreSlim SearchGate = new(1);
    private static DateTimeOffset nextSearch;

    static MusicBrainz() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("Capsaicin/0.2 (https://github.com/fromcratetothepit/capsaicin)");

    public static async Task<IReadOnlyList<ReleaseMatch>> SearchAsync(string album, string artist)
    {
        static string Phrase(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var query = string.IsNullOrWhiteSpace(artist)
            ? $"release:{Phrase(album)}"
            : $"release:{Phrase(album)} AND artist:{Phrase(artist)}";
        string url = "https://musicbrainz.org/ws/2/release/?fmt=json&limit=12&query=" + Uri.EscapeDataString(query);
        await SearchGate.WaitAsync();
        try
        {
            var delay = nextSearch - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            nextSearch = DateTimeOffset.UtcNow.AddSeconds(1);
            using var doc = JsonDocument.Parse(await Client.GetStringAsync(url));
            var results = new List<ReleaseMatch>();
            foreach (var release in doc.RootElement.GetProperty("releases").EnumerateArray())
            {
                if (!Guid.TryParse(Property(release, "id"), out var id)) continue;
                var credit = release.TryGetProperty("artist-credit", out var credits)
                    ? string.Concat(credits.EnumerateArray().Select(item => Property(item, "name") + Property(item, "joinphrase")))
                    : artist;
                string date = Property(release, "date");
                string country = Property(release, "country");
                string packaging = Property(release, "packaging");
                var label = string.Join(" · ", new[] {
                    Property(release, "title"),
                    credit,
                    date,
                    country,
                    Property(release, "disambiguation")
                }.Where(value => value.Length > 0));
                results.Add(new ReleaseMatch(id, label, date, country, packaging));
            }
            return results;
        }
        finally { SearchGate.Release(); }
    }

    public static async Task<(string Title, string Artist, string Year, List<string> TrackTitles)?> LookupCdReleaseAsync(int trackCount, string searchHint = "")
    {
        string query = string.IsNullOrWhiteSpace(searchHint)
            ? $"tracks:{trackCount} AND format:CD"
            : $"{searchHint} AND tracks:{trackCount}";
        string url = "https://musicbrainz.org/ws/2/release/?fmt=json&limit=5&query=" + Uri.EscapeDataString(query);
        await SearchGate.WaitAsync();
        try
        {
            var delay = nextSearch - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            nextSearch = DateTimeOffset.UtcNow.AddSeconds(1);

            using var doc = JsonDocument.Parse(await Client.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("releases", out var releases)) return null;
            var first = releases.EnumerateArray().FirstOrDefault();
            if (first.ValueKind != JsonValueKind.Object) return null;

            string releaseId = Property(first, "id");
            string albumTitle = Property(first, "title");
            string date = Property(first, "date");
            string year = date.Length >= 4 ? date[..4] : date;
            string artist = first.TryGetProperty("artist-credit", out var credits)
                ? string.Concat(credits.EnumerateArray().Select(item => Property(item, "name") + Property(item, "joinphrase")))
                : "Unknown Artist";

            var tracks = new List<string>();
            if (!string.IsNullOrEmpty(releaseId))
            {
                await Task.Delay(1000);
                string detailUrl = $"https://musicbrainz.org/ws/2/release/{releaseId}?inc=recordings&fmt=json";
                using var detailDoc = JsonDocument.Parse(await Client.GetStringAsync(detailUrl));
                if (detailDoc.RootElement.TryGetProperty("media", out var mediaArr))
                {
                    foreach (var medium in mediaArr.EnumerateArray())
                    {
                        if (medium.TryGetProperty("tracks", out var trackArr))
                        {
                            foreach (var t in trackArr.EnumerateArray())
                            {
                                string tName = Property(t, "title");
                                if (!string.IsNullOrEmpty(tName)) tracks.Add(tName);
                            }
                            if (tracks.Count > 0) break;
                        }
                    }
                }
            }

            return (albumTitle, artist, year, tracks);
        }
        catch
        {
            return null;
        }
        finally { SearchGate.Release(); }
    }

    public static async Task<(string PlainLyrics, IReadOnlyList<LyricLine> TimedLyrics)?> FetchOnlineLyricsAsync(string artist, string title, string album)
    {
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)) return null;
        try
        {
            string url = $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(title)}";
            if (!string.IsNullOrWhiteSpace(album))
                url += $"&album_name={Uri.EscapeDataString(album)}";

            using var response = await Client.GetAsync(url);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string synced = Property(doc.RootElement, "syncedLyrics");
            string plain = Property(doc.RootElement, "plainLyrics");

            if (!string.IsNullOrWhiteSpace(synced))
            {
                var lines = TrackDetails.ParseLrc(synced);
                string cleanPlain = lines.Count > 0
                    ? string.Join(Environment.NewLine, lines.Select(l => l.Text))
                    : plain;
                return (cleanPlain, lines);
            }
            if (!string.IsNullOrWhiteSpace(plain))
            {
                return (plain, Array.Empty<LyricLine>());
            }
        }
        catch { }
        return null;
    }

    public static async Task<byte[]?> GetCoverAsync(Guid releaseId)
    {
        using var response = await Client.GetAsync($"https://coverartarchive.org/release/{releaseId}/front-500");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static string Property(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";
}
