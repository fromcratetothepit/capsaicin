using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Capsaicin;

public enum DjAiProvider { OpenAI, Gemini, Claude }

/// <summary>
/// AI DJ settings, saved in %LocalAppData%\Capsaicin\dj-ai.json. The user brings their own API key from
/// OpenAI (ChatGPT), Google (Gemini) or Anthropic (Claude); it is DPAPI-encrypted for their Windows account.
/// </summary>
public sealed class DjAiSettings
{
    public DjAiProvider Provider { get; set; } = DjAiProvider.Claude;
    public string Model { get; set; } = "";
    public string ApiKeyProtected { get; set; } = "";
    /// <summary>The DJ mode "new to DJing?" hint was dismissed.</summary>
    public bool HintDismissed { get; set; }

    // Model names change over time, so these are only starting points; the user can type any model their account has.
    public static string DefaultModel(DjAiProvider p) => p switch
    {
        DjAiProvider.OpenAI => "gpt-4.1-mini",
        DjAiProvider.Gemini => "gemini-2.5-flash",
        _ => "claude-sonnet-5-5"
    };

    public static string KeyPage(DjAiProvider p) => p switch
    {
        DjAiProvider.OpenAI => "https://platform.openai.com/api-keys",
        DjAiProvider.Gemini => "https://aistudio.google.com/apikey",
        _ => "https://console.anthropic.com/settings/keys"
    };

