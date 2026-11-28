using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Capsaicin;

public enum IptvKind { LiveTv, Radio, Movie }

/// <summary>One channel, radio station or movie from an M3U playlist or an Xtream Codes account.</summary>
public sealed record IptvChannel(string Name, string Url, string Group, string LogoUrl, IptvKind Kind)
{
    public const string TvPrefix = "📺 ";
    public const string RadioPrefix = "📻 ";
    public const string MoviePrefix = "🎬 ";

    public MediaEntry ToMediaEntry()
    {
        string prefix = Kind switch
        {
            IptvKind.Radio => RadioPrefix,
            IptvKind.Movie => MoviePrefix,
            _ => TvPrefix
        };
        return new MediaEntry(prefix + Name, Url, isRemote: true) { Group = Group };
    }
}

/// <summary>
/// Loads M3U playlists (URL or file) and Xtream Codes accounts.
/// Capsaicin is only a player: it ships no channels, and Xtream passwords are kept in memory only.
/// </summary>
public sealed class IptvClient
{
    private static readonly HttpClient http = CreateHttpClient();
    private static readonly Regex AttrRegex = new("([A-Za-z0-9_-]+)=\"([^\"]*)\"", RegexOptions.Compiled);
    private static readonly string[] AudioExtensions = [".mp3", ".aac", ".ogg", ".opus", ".flac", ".m4a", ".wav"];
    private static readonly string[] MovieExtensions = [".mp4", ".mkv", ".avi", ".mov", ".webm"];

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Capsaicin/0.4 (Windows)");
        return client;
    }

    // ----- Library helpers -------------------------------------------------

    public static bool IsIptvEntry(MediaEntry entry) =>
        entry.IsRemote &&
        (entry.Title.StartsWith(IptvChannel.TvPrefix, StringComparison.Ordinal) ||
         entry.Title.StartsWith(IptvChannel.RadioPrefix, StringComparison.Ordinal) ||
         entry.Title.StartsWith(IptvChannel.MoviePrefix, StringComparison.Ordinal));

    /// <summary>Live TV and movies go to the video surface; IPTV radio goes through the audio engine like other radio.</summary>
    public static bool IsIptvVideoEntry(MediaEntry entry) =>
        entry.IsRemote &&
        (entry.Title.StartsWith(IptvChannel.TvPrefix, StringComparison.Ordinal) ||
         entry.Title.StartsWith(IptvChannel.MoviePrefix, StringComparison.Ordinal));

    public static bool IsHls(string url)
    {
        string path = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.AbsolutePath : url;
        return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    private static string UrlExtension(string url)
    {
        string path = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.AbsolutePath : url;
        return Path.GetExtension(path).ToLowerInvariant();
    }

    // ----- M3U -------------------------------------------------------------

    public async Task<List<IptvChannel>> LoadM3uAsync(string source)
    {
        string s = (source ?? "").Trim().Trim('"');
        string text;

        if (File.Exists(s))
        {
            text = await File.ReadAllTextAsync(s);
        }
        else if (Uri.TryCreate(s, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
        {
            try
            {
                using var resp = await http.GetAsync(uri);
                resp.EnsureSuccessStatusCode();
                text = await resp.Content.ReadAsStringAsync();
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException("Couldn't download the playlist: " + ex.Message, ex);
            }
        }
        else
        {
            throw new ArgumentException("Enter an http(s) playlist URL, or pick an .m3u / .m3u8 file.");
        }

        var channels = ParseM3u(text);
        if (channels.Count == 0)
            throw new InvalidOperationException("The playlist loaded, but no playable http(s) channels were found in it. Check that it's an M3U playlist.");
        return channels;
    }

    public static List<IptvChannel> ParseM3u(string text)
    {
        var result = new List<IptvChannel>();
        string? pendingName = null;
        string group = "", logo = "", extGroup = "";
        bool radio = false;

        using var reader = new StringReader(text ?? "");
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            string line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;

            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in AttrRegex.Matches(line))
                    attrs[m.Groups[1].Value] = m.Groups[2].Value;

                pendingName = ExtractExtinfName(line);
                if (string.IsNullOrWhiteSpace(pendingName) && attrs.TryGetValue("tvg-name", out var tvgName))
                    pendingName = tvgName;
                group = attrs.TryGetValue("group-title", out var g) ? g.Trim() : "";
                logo = attrs.TryGetValue("tvg-logo", out var l) ? l.Trim() : "";
                radio = attrs.TryGetValue("radio", out var r) && r.Equals("true", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase))
            {
                extGroup = line[8..].Trim();
                continue;
            }

            if (line.StartsWith('#')) continue; // #EXTM3U, #EXTVLCOPT and other directives

            // URL line. Only http(s): Windows' built-in player can't open udp://, rtmp:// and similar.
            if (Uri.TryCreate(line, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
            {
                string name = !string.IsNullOrWhiteSpace(pendingName)
                    ? pendingName.Trim()
                    : (Path.GetFileNameWithoutExtension(u.AbsolutePath) is { Length: > 0 } stem ? stem : u.Host);

                string ext = UrlExtension(line);
                IptvKind kind = radio || AudioExtensions.Contains(ext)
                    ? IptvKind.Radio
                    : (MovieExtensions.Contains(ext) || u.AbsolutePath.Contains("/movie/", StringComparison.OrdinalIgnoreCase))
                        ? IptvKind.Movie
                        : IptvKind.LiveTv;

                result.Add(new IptvChannel(name, line, group.Length > 0 ? group : extGroup, logo, kind));
            }

            pendingName = null;
            group = logo = extGroup = "";
            radio = false;
        }

        return result;
    }

    /// <summary>The channel name is the text after the first comma that follows the quoted attributes.</summary>
    private static string ExtractExtinfName(string line)
    {
        int lastQuote = line.LastIndexOf('"');
        int comma = line.IndexOf(',', lastQuote >= 0 ? lastQuote : 0);
        return comma >= 0 && comma + 1 < line.Length ? line[(comma + 1)..].Trim() : "";
    }

    // ----- Xtream Codes ----------------------------------------------------

    public static string NormalizeXtreamServer(string rawServer)
    {
        string s = JellyfinClient.NormalizeServerUrl(rawServer); // adds http://, strips query/fragment and trailing '/'
        foreach (var suffix in new[] { "/player_api.php", "/get.php", "/xmltv.php" })
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                s = s[..^suffix.Length];
        }
        return s.TrimEnd('/');
    }

    public async Task<(List<IptvChannel> Channels, string AccountNote)> LoadXtreamAsync(
        string server, string username, string password, bool includeMovies)
    {
        string baseUrl = NormalizeXtreamServer(server);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ArgumentException("Enter a valid http(s) Xtream server URL (e.g. http://provider.example:8080).");
        if (string.IsNullOrWhiteSpace(username))
            throw new ArgumentException("Enter your Xtream username.");

        string user = username.Trim();
        string api = $"{baseUrl}/player_api.php?username={Uri.EscapeDataString(user)}&password={Uri.EscapeDataString(password ?? "")}";

        // 1) Sign in
        string note = "";
        string outputExt = "ts";
        using (var login = await GetJsonAsync(api, "sign in"))
        {
            var root = login.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("user_info", out var info))
                throw new InvalidOperationException("The server answered, but not like an Xtream Codes server. Check the URL.");

            if (Str(info, "auth") != "1")
                throw new InvalidOperationException("Invalid Xtream username or password.");

            string status = Str(info, "status");
            if (status.Equals("Expired", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("Banned", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"This Xtream account is {status.ToLowerInvariant()}.");

            // Prefer MPEG-TS: Windows' built-in player has a better chance with it than with HLS (.m3u8).
            if (info.TryGetProperty("allowed_output_formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
            {
                var allowed = formats.EnumerateArray().Select(f => f.ToString().ToLowerInvariant()).ToList();
                if (allowed.Count > 0 && !allowed.Contains("ts"))
                    outputExt = allowed.Contains("m3u8") ? "m3u8" : allowed[0];
            }

            if (long.TryParse(Str(info, "exp_date"), out long exp) && exp > 0)
                note = $"Account active until {DateTimeOffset.FromUnixTimeSeconds(exp).LocalDateTime:MMM d, yyyy}.";
            string maxConn = Str(info, "max_connections");
            if (maxConn.Length > 0)
                note += (note.Length > 0 ? " " : "") + $"Max {maxConn} connection(s).";
        }

        string u = Uri.EscapeDataString(user);
        string p = Uri.EscapeDataString(password ?? "");
        var channels = new List<IptvChannel>();

        // 2) Live TV (and radio, which some providers list in the same feed)
        var liveGroups = await GetCategoriesAsync(api + "&action=get_live_categories");
        using (var live = await GetJsonAsync(api + "&action=get_live_streams", "load live channels"))
        {
            foreach (var s in ArrayOf(live.RootElement))
            {
                string id = Str(s, "stream_id");
                if (id.Length == 0) continue;
                string name = Str(s, "name");
                bool isRadio = Str(s, "stream_type").Equals("radio_streams", StringComparison.OrdinalIgnoreCase);
                channels.Add(new IptvChannel(
                    name.Length > 0 ? name : "Channel " + id,
                    $"{baseUrl}/live/{u}/{p}/{id}.{outputExt}",
                    liveGroups.GetValueOrDefault(Str(s, "category_id"), ""),
                    Str(s, "stream_icon"),
                    isRadio ? IptvKind.Radio : IptvKind.LiveTv));
            }
        }

        // 3) Movies (optional; these lists can be very large)
        if (includeMovies)
        {
            var vodGroups = await GetCategoriesAsync(api + "&action=get_vod_categories");
            using var vod = await GetJsonAsync(api + "&action=get_vod_streams", "load movies");
            foreach (var s in ArrayOf(vod.RootElement))
            {
                string id = Str(s, "stream_id");
                if (id.Length == 0) continue;
                string ext = Str(s, "container_extension");
                if (ext.Length == 0) ext = "mp4";
                string name = Str(s, "name");
                channels.Add(new IptvChannel(
                    name.Length > 0 ? name : "Movie " + id,
                    $"{baseUrl}/movie/{u}/{p}/{id}.{ext}",
                    vodGroups.GetValueOrDefault(Str(s, "category_id"), ""),
                    Str(s, "stream_icon"),
                    IptvKind.Movie));
            }
        }

        if (channels.Count == 0)
            throw new InvalidOperationException("Signed in, but this Xtream account has no channels.");

        return (channels, note);
    }

    private static async Task<Dictionary<string, string>> GetCategoriesAsync(string url)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var doc = await GetJsonAsync(url, "load categories");
            foreach (var c in ArrayOf(doc.RootElement))
            {
                string id = Str(c, "category_id");
                if (id.Length > 0) map[id] = Str(c, "category_name").Trim();
            }
        }
        catch
        {
            // Categories are cosmetic; channels still load without them.
        }
        return map;
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, string what)
    {
        string body;
        try
        {
            body = await http.GetStringAsync(url);
        }
        catch (HttpRequestException ex)
        {
            // Don't echo the URL: it contains the password.
            throw new InvalidOperationException($"Couldn't {what} ({(ex.StatusCode is { } code ? (int)code + " " + code : ex.Message)}).", ex);
        }
        catch (TaskCanceledException ex)
        {
            throw new InvalidOperationException($"The server took too long to {what}.", ex);
        }

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Couldn't {what}: the server didn't send valid Xtream data.", ex);
        }
    }

    private static IEnumerable<JsonElement> ArrayOf(JsonElement el) =>
        el.ValueKind == JsonValueKind.Array ? el.EnumerateArray() : Enumerable.Empty<JsonElement>();

    /// <summary>Xtream servers send ids and flags as strings or numbers depending on the panel; accept both.</summary>
    private static string Str(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => ""
        };
    }
}
