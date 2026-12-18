using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Capsaicin;

public sealed class JellyfinClient
{
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string NormalizeServerUrl(string rawServer)
    {
        string s = (rawServer ?? "").Trim();
        if (string.IsNullOrEmpty(s))
            return "";

        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            s = "http://" + s;
        }

        // Strip fragment (#!...) or query string if user copied URL from their browser address bar
        int hashIdx = s.IndexOf('#');
        if (hashIdx >= 0) s = s[..hashIdx];
        int queryIdx = s.IndexOf('?');
        if (queryIdx >= 0) s = s[..queryIdx];

        s = s.TrimEnd('/');

        // Strip trailing /web/index.html or /web if copied from Jellyfin Web UI
        if (s.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase))
            s = s[..^"/web/index.html".Length];
        else if (s.EndsWith("/web", StringComparison.OrdinalIgnoreCase))
            s = s[..^"/web".Length];

        return s.TrimEnd('/');
    }

    public static string CleanToken(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey)) return "";
        // Remove any accidental quotes, whitespace, or control chars from clipboard copy-paste
        var sb = new StringBuilder(rawKey.Length);
        foreach (char c in rawKey.Trim())
        {
            if (!char.IsWhiteSpace(c) && !char.IsControl(c) && c != '"' && c != '\'')
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static void AttachAuthHeaders(HttpRequestMessage req, string? token)
    {
        string authValue = string.IsNullOrWhiteSpace(token)
            ? "MediaBrowser Client=\"Capsaicin\", Device=\"Windows PC\", DeviceId=\"Capsaicin-Win11\", Version=\"1.0.0\""
            : $"MediaBrowser Client=\"Capsaicin\", Device=\"Windows PC\", DeviceId=\"Capsaicin-Win11\", Version=\"1.0.0\", Token=\"{token}\"";

        req.Headers.TryAddWithoutValidation("Authorization", authValue);
        req.Headers.TryAddWithoutValidation("X-Emby-Authorization", authValue);

        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.TryAddWithoutValidation("X-Emby-Token", token);
            req.Headers.TryAddWithoutValidation("X-MediaBrowser-Token", token);
        }
    }

    public async Task<(string Token, string? UserId)> AuthenticateByNameAsync(string serverUrl, string username, string password)
    {
        string baseUrl = NormalizeServerUrl(serverUrl);
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/Users/AuthenticateByName");
        AttachAuthHeaders(req, null);
        string payload = JsonSerializer.Serialize(new { Username = username.Trim(), Pw = password ?? "" });
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var resp = await http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Invalid Jellyfin username or password (401 Unauthorized).");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        string token = doc.RootElement.TryGetProperty("AccessToken", out var tokProp) ? (tokProp.GetString() ?? "") : "";
        string? userId = null;
        if (doc.RootElement.TryGetProperty("User", out var userProp) && userProp.TryGetProperty("Id", out var idProp))
            userId = idProp.GetString();

        if (string.IsNullOrEmpty(token))
            throw new InvalidOperationException("Jellyfin server did not return an AccessToken.");

        return (token, userId);
    }

    public async Task<List<MediaEntry>> GetLibraryAsync(string server, string key, string? username = null, string? password = null)
    {
        string baseUrl = NormalizeServerUrl(server);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
            throw new ArgumentException("Enter a valid http(s) Jellyfin URL (e.g. http://192.168.4.32:8096).");

        string token = CleanToken(key);
        string? userId = null;

        // If username was provided instead of an API key (or if API key is blank), authenticate by username/password
        if (string.IsNullOrEmpty(token) && !string.IsNullOrWhiteSpace(username))
        {
            var auth = await AuthenticateByNameAsync(baseUrl, username, password ?? "");
            token = auth.Token;
            userId = auth.UserId;
        }

        if (string.IsNullOrEmpty(token))
            throw new ArgumentException("Please enter your Jellyfin API Key (or Jellyfin Username & Password).");

        // Try to resolve primary UserId via /Users if not yet known (some Jellyfin 10.9/10.10 endpoints scope Items by UserId)
        if (string.IsNullOrEmpty(userId))
        {
            try
            {
                using var usersReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/Users?api_key={Uri.EscapeDataString(token)}");
                AttachAuthHeaders(usersReq, token);
                using var usersResp = await http.SendAsync(usersReq);
                if (usersResp.IsSuccessStatusCode)
                {
                    using var usersDoc = JsonDocument.Parse(await usersResp.Content.ReadAsStringAsync());
                    if (usersDoc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var u in usersDoc.RootElement.EnumerateArray())
                        {
                            if (u.TryGetProperty("Id", out var uid))
                            {
                                userId = uid.GetString();
                                if (!string.IsNullOrEmpty(userId)) break;
                            }
                        }
                    }
                }
                else if (usersResp.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(username))
                {
                    // Fallback to username/password if API key failed but username was also filled in
                    var auth = await AuthenticateByNameAsync(baseUrl, username, password ?? "");
                    token = auth.Token;
                    userId = auth.UserId;
                }
            }
            catch { }
        }

        string itemsEndpoint = !string.IsNullOrEmpty(userId)
            ? $"{baseUrl}/Users/{Uri.EscapeDataString(userId)}/Items?Recursive=true&IncludeItemTypes=Audio,Movie,Episode,MusicVideo,Video&Limit=5000&Fields=Path,Artists,Album&api_key={Uri.EscapeDataString(token)}"
            : $"{baseUrl}/Items?Recursive=true&IncludeItemTypes=Audio,Movie,Episode,MusicVideo,Video&Limit=5000&Fields=Path,Artists,Album&api_key={Uri.EscapeDataString(token)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, itemsEndpoint);
        AttachAuthHeaders(req, token);
        using var response = await http.SendAsync(req);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException(
                "Jellyfin returned 401 (Unauthorized).\n\n" +
                "• Make sure your API Key was created in Jellyfin Dashboard → Administration → Dashboard → Advanced → API Keys (click '+' to create a key).\n" +
                "• Or switch to the Username & Password login fields in the Connect Jellyfin window.");
        }

        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var entries = new List<MediaEntry>();
        if (!doc.RootElement.TryGetProperty("Items", out var itemsArray))
            return entries;

        foreach (var item in itemsArray.EnumerateArray())
        {
            if (!item.TryGetProperty("Id", out var idProp) || !item.TryGetProperty("Name", out var nameProp))
                continue;

            string itemId = idProp.GetString() ?? "";
            string itemName = nameProp.GetString() ?? "Untitled";
            string type = item.TryGetProperty("Type", out var t) ? (t.GetString() ?? "") : "";

            string artist = "";
            if (item.TryGetProperty("AlbumArtist", out var aa) && !string.IsNullOrWhiteSpace(aa.GetString()))
            {
                artist = aa.GetString()!;
            }
            else if (item.TryGetProperty("Artists", out var arts) && arts.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in arts.EnumerateArray())
                {
                    if (!string.IsNullOrWhiteSpace(a.GetString()))
                    {
                        artist = a.GetString()!;
                        break;
                    }
                }
            }

            string stream = type == "Audio"
                ? $"{baseUrl}/Audio/{Uri.EscapeDataString(itemId)}/stream?static=true&api_key={Uri.EscapeDataString(token)}"
                : $"{baseUrl}/Videos/{Uri.EscapeDataString(itemId)}/stream?static=true&api_key={Uri.EscapeDataString(token)}";

            string displayTitle = string.IsNullOrWhiteSpace(artist)
                ? $"☁ {itemName}"
                : $"☁ {artist} - {itemName}";

            string year = item.TryGetProperty("ProductionYear", out var yearProp) && yearProp.ValueKind == JsonValueKind.Number
                ? yearProp.GetInt32().ToString()
                : "";

            entries.Add(new MediaEntry(displayTitle, stream, true)
            {
                PosterUrl = GetPosterUrl(baseUrl, token, item, itemId, type),
                Year = year
            });
        }

        return entries;
    }

    /// <summary>
    /// Best portrait image for the poster grid: the series poster for episodes, the album cover for songs,
    /// otherwise the item's own Primary image. Empty when Jellyfin has no image, so the card shows its placeholder.
    /// </summary>
    private static string GetPosterUrl(string baseUrl, string token, JsonElement item, string itemId, string type)
    {
        static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        string? ownTag = item.TryGetProperty("ImageTags", out var tags) && tags.ValueKind == JsonValueKind.Object
            ? Str(tags, "Primary")
            : null;

        string? imageItemId = null;
        string? imageTag = null;

        if (type == "Episode" && Str(item, "SeriesId") is { Length: > 0 } seriesId && Str(item, "SeriesPrimaryImageTag") is { Length: > 0 } seriesTag)
        {
            imageItemId = seriesId;
            imageTag = seriesTag;
        }
        else if (!string.IsNullOrEmpty(ownTag))
        {
            imageItemId = itemId;
            imageTag = ownTag;
        }
        else if (type == "Audio" && Str(item, "AlbumId") is { Length: > 0 } albumId && Str(item, "AlbumPrimaryImageTag") is { Length: > 0 } albumTag)
        {
            imageItemId = albumId;
            imageTag = albumTag;
        }

        if (imageItemId is null || imageTag is null) return "";

        return $"{baseUrl}/Items/{Uri.EscapeDataString(imageItemId)}/Images/Primary" +
               $"?fillHeight=330&quality=85&tag={Uri.EscapeDataString(imageTag)}&api_key={Uri.EscapeDataString(token)}";
    }
}
