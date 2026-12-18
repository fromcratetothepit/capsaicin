using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Capsaicin;

public sealed class SavedLibraryState
{
    public List<string> ScannedFolders { get; set; } = new();
    public List<string> TrackPaths { get; set; } = new();
    public List<string> LikedTrackPaths { get; set; } = new();
    public Dictionary<string, int> PlayCounts { get; set; } = new();
    public Dictionary<string, double> ResumePositionsSeconds { get; set; } = new();
    public List<string> RecentPaths { get; set; } = new();
    public Dictionary<string, string> ArtistAliases { get; set; } = new();
    public Dictionary<string, string> TagArtists { get; set; } = new();
    public Dictionary<string, string> SavedStreams { get; set; } = new();
    public Dictionary<string, List<string>> CustomPlaylists { get; set; } = new();
    public double Volume { get; set; } = 75;
    public bool IsShuffle { get; set; }
    public int EqPresetIndex { get; set; }
    public double[]? CustomEqGains { get; set; }
    public int ThemeIndex { get; set; } = 0;
    public bool TubeWarmthEnabled { get; set; }
    public bool CrossfeedEnabled { get; set; }
    public bool AutoLevelEnabled { get; set; } = true;
    public bool AutoEqEnabled { get; set; }
    public bool ExclusiveMode { get; set; }
    public string OutputDeviceId { get; set; } = "";
    public bool AutoCheckUpdates { get; set; } = true;
}

public sealed class PlaylistGroup
{
    public string Name { get; init; } = "";
    public string Icon { get; init; } = "🌶";
    public List<MediaEntry> Tracks { get; init; } = new();
    public string SidebarLabel => $"{Icon} {Name} ({Tracks.Count:N0})";
}

public sealed class AlbumGroup : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim LocalCoverGate = new(6);
    private BitmapSource? cover;
    private bool coverLoaded;

    public string AlbumTitle { get; init; } = "";
    public string ArtistName { get; init; } = "";
    public List<MediaEntry> Tracks { get; init; } = new();
    public string RepresentativePath => Tracks.Count > 0 ? Tracks[0].Source : "";
    public string TrackCountText => Tracks.Count == 1 ? "1 track" : $"{Tracks.Count:N0} tracks";
    public string SidebarLabel => string.IsNullOrWhiteSpace(ArtistName)
        ? $"{AlbumTitle} ({Tracks.Count})"
        : $"{AlbumTitle} · {ArtistName} ({Tracks.Count})";

    public BitmapSource? Cover
    {
        get
        {
            if (!coverLoaded)
            {
                coverLoaded = true;
                _ = LoadCoverAsync();
            }
            return cover;
        }
        private set
        {
            cover = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasCover)));
        }
    }

    public bool HasCover => cover is not null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private async Task LoadCoverAsync()
    {
        if (string.IsNullOrEmpty(RepresentativePath)) return;

        BitmapSource? loaded = null;
        await LocalCoverGate.WaitAsync();
        try
        {
            loaded = await Task.Run(() =>
            {
                foreach (var t in Tracks.Take(3))
                {
                    var bmp = AlbumArtwork.ReadThumbnail(t.Source, 240);
                    if (bmp is not null) return bmp;
                }
                return null;
            });
        }
        finally
        {
            LocalCoverGate.Release();
        }

        // If no local folder cover or embedded tag cover exists on disk, fetch & cache official album art online
        if (loaded is null)
        {
            string? sampleTitle = Tracks.FirstOrDefault()?.DisplayTitle;
            loaded = await AlbumArtwork.FetchOnlineCoverAsync(ArtistName, AlbumTitle, sampleTitle, RepresentativePath, 240);
        }

        if (loaded is not null)
        {
            var disp = System.Windows.Application.Current?.Dispatcher;
            if (disp is not null && !disp.CheckAccess())
                _ = disp.BeginInvoke(() => Cover = loaded);
            else
                Cover = loaded;
        }
    }
}

public sealed class ArtistGroup : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim LocalCoverGate = new(6);
    private BitmapSource? photo;
    private bool photoLoaded;

    public string ArtistName { get; init; } = "";
    public int AlbumCount { get; init; }
    public List<MediaEntry> Tracks { get; init; } = new();
    public string SummaryText => $"{AlbumCount:N0} {(AlbumCount == 1 ? "album" : "albums")} · {Tracks.Count:N0} tracks";
    public string Initial => string.IsNullOrWhiteSpace(ArtistName) ? "?" : ArtistName.Trim()[..1].ToUpperInvariant();

    /// <summary>Artist photo (Deezer), falling back to one of the artist's album covers. Loads lazily.</summary>
    public BitmapSource? Photo
    {
        get
        {
            if (!photoLoaded)
            {
                photoLoaded = true;
                _ = LoadPhotoAsync();
            }
            return photo;
        }
        private set
        {
            photo = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Photo)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private async Task LoadPhotoAsync()
    {
        BitmapSource? loaded = await ArtistArtwork.FetchArtistPhotoAsync(ArtistName, 240);

        if (loaded is null && Tracks.Count > 0)
        {
            await LocalCoverGate.WaitAsync();
            try
            {
                loaded = await Task.Run(() =>
                {
                    foreach (var t in Tracks.Where(t => !t.IsRemote).Take(4))
                    {
                        var bmp = AlbumArtwork.ReadThumbnail(t.Source, 240);
                        if (bmp is not null) return bmp;
                    }
                    return null;
                });
            }
            finally
            {
                LocalCoverGate.Release();
            }
        }

        if (loaded is null) return;
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp is not null && !disp.CheckAccess())
            _ = disp.BeginInvoke(() => Photo = loaded);
        else
            Photo = loaded;
    }
}

internal static class LibraryStore
{
    private static readonly string StoreDirectory = AppPaths.DataDirectory;

    private static readonly string StoreFilePath = Path.Combine(StoreDirectory, "library.json");

    private static readonly string BackupFilePath = Path.Combine(StoreDirectory, "library.backup.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static SavedLibraryState Load()
    {
        try
        {
            if (!File.Exists(StoreFilePath))
                return new SavedLibraryState();

            var json = File.ReadAllText(StoreFilePath);
            return JsonSerializer.Deserialize<SavedLibraryState>(json, JsonOptions) ?? new SavedLibraryState();
        }
        catch
        {
            return new SavedLibraryState();
        }
    }

    /// <summary>Synchronous save, for when the app is about to exit.</summary>
    public static void Save(SavedLibraryState state)
    {
        try
        {
            Directory.CreateDirectory(StoreDirectory);
            var tempFile = StoreFilePath + ".tmp";
            File.WriteAllText(tempFile, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(tempFile, StoreFilePath, overwrite: true);
        }
        catch
        {
        }
    }

    /// <summary>Copies library.json to library.backup.json (called after a library with songs loads fine).</summary>
    public static void BackupCurrent()
    {
        try
        {
            if (File.Exists(StoreFilePath))
                File.Copy(StoreFilePath, BackupFilePath, overwrite: true);
        }
        catch
        {
        }
    }

    public static async Task SaveAsync(SavedLibraryState state)
    {
        try
        {
            Directory.CreateDirectory(StoreDirectory);
            var tempFile = StoreFilePath + ".tmp";
            var json = JsonSerializer.Serialize(state, JsonOptions);
            await File.WriteAllTextAsync(tempFile, json);
            File.Move(tempFile, StoreFilePath, overwrite: true);
        }
        catch
        {
        }
    }
}
