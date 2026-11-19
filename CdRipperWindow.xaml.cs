using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace Capsaicin;

public partial class CdRipperWindow : Window
{
    private readonly ObservableCollection<CdTrackItem> tracks = new();
    private CancellationTokenSource? ripCts;
    private bool isRipping;

    public List<string> RippedFilePaths { get; } = new();
    public bool AutoImportEnabled => AutoImportCheck.IsChecked == true;

    public CdRipperWindow(string defaultOutputFolder)
    {
        InitializeComponent();
        TracksList.ItemsSource = tracks;

        if (!string.IsNullOrWhiteSpace(defaultOutputFolder) && Directory.Exists(defaultOutputFolder))
        {
            OutputFolderBox.Text = defaultOutputFolder;
        }
        else if (Directory.Exists(@"H:\"))
        {
            OutputFolderBox.Text = @"H:\CD Rips";
        }
        else
        {
            OutputFolderBox.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                "Capsaicin CD Rips");
        }

        PopulateDrives();
        Closing += (_, e) =>
        {
            if (isRipping)
            {
                ripCts?.Cancel();
            }
        };
    }

    private void PopulateDrives()
    {
        var drives = CdRipperEngine.GetOpticalDrives();
        DriveCombo.Items.Clear();
        if (drives.Count == 0)
        {
            DriveCombo.Items.Add("D:");
            DriveCombo.SelectedIndex = 0;
            RipStatusText.Text = "No optical CD/DVD drive detected yet. Connect a drive or insert an Audio CD and click Read Disc.";
            return;
        }

        foreach (var d in drives)
            DriveCombo.Items.Add(d);
        DriveCombo.SelectedIndex = 0;
    }

    private void DriveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !isRipping)
            ReadCurrentDisc();
    }

    private void RefreshDisc_Click(object sender, RoutedEventArgs e)
    {
        if (DriveCombo.Items.Count == 0) PopulateDrives();
        ReadCurrentDisc();
    }

    private void ReadCurrentDisc()
    {
        string? drive = DriveCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(drive)) return;

        tracks.Clear();
        try
        {
            var tocTracks = CdRipperEngine.ReadDiscToc(drive);
            foreach (var t in tocTracks)
                tracks.Add(t);

            if (tracks.Count > 0)
            {
                RipStatusText.Text = $"Audio CD loaded ({tracks.Count} tracks · {tracks.Sum(t => t.SizeMb):0.0} MB raw PCM). Ready for bit-for-bit rip.";
                _ = AutoLookupMusicBrainzAsync();
            }
            else
            {
                RipStatusText.Text = $"No audio tracks found on disc in {drive}.";
            }
        }
        catch (Exception ex)
        {
            RipStatusText.Text = ex.Message;
        }
    }

    private async void LookupMb_Click(object sender, RoutedEventArgs e)
    {
        await AutoLookupMusicBrainzAsync();
    }

    private async Task AutoLookupMusicBrainzAsync()
    {
        if (tracks.Count == 0)
        {
            RipStatusText.Text = "Insert an Audio CD first, or enter an Album/Artist hint and click Auto-Tag.";
            return;
        }

        LookupMbBtn.IsEnabled = false;
        string hint = "";
        if (!string.IsNullOrWhiteSpace(AlbumBox.Text) && AlbumBox.Text != "Audio CD")
            hint = AlbumBox.Text.Trim();
        else if (!string.IsNullOrWhiteSpace(ArtistBox.Text) && ArtistBox.Text != "Unknown Artist")
            hint = ArtistBox.Text.Trim();

        RipStatusText.Text = "Looking up CD Table of Contents on MusicBrainz…";
        try
        {
            var match = await MusicBrainz.LookupCdReleaseAsync(tracks.Count, hint);
            if (match is { } info)
            {
                if (!string.IsNullOrWhiteSpace(info.Artist)) ArtistBox.Text = info.Artist;
                if (!string.IsNullOrWhiteSpace(info.Title)) AlbumBox.Text = info.Title;
                if (!string.IsNullOrWhiteSpace(info.Year)) YearBox.Text = info.Year;

                for (int i = 0; i < tracks.Count && i < info.TrackTitles.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(info.TrackTitles[i]))
                        tracks[i].Title = info.TrackTitles[i];
                }
                RipStatusText.Text = $"Matched CD on MusicBrainz: {info.Artist} — {info.Title}";
            }
            else
            {
                RipStatusText.Text = "Could not auto-match TOC on MusicBrainz. Type the Album/Artist above and click Auto-Tag.";
            }
        }
        catch
        {
            RipStatusText.Text = "MusicBrainz lookup unavailable. You can still edit track titles directly and rip.";
        }
        finally
        {
            LookupMbBtn.IsEnabled = true;
        }
    }

    private void Eject_Click(object sender, RoutedEventArgs e)
    {
        if (isRipping) return;
        string? drive = DriveCombo.SelectedItem as string;
        if (!string.IsNullOrWhiteSpace(drive))
        {
            CdRipperEngine.EjectDrive(drive);
            tracks.Clear();
            RipStatusText.Text = $"Ejected disc from {drive}.";
        }
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Choose destination folder for bit-for-bit CD rips (e.g. H:\\Music)",
            SelectedPath = OutputFolderBox.Text
        };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            OutputFolderBox.Text = dialog.SelectedPath;
        }
    }

    private void CancelRip_Click(object sender, RoutedEventArgs e)
    {
        ripCts?.Cancel();
        RipStatusText.Text = "Canceling CD rip…";
    }

    private async void StartRip_Click(object sender, RoutedEventArgs e)
    {
        if (isRipping) return;

        string? drive = DriveCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(drive)) return;

        var selectedTracks = tracks.Where(t => t.IsSelected).ToList();
        if (selectedTracks.Count == 0)
        {
            MessageBox.Show(this, "Select at least one track to rip.", "Capsaicin CD Ripper", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string baseFolder = OutputFolderBox.Text.Trim();
        if (string.IsNullOrEmpty(baseFolder))
        {
            MessageBox.Show(this, "Choose a destination folder first.", "Capsaicin CD Ripper", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string artist = string.IsNullOrWhiteSpace(ArtistBox.Text) ? "Unknown Artist" : ArtistBox.Text.Trim();
        string album = string.IsNullOrWhiteSpace(AlbumBox.Text) ? "Audio CD" : AlbumBox.Text.Trim();
        uint.TryParse(YearBox.Text.Trim(), out uint year);
        bool verifyPass = VerifyPassCheck.IsChecked == true;

        string targetAlbumDir = Path.Combine(
            baseFolder,
            CdRipperEngine.SanitizeFileName(artist),
            CdRipperEngine.SanitizeFileName(album));

        isRipping = true;
        StartRipBtn.IsEnabled = false;
        RefreshDiscBtn.IsEnabled = false;
        EjectBtn.IsEnabled = false;
        CancelRipBtn.Visibility = Visibility.Visible;
        ripCts = new CancellationTokenSource();

        int completedCount = 0;
        int bitPerfectCount = 0;

        try
        {
            for (int i = 0; i < selectedTracks.Count; i++)
            {
                var track = selectedTracks[i];
                int trackIndex = i;

                var progress = new Progress<(double Percent, string Phase)>(update =>
                {
                    track.Status = update.Phase;
                    double overall = ((trackIndex + update.Percent / 100.0) / selectedTracks.Count) * 100.0;
                    RipProgress.Value = Math.Clamp(overall, 0, 100);
                    RipStatusText.Text = $"Ripping Track {track.TrackNumber:00} of {selectedTracks.Count:00}: {track.Title} — {update.Phase}";
                });

                var (bitPerfect, outputFile) = await CdRipperEngine.RipTrackBitForBitAsync(
                    drive,
                    track,
                    targetAlbumDir,
                    album,
                    artist,
                    year,
                    verifyPass,
                    progress,
                    ripCts.Token);

                completedCount++;
                if (bitPerfect) bitPerfectCount++;
                RippedFilePaths.Add(outputFile);
            }

            CdRipperEngine.WriteRipVerificationLog(targetAlbumDir, drive, album, artist, selectedTracks);
            RipProgress.Value = 100;
            RipStatusText.Text = $"Complete! {completedCount} tracks ripped ({bitPerfectCount}/{completedCount} Bit-Perfect CRC Verified) → {targetAlbumDir}";
        }
        catch (OperationCanceledException)
        {
            RipStatusText.Text = $"Rip canceled after {completedCount} track(s).";
        }
        catch (Exception ex)
        {
            RipStatusText.Text = "CD rip error: " + ex.Message;
            MessageBox.Show(this, "Error while ripping CD:\n\n" + ex.Message, "Capsaicin CD Ripper", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            isRipping = false;
            StartRipBtn.IsEnabled = true;
            RefreshDiscBtn.IsEnabled = true;
            EjectBtn.IsEnabled = true;
            CancelRipBtn.Visibility = Visibility.Collapsed;
        }
    }
}
