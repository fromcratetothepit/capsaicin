using System.Windows;

namespace Capsaicin;

// Live TV / IPTV: M3U playlists and Xtream Codes accounts (IptvClient.cs, IptvDialog.xaml).
// Channels are added to the library in memory only, like Jellyfin, because Xtream stream URLs contain the password.
// If the user ticks Remember, the source itself (playlist link or Xtream login, password DPAPI-encrypted) is saved by
// IptvSourceStore and the channels are reloaded quietly at startup (RestoreRememberedIptvAsync).
public partial class MainWindow
{
    private async void Iptv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new IptvDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;

        if (dialog.Remember)
            IptvSourceStore.Save(dialog.M3uSource, dialog.XtreamServer, dialog.XtreamUser, dialog.XtreamPassword, dialog.IncludeMovies);
        else
            IptvSourceStore.Forget();

        await LoadIptvChannelsAsync(dialog.M3uSource, dialog.XtreamServer, dialog.XtreamUser, dialog.XtreamPassword,
            dialog.IncludeMovies, quiet: false);
    }

    /// <summary>
    /// Startup: reloads the Live TV source the user chose to remember, in the background. Quiet: it doesn't switch the
    /// library view or touch the Now Playing line, and a failure only shows in the status line.
    /// </summary>
    private async Task RestoreRememberedIptvAsync()
    {
        var saved = await Task.Run(IptvSourceStore.Load);
        if (saved == null || closed) return;
        string password = saved.UseXtream ? IptvSourceStore.GetPassword(saved) : "";
        await LoadIptvChannelsAsync(saved.M3uSource, saved.XtreamServer, saved.XtreamUser, password, saved.IncludeMovies, quiet: true);
    }

    private async Task LoadIptvChannelsAsync(string m3uSource, string xtreamServer, string xtreamUser, string xtreamPassword,
        bool includeMovies, bool quiet)
    {
        bool useXtream = string.IsNullOrWhiteSpace(m3uSource);
        try
        {
            var client = new IptvClient();
            List<IptvChannel> channels;
            string note = "";

            if (useXtream)
            {
                if (!quiet) NowPlaying.Text = "📺 Signing in to your Xtream provider…";
                SetScanStatus($"Loading channels from {IptvClient.NormalizeXtreamServer(xtreamServer)}…");
                (channels, note) = await client.LoadXtreamAsync(xtreamServer, xtreamUser, xtreamPassword, includeMovies);
            }
            else
            {
                if (!quiet) NowPlaying.Text = "📺 Loading playlist…";
                SetScanStatus("Loading M3U playlist…");
                channels = await client.LoadM3uAsync(m3uSource);
            }
            if (closed) return;

            var known = new HashSet<string>(allEntries.Where(x => x.IsRemote).Select(x => x.Source), StringComparer.OrdinalIgnoreCase);
            var fresh = new List<MediaEntry>();
            foreach (var channel in channels)
            {
                if (known.Add(channel.Url))
                    fresh.Add(channel.ToMediaEntry());
            }

            allEntries.InsertRange(0, fresh);
            if (!quiet)
            {
                activeAlbumFilter = null;
                activeArtistFilter = null;
                activePlaylistFilter = null;
                sidebarMode = SidebarMode.Tracks;
                UpdateSidebarTabStyles();
                FormatFilter.SelectedItem = IptvFormat;
            }
            RebuildGroups();
            RefreshLibrary();

            int tv = channels.Count(c => c.Kind == IptvKind.LiveTv);
            int radio = channels.Count(c => c.Kind == IptvKind.Radio);
            int movies = channels.Count(c => c.Kind == IptvKind.Movie);
            int hls = channels.Count(c => IptvClient.IsHls(c.Url));

            string summary = $"{tv:N0} channels";
            if (radio > 0) summary += $", {radio:N0} radio";
            if (movies > 0) summary += $", {movies:N0} movies";
            if (!quiet)
                NowPlaying.Text = $"📺 Loaded {summary} ({fresh.Count:N0} new) — shown under 📺 Live TV. Search works on channel names and groups.";

            string status = $"Live TV ready: {channels.Count:N0} items.";
            if (note.Length > 0) status += " " + note;
            if (hls > 0) status += $" {hls:N0} are HLS (.m3u8) streams, which Windows' built-in player may not open.";
            SetScanStatus(status);
        }
        catch (Exception ex)
        {
            if (closed) return;
            if (quiet)
            {
                SetScanStatus("Remembered Live TV didn't load: " + ex.Message + " (Add Live TV to retry or change it.)");
                return;
            }
            MessageBox.Show(this, "Couldn't load Live TV: " + ex.Message, "Add Live TV", MessageBoxButton.OK, MessageBoxImage.Warning);
            NowPlaying.Text = "Live TV not loaded";
            SetScanStatus("Live TV not loaded.");
        }
    }
}