    public static string ProviderName(DjAiProvider p) => p switch
    {
        DjAiProvider.OpenAI => "ChatGPT (OpenAI)",
        DjAiProvider.Gemini => "Gemini (Google)",
        _ => "Claude (Anthropic)"
    };

    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) ? DefaultModel(Provider) : Model.Trim();
    public string ApiKey => Dpapi.Unprotect(ApiKeyProtected);
    public bool IsConfigured => !string.IsNullOrEmpty(ApiKeyProtected);

    private static readonly string FilePath = Path.Combine(AppPaths.DataDirectory, "dj-ai.json");

    public static DjAiSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<DjAiSettings>(File.ReadAllText(FilePath)) ?? new DjAiSettings();
        }
        catch { }
        return new DjAiSettings();
    }

    public void Save(string? newApiKey)
    {
        if (newApiKey != null) ApiKeyProtected = Dpapi.Protect(newApiKey.Trim());
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>One song in the AI's set, with how to mix into it.</summary>
public sealed record DjPlannedTrack(MediaEntry Entry, string Transition, int Bars, string Why);

/// <summary>
/// Asks the user's chosen AI to plan a DJ set from their own library: which songs, in what order, and how to mix
/// between them. The AI only plans; Capsaicin's mixer does the beatmatching and transitions. Only song titles,
/// artists, albums and BPMs are sent, never audio or file paths.
/// </summary>
public static class DjAiPlanner
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    public static async Task<(List<DjPlannedTrack> Set, string Vibe)> PlanSetAsync(
        DjAiSettings settings, IReadOnlyList<MediaEntry> candidates, MediaEntry? nowPlaying, string request, int length,
        CancellationToken token)
    {
        if (!settings.IsConfigured) throw new InvalidOperationException("Add your AI key first (AI DJ settings).");
        string key = settings.ApiKey;
        if (key.Length == 0) throw new InvalidOperationException("Your saved AI key couldn't be read. Enter it again in AI DJ settings.");

        var lines = new StringBuilder();
        for (int i = 0; i < candidates.Count; i++)
        {
            var e = candidates[i];
            var info = DjTrackCache.Get(e.Source);
            string bpm = info is { Bpm: > 0 } ? $" | {info.Bpm:0} BPM" : "";
            string album = string.IsNullOrWhiteSpace(e.FolderAlbum) ? "" : $" | album: {e.FolderAlbum}";
            lines.AppendLine($"{i}: {e.DisplayArtist} - {e.DisplayTitle}{album}{bpm}");
        }

        string now = nowPlaying == null ? "nothing yet" : $"{nowPlaying.DisplayArtist} - {nowPlaying.DisplayTitle}";
        string vibe = string.IsNullOrWhiteSpace(request) ? "a fun set that flows well; build energy gradually" : request.Trim();

        string prompt = $$"""
You are a skilled club DJ planning a set from the listener's own music library.
Pick {{length}} songs from the numbered list below, in play order, so the set flows: compatible tempos where possible,
sensible genre and era moves, and an energy curve that fits the request. Don't repeat songs or artists back to back.
Now playing: {{now}}
Request: {{vibe}}

For each song choose how to mix INTO it from the previous one:
- "blend": long beatmatched mix with a bass swap (best when tempos are within about 8%)
- "echo": the old song echoes out as the new one drops (good for big tempo or genre changes)
- "cut": quick cut on the beat (high energy, or when nothing else fits)
and "bars": how long the transition lasts (4, 8, 16 or 32).

Reply with JSON only, no other text:
{"vibe":"one short sentence describing the set","set":[{"id":12,"transition":"blend","bars":16,"why":"short reason"}]}

Library:
{{lines}}
""";

        string text = settings.Provider switch
        {
            DjAiProvider.OpenAI => await AskOpenAiAsync(key, settings.EffectiveModel, prompt, token),
            DjAiProvider.Gemini => await AskGeminiAsync(key, settings.EffectiveModel, prompt, token),
            _ => await AskClaudeAsync(key, settings.EffectiveModel, prompt, token)
        };

        return Parse(text, candidates);
    }

    private static (List<DjPlannedTrack>, string) Parse(string text, IReadOnlyList<MediaEntry> candidates)
    {
        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new InvalidOperationException("The AI didn't send back a set list. Try again.");

        using var doc = JsonDocument.Parse(text[start..(end + 1)]);
        var root = doc.RootElement;
        string vibe = root.TryGetProperty("vibe", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var set = new List<DjPlannedTrack>();
        var used = new HashSet<int>();
        if (root.TryGetProperty("set", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idProp) || !idProp.TryGetInt32(out int id)) continue;
                if (id < 0 || id >= candidates.Count || !used.Add(id)) continue;
                string transition = item.TryGetProperty("transition", out var t) ? (t.GetString() ?? "blend").ToLowerInvariant() : "blend";
                if (transition is not ("blend" or "echo" or "cut")) transition = "blend";
                int bars = item.TryGetProperty("bars", out var b) && b.TryGetInt32(out int bv) ? bv : 8;
                bars = bars switch { <= 4 => 4, <= 8 => 8, <= 16 => 16, _ => 32 };
                string why = item.TryGetProperty("why", out var w) ? w.GetString() ?? "" : "";
                set.Add(new DjPlannedTrack(candidates[id], transition, bars, why));
            }
        }
        if (set.Count == 0) throw new InvalidOperationException("The AI's set list was empty. Try again or change the request.");
        return (set, vibe);
    }

    private static async Task<string> AskOpenAiAsync(string key, string model, string prompt, CancellationToken token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        req.Content = Json(new { model, messages = new[] { new { role = "user", content = prompt } } });
        using var doc = await SendAsync(req, "OpenAI", token);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private static async Task<string> AskGeminiAsync(string key, string model, string prompt, CancellationToken token)
    {
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.TryAddWithoutValidation("x-goog-api-key", key);
        req.Content = Json(new { contents = new[] { new { parts = new[] { new { text = prompt } } } } });
        using var doc = await SendAsync(req, "Gemini", token);
        var parts = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
        var sb = new StringBuilder();
        foreach (var p in parts.EnumerateArray())
            if (p.TryGetProperty("text", out var t)) sb.Append(t.GetString());
        return sb.ToString();
    }

    private static async Task<string> AskClaudeAsync(string key, string model, string prompt, CancellationToken token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.TryAddWithoutValidation("x-api-key", key);
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        req.Content = Json(new { model, max_tokens = 2000, messages = new[] { new { role = "user", content = prompt } } });
        using var doc = await SendAsync(req, "Claude", token);
        var sb = new StringBuilder();
        foreach (var block in doc.RootElement.GetProperty("content").EnumerateArray())
            if (block.TryGetProperty("text", out var t)) sb.Append(t.GetString());
        return sb.ToString();
    }

    private static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> SendAsync(HttpRequestMessage req, string who, CancellationToken token)
    {
        using var resp = await Http.SendAsync(req, token);
        string body = await resp.Content.ReadAsStringAsync(token);
        if (!resp.IsSuccessStatusCode)
        {
            string detail = body.Length > 300 ? body[..300] + "…" : body;
            string hint = (int)resp.StatusCode switch
            {
                401 or 403 => "Check your API key.",
                404 => "Check the model name in AI DJ settings.",
                429 => "Rate limit or no credit left on that account.",
                _ => ""
            };
            throw new InvalidOperationException($"{who} said {(int)resp.StatusCode}. {hint}\n{detail}".Trim());
        }
        return JsonDocument.Parse(body);
    }
}
