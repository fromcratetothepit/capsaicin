using System.IO;
using System.Text.Json;

namespace Capsaicin;

/// <summary>
/// The Live TV source the user chose to remember (an M3U playlist or an Xtream login), saved in
/// %LocalAppData%\Capsaicin\livetv.json so channels can be reloaded at startup.
/// The Xtream password is encrypted with Windows DPAPI (CurrentUser scope): only the same Windows account on the
/// same PC can decrypt it. It is never written in plain text. Channel lists themselves are still not saved,
/// because Xtream stream URLs contain the password.
/// </summary>
public sealed class IptvSavedSource
{
    public string M3uSource { get; set; } = "";
    public string XtreamServer { get; set; } = "";
    public string XtreamUser { get; set; } = "";
    /// <summary>Base64 of the DPAPI-protected password bytes. Empty when there is no password.</summary>
    public string XtreamPasswordProtected { get; set; } = "";
    public bool IncludeMovies { get; set; }

    public bool UseXtream => string.IsNullOrWhiteSpace(M3uSource);

    public bool IsUsable => UseXtream
        ? !string.IsNullOrWhiteSpace(XtreamServer) && !string.IsNullOrWhiteSpace(XtreamUser)
        : !string.IsNullOrWhiteSpace(M3uSource);
}

internal static class IptvSourceStore
{
    private static readonly string FilePath = Path.Combine(AppPaths.DataDirectory, "livetv.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static IptvSavedSource? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var saved = JsonSerializer.Deserialize<IptvSavedSource>(File.ReadAllText(FilePath), JsonOptions);
            return saved is { IsUsable: true } ? saved : null;
        }
        catch
        {
            return null; // a damaged file just means "nothing remembered"
        }
    }

    public static void Save(string m3uSource, string server, string user, string password, bool includeMovies)
    {
        try
        {
            bool xtream = string.IsNullOrWhiteSpace(m3uSource);
            var saved = new IptvSavedSource
            {
                M3uSource = m3uSource,
                XtreamServer = xtream ? server : "",
                XtreamUser = xtream ? user : "",
                XtreamPasswordProtected = xtream ? Dpapi.Protect(password) : "",
                IncludeMovies = includeMovies
            };
            Directory.CreateDirectory(AppPaths.DataDirectory);
            string tempFile = FilePath + ".tmp";
            File.WriteAllText(tempFile, JsonSerializer.Serialize(saved, JsonOptions));
            File.Move(tempFile, FilePath, overwrite: true);
        }
        catch
        {
            // Remembering is a convenience; never fail a channel load over it.
        }
    }

    public static void Forget()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch
        {
        }
    }

    public static string GetPassword(IptvSavedSource saved) => Dpapi.Unprotect(saved.XtreamPasswordProtected);
}
