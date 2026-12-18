using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Capsaicin;

// Merge / Rename Artist: show one artist name for spellings that come from different folders,
// e.g. "(həd) p.e" and "(hed) p.e." → "(hed) p.e.". Nothing on disk changes; the choice is saved in library.json.
public partial class MainWindow
{
    private ArtistGroup? contextArtist;

    /// <summary>File path → Album Artist tag (saved as TagArtists in library.json).</summary>
    private readonly Dictionary<string, string> tagArtists = new(StringComparer.OrdinalIgnoreCase);
    private bool refreshingTags;

    /// <summary>
    /// Reads the Album Artist tag of every local song and groups artists by it where it's set
    /// (songs without one keep the folder name). Runs in the background with progress in the status line.
    /// </summary>
    private async void RefreshArtistsFromTags_Click(object sender, RoutedEventArgs e)
    {
        if (refreshingTags) return;
        var songs = allEntries.Where(x => !x.IsRemote && !IsVideoEntry(x)).ToList();
        if (songs.Count == 0) return;

        refreshingTags = true;
        RefreshTagsButton.IsEnabled = false;
        var found = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        var progress = new Progress<int>(n => SetScanStatus($"Reading artist tags… {n:N0} of {songs.Count:N0}"));
        IProgress<int> report = progress;

        try
        {
            SetScanStatus($"Reading artist tags… 0 of {songs.Count:N0}");
            await Task.Run(() =>
            {
                Parallel.ForEach(songs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, song =>
                {
                    try
                    {
                        using var file = TagLib.File.Create(song.Source);
                        string albumArtist = (file.Tag.FirstAlbumArtist ?? "").Trim();
                        if (albumArtist.Length > 0) found[song.Source] = albumArtist;
                    }
                    catch
                    {
                        // Unreadable or untagged file: keep the folder name.
                    }

                    int n = Interlocked.Increment(ref done);
                    if (n % 250 == 0) report.Report(n);
                });
            });
            if (closed) return;

            int changed = 0;
            foreach (var song in songs)
            {
                string tag = found.TryGetValue(song.Source, out var a) ? a : "";
                if (!string.Equals(song.TagArtist, tag, StringComparison.Ordinal)) changed++;
                song.TagArtist = tag;
                if (tag.Length > 0) tagArtists[song.Source] = tag;
                else tagArtists.Remove(song.Source);
            }

            RebuildGroups();
            RefreshLibrary();
            SaveLibraryStateInBackground();
            SetScanStatus($"Artists refreshed from tags: {found.Count:N0} songs have an Album Artist tag, {changed:N0} changed. {allArtists.Count:N0} artists.");
        }
        finally
        {
            refreshingTags = false;
            RefreshTagsButton.IsEnabled = true;
        }
    }

    /// <summary>Remember which artist card was right-clicked without selecting it (selecting opens the artist).</summary>
    private void ArtistGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        contextArtist = null;
        var src = e.OriginalSource as DependencyObject;
        while (src is not null && src is not ListBoxItem)
            src = src is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(src) : LogicalTreeHelper.GetParent(src);
        if (src is ListBoxItem { DataContext: ArtistGroup artist })
        {
            contextArtist = artist;
            e.Handled = true; // keep the selection (and the page) where it is; the menu still opens
            if (ArtistGridList.ContextMenu is { } menu)
            {
                menu.PlacementTarget = ArtistGridList;
                menu.IsOpen = true;
            }
        }
    }

    private void RenameArtistFromGrid_Click(object sender, RoutedEventArgs e)
    {
        var artist = contextArtist ?? ArtistGridList.SelectedItem as ArtistGroup;
        if (artist is not null) PromptRenameArtist(artist.ArtistName);
    }

    /// <summary>Edit → Merge / Rename Artist: uses the selected or playing song's artist, or lets you pick.</summary>
    private void RenameArtistMenu_Click(object sender, RoutedEventArgs e)
    {
        string? name =
            (ArtistGridList.Visibility == Visibility.Visible ? (ArtistGridList.SelectedItem as ArtistGroup)?.ArtistName : null) ??
            (MediaList.SelectedItem as MediaEntry is { IsRemote: false } selected ? selected.DisplayArtist : null) ??
            (playingEntry is { IsRemote: false } playing ? playing.DisplayArtist : null);

        PromptRenameArtist(name ?? "");
    }

    private void PromptRenameArtist(string currentName)
    {
        var names = allArtists.Select(a => a.ArtistName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var dialog = new RenameArtistWindow(this, currentName, names);
        if (dialog.ShowDialog() != true) return;

        string from = dialog.FromName.Trim();
        string to = dialog.ToName.Trim();
        if (from.Length == 0 || to.Length == 0 || string.Equals(from, to, StringComparison.Ordinal)) return;

        SetArtistAlias(from, to);
        SaveLibraryStateInBackground();

        RebuildGroups();
        RefreshLibrary();
        SetScanStatus($"Artist \"{from}\" now shows as \"{to}\".");
    }

    /// <summary>
    /// Everything currently shown as <paramref name="shownName"/> will show as <paramref name="newName"/>.
    /// Earlier merges into <paramref name="shownName"/> follow along.
    /// </summary>
    private static void SetArtistAlias(string shownName, string newName)
    {
        var aliases = MediaEntry.ArtistAliases;
        foreach (var key in aliases.Keys.ToList())
        {
            if (string.Equals(aliases[key], shownName, StringComparison.OrdinalIgnoreCase))
                aliases[key] = newName;
        }
        aliases[shownName] = newName;

        // A name that maps to itself is not an alias.
        foreach (var key in aliases.Keys.ToList())
        {
            if (string.Equals(key, aliases[key], StringComparison.Ordinal))
                aliases.Remove(key);
        }
    }
}

/// <summary>Small dialog: "Show [artist] as: [editable list of artists]".</summary>
internal sealed class RenameArtistWindow : Window
{
    private readonly ComboBox fromBox;
    private readonly ComboBox toBox;

    public string FromName => fromBox.Text ?? "";
    public string ToName => toBox.Text ?? "";

    public RenameArtistWindow(MainWindow owner, string currentName, List<string> artistNames)
    {
        Owner = owner;
        owner.ApplyThemeTo(this);
        Title = "Merge / Rename Artist";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        root.Children.Add(new TextBlock
        {
            Text = "MERGE / RENAME ARTIST",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)owner.FindResource("Accent"),
            Margin = new Thickness(0, 0, 0, 10)
        });

        root.Children.Add(Label("Artist"));
        fromBox = new ComboBox { IsEditable = true, ItemsSource = artistNames, Text = currentName, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 12) };
        root.Children.Add(fromBox);

        root.Children.Add(Label("Show as (pick another artist to merge, or type a new name)"));
        toBox = new ComboBox { IsEditable = true, ItemsSource = artistNames, Text = currentName, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 10) };
        root.Children.Add(toBox);

        root.Children.Add(new TextBlock
        {
            Text = "Only changes how Capsaicin shows and groups the artist. Your files and folders stay as they are.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)owner.FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 14)
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Save", Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(FromName) || string.IsNullOrWhiteSpace(ToName)) return;
            DialogResult = true;
        };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = root;
        Loaded += (_, _) =>
        {
            toBox.Focus();
            if (toBox.Template.FindName("PART_EditableTextBox", toBox) is TextBox tb) tb.SelectAll();
        };
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 4)
    };
}
