using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;

namespace Capsaicin;

public sealed record MediaEntry : INotifyPropertyChanged
{
    private static readonly Regex NumberPrefix = new(@"^(?:[\(\[]?(?<number>\d{1,3})[\)\]]?(?:\s*[._-]+\s*|\s+))+", RegexOptions.Compiled);
    private static readonly Regex PureTrackNumber = new(@"^[\(\[]?\d{1,3}[\)\]]?$", RegexOptions.Compiled);
    private static readonly Regex TrailingExtensions = new(@"\.(flac|mp3|wav|ogg|m4a|aac|mp4|mkv|avi|mov|webm)+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private bool isPlaying;
    private bool isLiked;

    public string Title { get; }
    public string Source { get; }
    public bool IsRemote { get; }
    public string Extension { get; }
    public string FolderAlbum { get; }
    public string FolderArtist { get; }

    /// <summary>Channel group for Live TV / IPTV entries (e.g. "News"). Empty for everything else.</summary>
    public string Group { get; init; } = "";

    /// <summary>Poster / cover image link for Jellyfin items (shown in the poster grid). Empty for everything else.</summary>
    public string PosterUrl { get; init; } = "";

    /// <summary>Release year for Jellyfin items, e.g. "1990". Empty when unknown.</summary>
    public string Year { get; init; } = "";

    /// <summary>Poster image for the Jellyfin poster grid, downloaded on first use (PosterCache). No backing field, so record equality is unchanged.</summary>
    public System.Windows.Media.ImageSource? Poster => PosterCache.Get(PosterUrl);

    /// <summary>Title for poster cards: the Jellyfin "☁ " marker removed.</summary>
    public string PosterTitle => Title.StartsWith("☁") ? Title.TrimStart('☁').Trim() : DisplayTitle;

    public MediaEntry(string title, string source, bool isRemote = false)
    {
        Title = title;
        Source = source;
        IsRemote = isRemote;
        Extension = isRemote ? "" : Path.GetExtension(source).ToLowerInvariant();

        if (!isRemote)
        {
            var albumDir = Path.GetDirectoryName(source);
            FolderAlbum = albumDir is not null ? Path.GetFileName(albumDir) : "";
            var artistDir = albumDir is not null ? Path.GetDirectoryName(albumDir) : null;
            FolderArtist = artistDir is not null ? Path.GetFileName(artistDir) : "";
        }
        else
        {
            FolderAlbum = "";
            FolderArtist = "";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsPlaying
    {
        get => isPlaying;
        internal set
        {
            if (isPlaying == value) return;
            isPlaying = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlaying)));
        }
    }

    public bool IsLiked
    {
        get => isLiked;
        internal set
        {
            if (isLiked == value) return;
            isLiked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLiked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LikeIcon)));
        }
    }

    public string LikeIcon => isLiked ? "♥" : "♡";

    private string CleanName
    {
        get
        {
            if (IsRemote) return Title;
            var name = Path.GetFileNameWithoutExtension(Title);
            name = TrailingExtensions.Replace(name, "");
            return name.TrimStart('.', '_').Trim();
        }
    }

    private string WithoutNumber => IsRemote ? Title : NumberPrefix.Replace(CleanName, "", 1).Trim();
    private int ArtistSeparator => IsRemote ? -1 : WithoutNumber.IndexOf(" - ", StringComparison.Ordinal);

    public string TrackNumber
    {
        get
        {
            if (IsRemote) return "";
            var match = NumberPrefix.Match(CleanName);
            if (!match.Success) return "";
            return int.TryParse(match.Groups["number"].Value, out int n) ? n.ToString("00") : match.Groups["number"].Value;
        }
    }

    public int TrackSortNumber => int.TryParse(TrackNumber, out int n) ? n : int.MaxValue;

    public string DisplayTitle => ArtistSeparator < 0 ? WithoutNumber : WithoutNumber[(ArtistSeparator + 3)..].Trim();

    /// <summary>
    /// "Show this artist as…" names chosen with Merge / Rename Artist (saved in library.json as ArtistAliases).
    /// Key: the artist name worked out from folders/file names. Value: the name to show and group under.
    /// </summary>
    internal static Dictionary<string, string> ArtistAliases { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal static string ResolveArtist(string name) =>
        !string.IsNullOrEmpty(name) && ArtistAliases.TryGetValue(name, out var shown) ? shown : name;

    public string DisplayArtist => IsRemote ? RawDisplayArtist : ResolveArtist(RawDisplayArtist);

    /// <summary>
    /// The file's Album Artist tag, when known (Refresh from Tags, or saved in the tag editor).
    /// When set, it decides the artist instead of the folder / file name.
    /// </summary>
    public string TagArtist { get; internal set; } = "";

    private string RawDisplayArtist
    {
        get
        {
            if (IsRemote && Group.Length > 0)
                return Group;
            if (!IsRemote && TagArtist.Length > 0)
                return TagArtist;
            if (ArtistSeparator >= 0)
            {
                string candidate = WithoutNumber[..ArtistSeparator].Trim();
                if (!PureTrackNumber.IsMatch(candidate))
                    return candidate;
            }
            return string.IsNullOrWhiteSpace(FolderArtist) || PureTrackNumber.IsMatch(FolderArtist)
                ? FolderAlbum
                : FolderArtist;
        }
    }

    public string LibraryRowText => string.IsNullOrEmpty(TrackNumber)
        ? DisplayTitle
        : $"{TrackNumber}. {DisplayTitle}";

    public override string ToString() => LibraryRowText;

    public static bool IsValidMediaFile(string path, HashSet<string> allowedExtensions)
    {
        var fileName = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(fileName)) return false;

        if (fileName.StartsWith('.') || fileName.StartsWith("._", StringComparison.Ordinal) || fileName.StartsWith("~$", StringComparison.Ordinal))
            return false;

        var ext = Path.GetExtension(fileName);
        if (!allowedExtensions.Contains(ext)) return false;

        var stem = Path.GetFileNameWithoutExtension(fileName).Trim('.', '_', ' ');
        if (stem.Length == 0) return false;

        var directory = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(directory))
        {
            var segment = Path.GetFileName(directory);
            if (!string.IsNullOrEmpty(segment))
            {
                if (segment.StartsWith('.') ||
                    segment.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            var parent = Path.GetDirectoryName(directory);
            if (parent == directory) break;
            directory = parent;
        }

        return true;
    }
}
