using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Capsaicin;

/// <summary>One card on the home screen: an album (with cover) or a station / channel (with a glyph).</summary>
public sealed class HomeTile
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public AlbumGroup? Album { get; init; }
    public MediaEntry? Entry { get; init; }
    public string Glyph { get; init; } = "";
    public bool HasGlyph => Glyph.Length > 0;
}

public sealed class HomeRow
{
    public string Title { get; init; } = "";
    public string Hint { get; init; } = "";
    public List<HomeTile> Tiles { get; init; } = new();
}

// Axon-style home screen shown on the stage while nothing is playing:
// Jump Back In, Heavy Rotation, Rediscover, and Radio & Live TV rows.
public partial class MainWindow
{
    private const int MaxRecentPaths = 60;
    private const int TilesPerRow = 20;
    private readonly List<string> recentPaths = new();
    private bool homeHooked;
    private bool homeUpdateQueued;
    private bool homeRequested; // Home clicked in the sidebar: show it even while something plays

    private void InitializeHome()
    {
        if (homeHooked) return;
        homeHooked = true;

        var visibility = DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement));
        visibility.AddValueChanged(VideoPlaceholderPanel, (_, _) => QueueHomeUpdate());
        visibility.AddValueChanged(AlbumBrowserPanel, (_, _) => QueueHomeUpdate());
        QueueHomeUpdate();
    }

    /// <summary>
    /// Deferred so a track change (which briefly resets the stage) doesn't flash the home screen:
    /// by the time this runs, LoadAndPlay has already set playingEntry.
    /// </summary>
    private void QueueHomeUpdate()
    {
        if (homeUpdateQueued) return;
        homeUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            homeUpdateQueued = false;
            if (!closed) UpdateHomeVisibility();
        });
    }

    private void RememberRecent(MediaEntry entry)
    {
        if (entry.IsRemote) return;
        recentPaths.RemoveAll(p => string.Equals(p, entry.Source, StringComparison.OrdinalIgnoreCase));
        recentPaths.Insert(0, entry.Source);
        if (recentPaths.Count > MaxRecentPaths)
            recentPaths.RemoveRange(MaxRecentPaths, recentPaths.Count - MaxRecentPaths);
    }

    /// <summary>The home screen takes the empty-stage slot, unless the library is empty (then the logo shows).</summary>
    private void UpdateHomeVisibility()
    {
        bool albumBrowserOpen = AlbumBrowserPanel.Visibility == Visibility.Visible;
        if (albumBrowserOpen) homeRequested = false;

        bool stageIdle = playingEntry is null &&
                         VideoPlaceholderPanel.Visibility == Visibility.Visible &&
                         !albumBrowserOpen;

        bool show = false;
        if (stageIdle || homeRequested)
        {
            RefreshHome();
            show = HomeRows.Items.Count > 0 || homeRequested;
        }

        HomePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // Speed / Loop / Frame Step / Subtitles / Aspect / Theater only make sense for video on this PC.
        bool videoOnScreen = playingEntry is not null && !usingEqEngine && !usingNetworkCast && VideoSurface.HasVideo;
        PotVlcDeck.Visibility = !show && videoOnScreen ? Visibility.Visible : Visibility.Collapsed;
        // The empty-stage logo sits above the home screen in the stage grid; hide it while home is up.
        // (Opacity, not Visibility: the placeholder's Visibility is what tells us the stage is idle.)
        VideoPlaceholderPanel.Opacity = show ? 0 : 1;
        UpdateNavStyles();
    }

    private void RefreshHomeIfVisible()
    {
        if (HomePanel is not null && HomePanel.Visibility == Visibility.Visible)
            RefreshHome();
    }

    private void RefreshHome()
    {
        var rows = new List<HomeRow>();
        var albumsByKey = new Dictionary<string, AlbumGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in allAlbums) albumsByKey.TryAdd(a.AlbumTitle, a);

        AlbumGroup? AlbumOf(MediaEntry e) =>
            albumsByKey.GetValueOrDefault(string.IsNullOrWhiteSpace(e.FolderAlbum) ? "Singles & Unsorted" : e.FolderAlbum);

        // 1) Jump Back In: the songs you played last, one card per album.
        var entriesByPath = new Dictionary<string, MediaEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in allEntries)
            if (!e.IsRemote) entriesByPath.TryAdd(e.Source, e);

        var recentTiles = new List<HomeTile>();
        var seenAlbums = new HashSet<AlbumGroup>();
        foreach (var path in recentPaths)
        {
            if (!entriesByPath.TryGetValue(path, out var entry)) continue;
            var album = AlbumOf(entry);
            if (album is not null && !seenAlbums.Add(album)) continue;
            bool resumable = resumePositions.TryGetValue(path, out double sec) && sec >= 10;
            recentTiles.Add(new HomeTile
            {
                Title = entry.DisplayTitle,
                Subtitle = resumable ? $"Resume at {FormatTime(TimeSpan.FromSeconds(sec))}" : (album?.AlbumTitle ?? entry.DisplayArtist),
                Album = album,
                Entry = entry,
                Glyph = album is null ? "♪" : ""
            });
            if (recentTiles.Count >= TilesPerRow) break;
        }
        if (recentTiles.Count > 0)
            rows.Add(new HomeRow { Title = "Jump Back In", Hint = "Pick up where you left off", Tiles = recentTiles });

        // 2) Heavy Rotation: albums you play the most.
        var heavy = allAlbums
            .Select(a => (Album: a, Plays: a.Tracks.Sum(t => playCounts.GetValueOrDefault(t.Source, 0))))
            .Where(x => x.Plays > 0)
            .OrderByDescending(x => x.Plays)
            .Take(TilesPerRow)
            .Select(x => new HomeTile
            {
                Title = x.Album.AlbumTitle,
                Subtitle = $"{x.Album.ArtistName} · {x.Plays:N0} plays",
                Album = x.Album
            })
            .ToList();
        if (heavy.Count > 0)
            rows.Add(new HomeRow { Title = "Heavy Rotation", Hint = "Your most played albums", Tiles = heavy });

        // 3) Rediscover: a fresh random pick of albums every day.
        var pool = allAlbums.Where(a => !a.AlbumTitle.Equals("Singles & Unsorted", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pool.Count > 0)
        {
            var rng = new Random(DateTime.Today.Year * 1000 + DateTime.Today.DayOfYear);
            var picks = pool.OrderBy(_ => rng.Next())
                .Take(TilesPerRow)
                .Select(a => new HomeTile { Title = a.AlbumTitle, Subtitle = a.ArtistName, Album = a })
                .ToList();
            rows.Add(new HomeRow { Title = "Rediscover", Hint = "Fresh picks from your library, new every day", Tiles = picks });
        }

        // 4) Radio & Live TV: saved stations and IPTV channels (Jellyfin items have their own filter).
        var stations = allEntries
            .Where(e => e.IsRemote && !IsJellyfinEntry(e))
            .Take(TilesPerRow * 2)
            .Select(e => new HomeTile
            {
                Title = StripLeadingGlyph(e.DisplayTitle),
                Subtitle = e.Group.Length > 0 ? e.Group : StationKind(e),
                Entry = e,
                Glyph = StationGlyph(e)
            })
            .ToList();
        if (stations.Count > 0)
            rows.Add(new HomeRow { Title = "Radio & Live TV", Hint = "Tune in with one click", Tiles = stations });

        HomeRows.ItemsSource = rows;

        int hour = DateTime.Now.Hour;
        HomeGreeting.Text = hour < 5 ? "Late night spins" : hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        int localTracks = entriesByPath.Count;
        int stationCount = allEntries.Count(e => e.IsRemote && !IsJellyfinEntry(e));
        HomeSummary.Text = $"{localTracks:N0} tracks · {allAlbums.Count:N0} albums" +
                           (stationCount == 1 ? " · 1 station" : stationCount > 1 ? $" · {stationCount:N0} stations & channels" : "");
    }

    private static string StationGlyph(MediaEntry e) =>
        e.Title.StartsWith(IptvChannel.TvPrefix, StringComparison.Ordinal) ? "📺" :
        e.Title.StartsWith(IptvChannel.MoviePrefix, StringComparison.Ordinal) ? "🎬" :
        e.Title.StartsWith(IptvChannel.RadioPrefix, StringComparison.Ordinal) ? "📻" : "📻";

    private static string StationKind(MediaEntry e) =>
        e.Title.StartsWith(IptvChannel.TvPrefix, StringComparison.Ordinal) ? "Live TV" :
        e.Title.StartsWith(IptvChannel.MoviePrefix, StringComparison.Ordinal) ? "Movie" : "Internet radio";

    /// <summary>"🌐 Radio Paradise" → "Radio Paradise".</summary>
    private static string StripLeadingGlyph(string text)
    {
        string t = text.Trim();
        int space = t.IndexOf(' ');
        if (space > 0 && space <= 3 && !char.IsLetterOrDigit(t[0]))
            return t[(space + 1)..].Trim();
        return t;
    }

    private void HomeTile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HomeTile tile) return;
        LeaveHome(); // show what you picked

        if (tile.Album is { Tracks.Count: > 0 } album)
        {
            ShowAlbumInSidebar(album);
            LoadAndPlay(tile.Entry ?? album.Tracks[0]);
            return;
        }

        if (tile.Entry is { } entry)
            LoadAndPlay(entry);
    }

    private void HomeShuffleAll_Click(object sender, RoutedEventArgs e)
    {
        var pool = allEntries.Where(x => !x.IsRemote && !IsVideoEntry(x)).ToList();
        if (pool.Count == 0) return;
        LeaveHome();
        if (!isShuffle) Shuffle_Click(sender, e);
        LoadAndPlay(pool[Random.Shared.Next(pool.Count)]);
    }

    private void HomeBrowseAlbums_Click(object sender, RoutedEventArgs e) => TabAlbums_Click(sender, e);

    /// <summary>Rows scroll sideways; let the mouse wheel keep scrolling the page up and down.</summary>
    private void HomeRowScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        HomeScroll.ScrollToVerticalOffset(HomeScroll.VerticalOffset - e.Delta);
    }
}
