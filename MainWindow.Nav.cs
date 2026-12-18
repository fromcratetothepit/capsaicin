using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Capsaicin;

// Decluttered layout (0.5.x): one "Add" menu, one header overflow menu, sidebar navigation,
// and the meter/EQ row tucked behind the EQ button in the player bar.
public partial class MainWindow
{
    private bool eqPanelOpen;

    // ----- Menus ---------------------------------------------------------------

    private ContextMenu NewMenu(UIElement target)
    {
        return new ContextMenu
        {
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x1F, 0x2B)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xF1, 0xF6)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x5C, 0xE1, 0xC6))
        };
    }

    private static MenuItem MenuEntry(string header, RoutedEventHandler onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += onClick;
        return item;
    }

    private void AddSources_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu((UIElement)sender);
        menu.Items.Add(MenuEntry("Open File…", OpenFile_Click));
        menu.Items.Add(MenuEntry("Add Music / Video Folder…", Folder_Click));
        menu.Items.Add(MenuEntry("Rip Audio CD…", OpenCdRipper_Click));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("Hi-Fi Radio / Stream URL…", ToggleStreamUrlBar_Click));
        menu.Items.Add(MenuEntry("Add Live TV (M3U / Xtream)…", Iptv_Click));
        menu.Items.Add(MenuEntry("Connect Jellyfin Server…", Jellyfin_Click));
        menu.IsOpen = true;
    }

    private void HeaderMore_Click(object sender, RoutedEventArgs e)
    {
        static string Clean(string text) => text.Replace("▾", "").Trim();

        var menu = NewMenu((UIElement)sender);
        menu.Items.Add(MenuEntry(Clean(ThemeSelectorText.Text) + "  (next theme)", CycleTheme_Click));
        menu.Items.Add(MenuEntry(Clean(AlbumBrowserToggleText.Text), ToggleAlbumBrowser_Click));
        menu.Items.Add(MenuEntry("📱 Phone Remote", TogglePhoneRemote_Click));
        menu.Items.Add(MenuEntry("💿 Rip Audio CD", OpenCdRipper_Click));
        menu.Items.Add(MenuEntry(Clean(SleepTimerText.Text) + "  (cycle)", CycleSleepTimer_Click));
        menu.Items.Add(MenuEntry("⤡ Mini-Player", ToggleMiniPlayer_Click));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(Clean(CheckUpdateText.Text), CheckForUpdate_Click));
        menu.IsOpen = true;
    }

    // ----- Sidebar navigation --------------------------------------------------

    private void NavHome_Click(object sender, RoutedEventArgs e)
    {
        if (AlbumBrowserPanel.Visibility == Visibility.Visible)
            CloseAlbumBrowser_Click(sender, e);
        homeRequested = true;
        UpdateHomeVisibility();
    }

    private void LeaveHome()
    {
        if (!homeRequested) return;
        homeRequested = false;
        QueueHomeUpdate();
    }

    private void NavSongs_Click(object sender, RoutedEventArgs e)
    {
        LeaveHome();
        // Coming from Radio / Live TV / Jellyfin: go back to the whole library.
        if ((FormatFilter.SelectedItem as ComboBoxItem)?.Tag is "radio" or "iptv" or "jellyfin")
            FormatFilter.SelectedItem = AllFormat;
        TabTracks_Click(sender, e);
    }

    private void NavAlbums_Click(object sender, RoutedEventArgs e)
    {
        LeaveHome();
        TabAlbums_Click(sender, e);
    }

    private void NavArtists_Click(object sender, RoutedEventArgs e)
    {
        LeaveHome();
        TabArtists_Click(sender, e);
    }

    private void NavPlaylists_Click(object sender, RoutedEventArgs e)
    {
        LeaveHome();
        TabPlaylists_Click(sender, e);
    }

    private void NavRadio_Click(object sender, RoutedEventArgs e) => ShowSourceFilter(RadioFormat, sender, e, emptyAction: ToggleStreamUrlBar_Click);

    private void NavLiveTv_Click(object sender, RoutedEventArgs e) => ShowSourceFilter(IptvFormat, sender, e, emptyAction: Iptv_Click);

    private void NavJellyfin_Click(object sender, RoutedEventArgs e) => ShowSourceFilter(JellyfinFormat, sender, e, emptyAction: Jellyfin_Click);

    /// <summary>Shows the songs list filtered to one source; if that source is empty, opens its "add" dialog instead.</summary>
    private void ShowSourceFilter(ComboBoxItem filter, object sender, RoutedEventArgs e, RoutedEventHandler emptyAction)
    {
        LeaveHome();
        string tag = filter.Tag as string ?? "";
        bool any = tag switch
        {
            "radio" => allEntries.Any(IsRadioEntry),
            "iptv" => allEntries.Any(IptvClient.IsIptvEntry),
            "jellyfin" => allEntries.Any(IsJellyfinEntry),
            _ => true
        };

        activeAlbumFilter = null;
        activeArtistFilter = null;
        activePlaylistFilter = null;
        FormatFilter.SelectedItem = filter;
        TabTracks_Click(sender, e);

        if (!any) emptyAction(sender, e);
    }

    private static bool IsRadioEntry(MediaEntry entry) =>
        entry.IsRemote && !IsJellyfinEntry(entry) && !IptvClient.IsIptvVideoEntry(entry);

    /// <summary>Highlights the active sidebar destination (runs after the tab styles are set).</summary>
    private void UpdateNavStyles()
    {
        if (NavHomeBtn is null) return;
        var active = (Brush)FindResource("Accent");
        var normal = new SolidColorBrush(Color.FromRgb(220, 232, 242));

        bool home = HomePanel.Visibility == Visibility.Visible;
        string tag = (FormatFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        bool tracks = sidebarMode == SidebarMode.Tracks && !home;

        NavHomeBtn.Foreground = home ? active : normal;
        NavRadioBtn.Foreground = tracks && tag == "radio" ? active : normal;
        NavLiveTvBtn.Foreground = tracks && tag == "iptv" ? active : normal;
        NavJellyfinBtn.Foreground = tracks && tag == "jellyfin" ? active : normal;
        TabTracksBtn.Foreground = tracks && tag is not ("radio" or "iptv" or "jellyfin") ? active : normal;
        if (home)
        {
            TabAlbumsBtn.Foreground = normal;
            TabArtistsBtn.Foreground = normal;
            TabPlaylistsBtn.Foreground = normal;
        }
    }

    // ----- Meter + EQ panel ----------------------------------------------------

    private void ToggleEqPanel_Click(object sender, RoutedEventArgs e)
    {
        eqPanelOpen = !eqPanelOpen;
        ApplyEqPanelState();
    }

    private void ApplyEqPanelState()
    {
        BottomMetersRow.Height = eqPanelOpen ? new GridLength(158) : new GridLength(0);
        MetersAndEqGrid.Visibility = eqPanelOpen ? Visibility.Visible : Visibility.Collapsed;
        EqPanelBtnText.Text = eqPanelOpen ? "EQ ▾" : "EQ ▴";
        EqPanelBtn.Foreground = eqPanelOpen ? (Brush)FindResource("Accent") : new SolidColorBrush(Color.FromRgb(234, 241, 246));
    }
}
