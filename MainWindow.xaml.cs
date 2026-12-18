using NAudio.Wave;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Capsaicin;

public partial class MainWindow : Window
{
    private enum SidebarMode { Tracks, Albums, Artists, Playlists }

    private sealed record CastZoneItem(NetworkRenderer? Renderer, string DisplayLabel);

    private sealed record RadioPresetOption(string DisplayLabel, string StationName, string StreamUrl)
    {
        // The themed ComboBox template ignores DisplayMemberPath, so show the label via ToString.
        public override string ToString() => DisplayLabel;
    }

    private sealed record ThemePalette(
        string Name,
        Color Ink,
        Color Panel,
        Color Surface,
        Color Stroke,
        Color Muted,
        Color Accent,
        Color AccentWarm,
        Color BrandStart,
        Color BrandMid,
        Color BrandEnd,
        Color MeterTop,
        Color MeterMid,
        Color MeterBottom,
        Color PeakCap,
        Color PlayStart,
        Color PlayMid,
        Color PlayEnd);

    private static readonly ThemePalette[] Themes =
    [
        // 0: Cyber Spice (Deep Slate-Teal Glass + Molten Chili & Gold)
        new(
            "Cyber Spice",
            Color.FromRgb(11, 16, 21),
            Color.FromRgb(18, 26, 34),
            Color.FromRgb(24, 35, 46),
            Color.FromArgb(48, 166, 216, 232),
            Color.FromRgb(142, 162, 178),
            Color.FromRgb(92, 225, 198),
            Color.FromRgb(255, 107, 53),
            Color.FromRgb(255, 224, 102),
            Color.FromRgb(255, 107, 53),
            Color.FromRgb(230, 57, 70),
            Color.FromRgb(255, 68, 72),
            Color.FromRgb(255, 140, 56),
            Color.FromRgb(255, 208, 82),
            Color.FromRgb(122, 245, 218),
            Color.FromRgb(255, 123, 71),
            Color.FromRgb(200, 55, 45),
            Color.FromRgb(110, 24, 24)),

        // 1: Habanero Glass (Smoked Obsidian + Fiery Chili Red & Scoville Green-to-Red Meter)
        new(
            "Habanero Glass",
            Color.FromRgb(13, 9, 10),
            Color.FromRgb(23, 16, 18),
            Color.FromRgb(32, 22, 25),
            Color.FromArgb(55, 255, 110, 70),
            Color.FromRgb(176, 150, 145),
            Color.FromRgb(255, 107, 53),
            Color.FromRgb(255, 62, 48),
            Color.FromRgb(255, 210, 90),
            Color.FromRgb(255, 95, 45),
            Color.FromRgb(220, 38, 38),
            Color.FromRgb(255, 52, 52),
            Color.FromRgb(255, 196, 46),
            Color.FromRgb(56, 224, 102),
            Color.FromRgb(255, 225, 130),
            Color.FromRgb(255, 110, 64),
            Color.FromRgb(210, 42, 36),
            Color.FromRgb(115, 18, 18)),

        // 2: Midnight Teal (Pure Deep-Teal Glass & Emerald Spectrum)
        new(
            "Midnight Teal",
            Color.FromRgb(11, 16, 21),
            Color.FromRgb(18, 26, 34),
            Color.FromRgb(23, 34, 44),
            Color.FromArgb(44, 140, 210, 225),
            Color.FromRgb(142, 162, 178),
            Color.FromRgb(92, 225, 198),
            Color.FromRgb(230, 161, 92),
            Color.FromRgb(122, 245, 218),
            Color.FromRgb(78, 198, 176),
            Color.FromRgb(56, 152, 138),
            Color.FromRgb(126, 250, 212),
            Color.FromRgb(64, 224, 168),
            Color.FromRgb(34, 198, 138),
            Color.FromRgb(234, 154, 106),
            Color.FromRgb(86, 181, 169),
            Color.FromRgb(43, 103, 101),
            Color.FromRgb(27, 63, 68)),

            // 3: Ghost Pepper Violet (Dark Amethyst Glass + Neon Magenta & Plasma Violet)
        new(
            "Ghost Pepper",
            Color.FromRgb(11, 9, 19),
            Color.FromRgb(19, 15, 34),
            Color.FromRgb(28, 22, 48),
            Color.FromArgb(55, 195, 110, 255),
            Color.FromRgb(158, 148, 188),
            Color.FromRgb(255, 72, 148),
            Color.FromRgb(168, 85, 247),
            Color.FromRgb(255, 140, 195),
            Color.FromRgb(255, 62, 138),
            Color.FromRgb(168, 85, 247),
            Color.FromRgb(255, 62, 138),
            Color.FromRgb(192, 92, 255),
            Color.FromRgb(88, 180, 255),
            Color.FromRgb(255, 210, 120),
            Color.FromRgb(255, 90, 158),
            Color.FromRgb(168, 48, 130),
            Color.FromRgb(88, 22, 92)),

        // 4: Winamp '98 Classic (Brushed Gunmetal Chassis + Neon Lime-Green LCD & Green-Yellow-Red Spectrum)
        new(
            "Winamp '98 Classic",
            Color.FromRgb(20, 22, 28),
            Color.FromRgb(36, 40, 50),
            Color.FromRgb(50, 55, 68),
            Color.FromArgb(95, 190, 205, 225),
            Color.FromRgb(155, 168, 184),
            Color.FromRgb(0, 255, 0),
            Color.FromRgb(255, 204, 0),
            Color.FromRgb(255, 224, 112),
            Color.FromRgb(212, 155, 42),
            Color.FromRgb(154, 104, 16),
            Color.FromRgb(255, 32, 0),
            Color.FromRgb(255, 224, 0),
            Color.FromRgb(0, 235, 0),
            Color.FromRgb(220, 235, 220),
            Color.FromRgb(115, 130, 150),
            Color.FromRgb(56, 64, 78),
            Color.FromRgb(32, 36, 44))
    ];

    private int currentThemeIndex = 0;

    private readonly List<MediaEntry> allEntries = new();
    private readonly List<string> scannedFolders = new();
    private readonly HashSet<string> likedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> playCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> resumePositions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> savedStreams = new(StringComparer.OrdinalIgnoreCase);
    private List<AlbumGroup> allAlbums = new();
    private List<ArtistGroup> allArtists = new();
    private List<PlaylistGroup> allPlaylists = new();
    private readonly List<MediaEntry> partyQueue = new();
    private readonly List<CastZoneItem> castZoneItems = new();
    private MediaEntry? tagEditingEntry;
    private string? pendingCoverArtPath;

    private static readonly RadioPresetOption[] RadioPresets =
    [
        new("📻 Select a Pre-Loaded Hi-Fi Station…", "", ""),
        new("🤘 SomaFM — Metal Detector (Heavy Metal, 128k MP3)", "SomaFM Metal Detector", "http://ice1.somafm.com/metal-128-mp3"),
        new("💀 SomaFM — Doomed (Doom, Dark & Industrial Metal)", "SomaFM Doomed", "http://ice1.somafm.com/doomed-128-mp3"),
        new("⚡ MetalRock.FM — Hard Rock & Classic/Modern Metal", "MetalRock.FM", "http://192.99.62.212:9408/metalrockfm"),
        new("🔥 Radio Caprice — Heavy Metal", "Radio Caprice Heavy Metal", "http://79.120.77.11:8002/heavymetal"),
        new("☠ Radio Caprice — Death Metal", "Radio Caprice Death Metal", "http://79.120.77.11:8002/deathmetal"),
        new("🎻 Radio Caprice — Symphonic Metal", "Radio Caprice Symphonic Metal", "http://79.120.77.11:8002/symphometal"),
        new("🌴 Radio Paradise — Main Mix (320kbps MP3)", "Radio Paradise Main Mix", "http://stream.radioparadise.com/mp3-320"),
        new("💎 Radio Paradise — Main Mix (FLAC Lossless)", "Radio Paradise FLAC", "https://stream.radioparadise.com/flac"),
        new("🎸 Radio Paradise — Rock Mix (320kbps)", "Radio Paradise Rock Mix", "http://stream.radioparadise.com/rock-320"),
        new("🥗 SomaFM — Groove Salad (Ambient Downtempo)", "SomaFM Groove Salad", "http://ice1.somafm.com/groovesalad-256-mp3"),
        new("💻 SomaFM — DEF CON Radio (Hacker & Electronic)", "SomaFM DEF CON Radio", "http://ice1.somafm.com/defcon-256-mp3"),
        new("🌆 Nightride FM — Synthwave & Outrun", "Nightride FM Synthwave", "https://stream.nightride.fm/nightride.mp3")
    ];

    private SidebarMode sidebarMode = SidebarMode.Tracks;
    private string? activeAlbumFilter;
    private string? activeArtistFilter;
    private PlaylistGroup? activePlaylistFilter;

    private readonly AudioEqualizerEngine eqEngine = new();
    private readonly NetworkCastEngine castEngine = new();
    private readonly PhoneRemoteServer remoteServer = new();
    private readonly DispatcherTimer uiTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly List<(Rectangle Fill, Rectangle Peak)> bars = new();
    private readonly double[] peaks = new double[36];
    private readonly DateTime[] peakUntil = new DateTime[36];
    private readonly float[] bandLevels = new float[4];

    private static readonly Geometry PlayIcon = Geometry.Parse("M2,0 L14,8 2,16 Z");
    private static readonly Geometry PauseIcon = Geometry.Parse("M2,0 H6 V16 H2 Z M10,0 H14 V16 H10 Z");

    private static readonly string[] EqFreqNames = ["20", "50", "100", "200", "1k", "2k", "10k", "20k"];

    private static readonly (string Name, double[] Gains)[] EqPresets =
    [
        ("Warm Curve",      [ 0.5,  2.8,  5.2,  1.8, -0.6, -2.0,  0.4,  2.2 ]),
        ("Bass Boost",      [ 5.5,  7.5,  5.0,  1.2,  0.0,  0.5,  1.8,  2.5 ]),
        ("Hi-Fi Reference", [ 2.5,  3.8,  1.4, -0.8,  0.4,  2.6,  4.5,  3.8 ]),
        ("Vocal Clarity",   [-1.5, -0.5,  1.5,  4.2,  5.2,  3.4,  1.0,  0.0 ]),
        ("Flat Studio",     [ 0.0,  0.0,  0.0,  0.0,  0.0,  0.0,  0.0,  0.0 ])
    ];
    private int currentEqPresetIndex = 0;
    private readonly double[] currentEqGains = [0.5, 2.8, 5.2, 1.8, -0.6, -2.0, 0.4, 2.2];
    private bool isDraggingEq;

    // Auto-EQ: a per-song correction added on top of the user's own curve (currentEqGains is never overwritten).
    private bool autoEqEnabled;
    private readonly double[] autoEqOffsets = new double[8];
    private readonly Dictionary<string, double[]> autoEqCache = new(StringComparer.OrdinalIgnoreCase);

    private double[] EffectiveEqGains()
    {
        var effective = new double[currentEqGains.Length];
        for (int i = 0; i < effective.Length; i++)
            effective[i] = Math.Clamp(currentEqGains[i] + (i < autoEqOffsets.Length ? autoEqOffsets[i] : 0), -12, 12);
        return effective;
    }

    private void ApplyEqToEngine() => eqEngine.SetGains(EffectiveEqGains());

    private void SetAutoEqOffsets(double[]? offsets)
    {
        for (int i = 0; i < autoEqOffsets.Length; i++)
            autoEqOffsets[i] = offsets is { Length: 8 } ? offsets[i] : 0;
        ApplyEqToEngine();
        RenderEqualizerSpline();
        UpdateSignalPathUi();
    }

    private async Task<double[]?> GetAutoEqOffsetsAsync(string path)
    {
        if (autoEqCache.TryGetValue(path, out var cached)) return cached;
        var offsets = await Task.Run(() => AutoEqAnalyzer.Analyze(path));
        if (offsets is not null) autoEqCache[path] = offsets;
        return offsets;
    }

    private async void QuickAutoEqBtn_Click(object sender, RoutedEventArgs e)
    {
        autoEqEnabled = !autoEqEnabled;
        UpdateDspQuickButtons();
        SaveLibraryStateInBackground();

        if (!autoEqEnabled)
        {
            SetAutoEqOffsets(null);
            return;
        }

        // Switched on mid-song: analyse what's playing now.
        if (playingEntry is { IsRemote: false } current && !IsVideoEntry(current) && usingEqEngine)
        {
            int gen = playGeneration;
            var offsets = await GetAutoEqOffsetsAsync(current.Source);
            if (gen == playGeneration && autoEqEnabled) SetAutoEqOffsets(offsets);
        }
    }

    private bool isMiniPlayerMode;
    private bool isFullscreenVideo;
    private double savedWindowWidth = 1280;
    private double savedWindowHeight = 820;

    // PotPlayer & VLC Power Features State
    private static readonly double[] SpeedOptions = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];
    private int currentSpeedIndex = 2; // 1.0x
    private TimeSpan? loopPointA;
    private TimeSpan? loopPointB;
    private List<SubtitleCue> activeSubtitles = new();
    private double subtitleOffsetSeconds;
    private int aspectModeIndex; // 0=Fit, 1=21:9 Crop, 2=Zoom 125%, 3=Stretch
    private int brightnessModeIndex; // 0=100%, 1=125%, 2=150%
    private bool isMuted;
    private double preMuteVolume = 75;
    private static readonly int[] SleepMinutesOptions = [0, 15, 30, 60, 90];
    private int sleepOptionIndex;
    private DateTime? sleepStopAtUtc;

    private WasapiLoopbackCapture? capture;
    private volatile bool meterFromEngine;
    private volatile float loudness;
    private int currentIndex = -1;
    private bool closed;
    private bool isPlaying;
    private bool isShuffle;
    private bool mediaOpened;
    private bool usingEqEngine;
    private bool usingNetworkCast;
    private bool suppressZoneSelectionChange;
    private int castPollCounter;
    private TimeSpan castPosition;
    private TimeSpan castDuration;
    private MediaEntry? playingEntry;
    private TrackDetails? trackDetails;
    private bool hasLocalCover;
    private readonly Random rng = new();
    private readonly Dictionary<Guid, BitmapSource> releaseCovers = new();
    private readonly Dictionary<(string Album, string Artist), ReleaseMatch> releaseMatches = new();

    private static readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".flac", ".mp3", ".wav", ".ogg", ".m4a", ".aac", ".mp4", ".mkv", ".avi", ".mov", ".webm" };

    private static readonly HashSet<string> videoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".avi", ".mov", ".webm" };

    public MainWindow()
    {
        InitializeComponent();
        InitializeMenu();
        ApplyEqToEngine();
        eqEngine.GaplessAdvanced += path =>
        {
            int gen = playGeneration;
            Dispatcher.BeginInvoke(() => OnGaplessAdvanced(path, gen));
        };
        eqEngine.PlaybackEnded += (_, _) =>
        {
            int gen = playGeneration;
            Dispatcher.BeginInvoke(() =>
            {
                // Ignore stale end-of-track events from a previous song (prevents skipping the song you just picked)
                if (gen != playGeneration) return;
                if (!isPlaying || !usingEqEngine || allEntries.Count == 0) return;
                if (eqEngine.IsActive && eqEngine.TotalTime > TimeSpan.Zero &&
                    eqEngine.CurrentTime < eqEngine.TotalTime - TimeSpan.FromSeconds(2)) return;
                Next();
            });
        };

        PopulateDacDevices();
        PopulateRadioPresets();
        PopulateCastZoneList([]);
        BuildMeters();
        BuildEqualizer();
        ApplyTheme(0);
        UpdateSignalPathUi();
        UpdateDspQuickButtons();
        UpdateSidebarTabStyles();
        RefreshLibrary();
        InitializeHome();
        SetupPhoneRemoteServer();

        uiTimer.Tick += UiTimer_Tick;
        uiTimer.Start();
        StartVisualizer();

        SourceInitialized += (_, _) =>
        {
            HookMediaKeys();
            StartMediaTransport();
        };
        Loaded += async (_, _) =>
        {
            await RestoreSavedLibraryAsync();
            RefreshUpdateButtonBadge(); // after settings load, so "check automatically" is respected
            _ = ScanNetworkDevicesAsync();
            _ = RestoreRememberedIptvAsync(); // Live TV the user chose to remember (IptvSourceStore)
        };
        Closed += (_, _) =>
        {
            SaveCurrentResumePosition();
            SaveLibraryStateInBackground(waitForWrite: true);
            closed = true;
            uiTimer.Stop();
            mediaTransport?.Dispose();
            capture?.Dispose();
            eqEngine.Dispose();
            castEngine.Dispose();
            remoteServer.Dispose();
            djPanel?.Deactivate();
            VideoSurface.Close();
        };
    }

    // =====================================================================
    // PotPlayer & VLC Power Features: Speed, A-B Loop, Frame Step, Subtitles,
    // Aspect Ratio, Rotate, Brightness, Snapshot, Sleep Timer, Drag-and-Drop
    // =====================================================================

    private void CycleSpeed_Click(object sender, RoutedEventArgs e)
    {
        currentSpeedIndex = (currentSpeedIndex + 1) % SpeedOptions.Length;
        ApplyPlaybackSpeed();
    }

    private void ChangeSpeedByStep(int delta)
    {
        currentSpeedIndex = Math.Clamp(currentSpeedIndex + delta, 0, SpeedOptions.Length - 1);
        ApplyPlaybackSpeed();
    }

    private void ApplyPlaybackSpeed()
    {
        double speed = SpeedOptions[currentSpeedIndex];
        SpeedBtn.Content = $"Speed: {speed:0.##}x ▾";
        try { VideoSurface.SpeedRatio = speed; } catch { }
    }

    private void CycleAbLoop_Click(object sender, RoutedEventArgs e)
    {
        TimeSpan currentPos = GetCurrentPlaybackPosition();
        if (loopPointA is null)
        {
            loopPointA = currentPos;
            loopPointB = null;
            AbLoopBtn.Content = $"Loop: [A {FormatTime(currentPos)} → …]";
            AbLoopBtn.Foreground = (Brush)FindResource("Accent");
        }
        else if (loopPointB is null)
        {
            if (currentPos > loopPointA.Value + TimeSpan.FromSeconds(1))
            {
                loopPointB = currentPos;
                AbLoopBtn.Content = $"Loop: [{FormatTime(loopPointA.Value)} ↔ {FormatTime(currentPos)}]";
                AbLoopBtn.Foreground = (Brush)FindResource("AccentWarm");
            }
            else
            {
                loopPointA = null;
                AbLoopBtn.Content = "Loop: A–B";
                AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246));
            }
        }
        else
        {
            loopPointA = null;
            loopPointB = null;
            AbLoopBtn.Content = "Loop: A–B";
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246));
        }
    }

    private void FrameStep_Click(object sender, RoutedEventArgs e)
    {
        if (!mediaOpened) return;
        if (isPlaying)
        {
            if (usingEqEngine) eqEngine.Pause();
            else VideoSurface.Pause();
            isPlaying = false;
        }
        SeekByOffset(TimeSpan.FromMilliseconds(33.33)); // Step 1 frame (~30fps)
        NowPlaying.Text = $"Frame Step → {FormatTime(GetCurrentPlaybackPosition())}";
    }

    private void LoadSubtitles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Subtitle files|*.srt;*.vtt|All files|*.*",
            Title = "Load .SRT or .VTT Subtitle File"
        };
        if (dialog.ShowDialog(this) != true) return;
        LoadSubtitleFile(dialog.FileName);
    }

    private void LoadSubtitleFile(string path)
    {
        activeSubtitles = VideoCinemaEngine.ParseSubtitleFile(path);
        subtitleOffsetSeconds = 0;
        if (activeSubtitles.Count > 0)
        {
            LoadSubBtn.Content = $"Sub: {activeSubtitles.Count} cues ✓";
            LoadSubBtn.Foreground = (Brush)FindResource("Accent");
            SubEarlierBtn.Visibility = Visibility.Visible;
            SubLaterBtn.Visibility = Visibility.Visible;
            NowPlaying.Text = $"Loaded subtitles: {Path.GetFileName(path)} ({activeSubtitles.Count} lines)";
        }
        else
        {
            LoadSubBtn.Content = "Subtitles (.SRT)";
            SubEarlierBtn.Visibility = Visibility.Collapsed;
            SubLaterBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void SubEarlier_Click(object sender, RoutedEventArgs e)
    {
        subtitleOffsetSeconds -= 0.5;
        NowPlaying.Text = $"Subtitle Timing Sync: {subtitleOffsetSeconds:+0.0;-0.0;0.0}s";
    }

    private void SubLater_Click(object sender, RoutedEventArgs e)
    {
        subtitleOffsetSeconds += 0.5;
        NowPlaying.Text = $"Subtitle Timing Sync: {subtitleOffsetSeconds:+0.0;-0.0;0.0}s";
    }

    private void CycleAspect_Click(object sender, RoutedEventArgs e)
    {
        aspectModeIndex = (aspectModeIndex + 1) % 4;
        switch (aspectModeIndex)
        {
            case 0:
                VideoSurface.Stretch = Stretch.Uniform;
                VideoScaleTransform.ScaleX = 1.0;
                VideoScaleTransform.ScaleY = 1.0;
                AspectBtn.Content = "Aspect: Fit ▾";
                break;
            case 1:
                VideoSurface.Stretch = Stretch.UniformToFill;
                VideoScaleTransform.ScaleX = 1.0;
                VideoScaleTransform.ScaleY = 1.0;
                AspectBtn.Content = "Aspect: 21:9 Crop ▾";
                break;
            case 2:
                VideoSurface.Stretch = Stretch.Uniform;
                VideoScaleTransform.ScaleX = 1.25;
                VideoScaleTransform.ScaleY = 1.25;
                AspectBtn.Content = "Aspect: Zoom 125% ▾";
                break;
            case 3:
                VideoSurface.Stretch = Stretch.Fill;
                VideoScaleTransform.ScaleX = 1.0;
                VideoScaleTransform.ScaleY = 1.0;
                AspectBtn.Content = "Aspect: Stretch ▾";
                break;
        }
    }

    private void RotateVideo_Click(object sender, RoutedEventArgs e)
    {
        double nextAngle = (VideoRotateTransform.Angle + 90) % 360;
        VideoRotateTransform.Angle = nextAngle;
        RotateBtn.Content = nextAngle == 0 ? "Rotate ⟳" : $"Rotate {nextAngle:0}°";
    }

    private void CycleBrightness_Click(object sender, RoutedEventArgs e)
    {
        brightnessModeIndex = (brightnessModeIndex + 1) % 3;
        switch (brightnessModeIndex)
        {
            case 0:
                VideoBrightnessOverlay.Opacity = 0.0;
                BrightBtn.Content = "Bright: 100%";
                break;
            case 1:
                VideoBrightnessOverlay.Opacity = 0.08;
                BrightBtn.Content = "Bright: 125% ☀";
                break;
            case 2:
                VideoBrightnessOverlay.Opacity = 0.16;
                BrightBtn.Content = "Bright: 150% ☀";
                break;
        }
    }

    private void TakeSnapshot_Click(object sender, RoutedEventArgs e)
    {
        string hint = playingEntry?.DisplayTitle ?? "Frame";
        string? saved = VideoCinemaEngine.SaveVisualSnapshot(StageBorder, hint);
        if (!string.IsNullOrEmpty(saved))
        {
            NowPlaying.Text = $"📷 Snapshot saved → {Path.GetFileName(saved)}";
            SetScanStatus($"Saved HD frame snapshot to: {saved}");
        }
    }

    private void CycleSleepTimer_Click(object sender, RoutedEventArgs e)
    {
        sleepOptionIndex = (sleepOptionIndex + 1) % SleepMinutesOptions.Length;
        int mins = SleepMinutesOptions[sleepOptionIndex];
        if (mins == 0)
        {
            sleepStopAtUtc = null;
            SleepTimerText.Text = "🌙 Sleep: Off";
            SleepTimerText.Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246));
        }
        else
        {
            sleepStopAtUtc = DateTime.UtcNow.AddMinutes(mins);
            SleepTimerText.Text = $"🌙 Sleep: {mins}m";
            SleepTimerText.Foreground = (Brush)FindResource("Accent");
        }
    }

    private void PopulateRadioPresets()
    {
        RadioPresetCombo.ItemsSource = RadioPresets;
        RadioPresetCombo.SelectedIndex = 0;
    }

    private void RadioPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RadioPresetCombo.SelectedItem is not RadioPresetOption opt || string.IsNullOrEmpty(opt.StreamUrl))
            return;

        StreamUrlBox.Text = opt.StreamUrl;
        StreamNameBox.Text = opt.StationName;
    }

    private void ToggleStreamUrlBar_Click(object sender, RoutedEventArgs e)
    {
        StreamUrlPanel.Visibility = StreamUrlPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void PlayStreamUrl_Click(object sender, RoutedEventArgs e)
    {
        string url = StreamUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            MessageBox.Show(this, "Enter a valid http:// or https:// stream URL.", "Capsaicin Stream Player", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string title = string.IsNullOrWhiteSpace(StreamNameBox.Text) ? uri.Host : StreamNameBox.Text.Trim();
        string display = "🌐 " + title;

        var existing = allEntries.FirstOrDefault(x => x.IsRemote && string.Equals(x.Source, url, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new MediaEntry(display, url, isRemote: true);
            allEntries.Insert(0, existing);
            savedStreams[url] = display;
            RefreshLibrary();
            SaveLibraryStateInBackground();
        }

        StreamUrlPanel.Visibility = Visibility.Collapsed;
        LoadAndPlay(existing);
    }

    // =====================================================================
    // Right-Click Context Menu, Up-Next Party Queue, Tag Editor & Car USB Export
    // =====================================================================

    private void ContextPlayNow_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is MediaEntry entry)
        {
            CloseAlbumBrowser_Click(sender, e);
            LoadAndPlay(entry);
        }
    }

    private void ContextPlayNext_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is not MediaEntry entry) return;
        partyQueue.Remove(entry);
        partyQueue.Insert(0, entry);
        RebuildGroups();
        if (sidebarMode == SidebarMode.Playlists || activePlaylistFilter?.Name == "Up-Next Party Queue")
            RefreshLibrary();
        SchedulePrepareNext(); // the gapless next song must follow the queue change
        NowPlaying.Text = $"⏭ Queued Next: {entry.DisplayTitle} ({partyQueue.Count} in Party Queue)";
        SetScanStatus($"Queued '{entry.DisplayTitle}' to play next.");
    }

    private void ContextAddToQueue_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is not MediaEntry entry) return;
        partyQueue.Add(entry);
        RebuildGroups();
        if (sidebarMode == SidebarMode.Playlists || activePlaylistFilter?.Name == "Up-Next Party Queue")
            RefreshLibrary();
        SchedulePrepareNext();
        NowPlaying.Text = $"➕ Added to Party Queue: {entry.DisplayTitle} ({partyQueue.Count} queued)";
        SetScanStatus($"Added '{entry.DisplayTitle}' to Up-Next Party Queue ({partyQueue.Count} total).");
    }

    private void ContextToggleLike_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is MediaEntry entry)
            ToggleTrackLike(entry);
    }

    private void ContextEditTags_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is MediaEntry entry)
            OpenTagEditorForEntry(entry);
    }

    private async void ContextExportCarUsb_Click(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is MediaEntry entry)
            await ExportTrackForCarUsbAsync(entry);
    }

    private void ContextShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        var entry = (MediaList.SelectedItem as MediaEntry) ?? playingEntry;
        if (entry is null || entry.IsRemote || !File.Exists(entry.Source)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{entry.Source}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OpenTagEditor_Click(object sender, RoutedEventArgs e)
    {
        var target = (MediaList.Visibility == Visibility.Visible ? MediaList.SelectedItem as MediaEntry : null) ?? playingEntry;
        if (target is null)
        {
            MessageBox.Show(this, "Pick a song first: select it in the Songs list (or play it), then choose Edit Track Tags.\n\n" +
                "Tip: right-click any song for Edit Song Tags. To combine two spellings of the same artist, right-click the artist in Artists and choose Merge / Rename Artist.",
                "Capsaicin Tag Editor", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        OpenTagEditorForEntry(target);
    }

    private void OpenTagEditorForEntry(MediaEntry entry)
    {
        if (entry.IsRemote || !File.Exists(entry.Source))
        {
            MessageBox.Show(this, "Tag editing is only available for local audio/video files on disk.", "Capsaicin Tag Editor", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        tagEditingEntry = entry;
        pendingCoverArtPath = null;
        var details = TrackDetails.Read(entry.Source);

        EditTagTitleBox.Text = !string.IsNullOrWhiteSpace(details.Title) ? details.Title : entry.DisplayTitle;
        EditTagArtistBox.Text = !string.IsNullOrWhiteSpace(details.Artist) ? details.Artist : entry.DisplayArtist;
        EditTagAlbumBox.Text = !string.IsNullOrWhiteSpace(details.Album) ? details.Album : entry.FolderAlbum;
        EditTagYearBox.Text = details.Year > 0 ? details.Year.ToString() : "";
        EditTagGenreBox.Text = details.Genre ?? "";
        TagEditorStatusText.Text = $"Editing: {Path.GetFileName(entry.Source)}";
        TagEditorPanel.Visibility = Visibility.Visible;
    }

    private void CloseTagEditor_Click(object sender, RoutedEventArgs e)
    {
        TagEditorPanel.Visibility = Visibility.Collapsed;
        tagEditingEntry = null;
        pendingCoverArtPath = null;
    }

    private void PickCoverArtToEmbed_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Image files|*.jpg;*.jpeg;*.png;*.bmp|All files|*.*",
            Title = "Select Album Cover Image to Embed in Audio File"
        };
        if (dlg.ShowDialog(this) != true) return;
        pendingCoverArtPath = dlg.FileName;
        TagEditorStatusText.Text = $"Cover ready to embed: {Path.GetFileName(dlg.FileName)}";
    }

    private async void SaveTagsToFile_Click(object sender, RoutedEventArgs e)
    {
        if (tagEditingEntry is not { } entry || entry.IsRemote || !File.Exists(entry.Source)) return;

        bool wasCurrentlyPlaying = ReferenceEquals(playingEntry, entry);
        TimeSpan resumeTime = GetCurrentPlaybackPosition();
        bool wasPlayingActive = isPlaying;

        try
        {
            // Temporarily release file handle if the currently playing song is being written
            if (wasCurrentlyPlaying)
            {
                if (usingEqEngine) eqEngine.StopAndClose();
                else VideoSurface.Close();
            }

            string newTitle = EditTagTitleBox.Text.Trim();
            string newArtist = EditTagArtistBox.Text.Trim();
            string newAlbum = EditTagAlbumBox.Text.Trim();
            string newGenre = EditTagGenreBox.Text.Trim();
            uint.TryParse(EditTagYearBox.Text.Trim(), out uint newYear);
            string? coverPath = pendingCoverArtPath;

            await Task.Run(() =>
            {
                using var tfile = TagLib.File.Create(entry.Source);
                if (!string.IsNullOrWhiteSpace(newTitle)) tfile.Tag.Title = newTitle;
                if (!string.IsNullOrWhiteSpace(newArtist))
                {
                    tfile.Tag.Performers = [newArtist];
                    tfile.Tag.AlbumArtists = [newArtist];
                }
                if (!string.IsNullOrWhiteSpace(newAlbum)) tfile.Tag.Album = newAlbum;
                if (newYear > 0) tfile.Tag.Year = newYear;
                if (!string.IsNullOrWhiteSpace(newGenre)) tfile.Tag.Genres = [newGenre];

                if (!string.IsNullOrEmpty(coverPath) && File.Exists(coverPath))
                {
                    var pic = new TagLib.Picture(coverPath)
                    {
                        Type = TagLib.PictureType.FrontCover,
                        Description = "Front Cover"
                    };
                    tfile.Tag.Pictures = [pic];
                }
                tfile.Save();
            });

            TagEditorPanel.Visibility = Visibility.Collapsed;
            SetScanStatus($"Saved updated metadata tags to {Path.GetFileName(entry.Source)}.");

            // The tag editor writes Album Artist, so group this song under it right away.
            if (!string.IsNullOrWhiteSpace(newArtist))
            {
                entry.TagArtist = newArtist;
                tagArtists[entry.Source] = newArtist;
                RebuildGroups();
                RefreshLibrary();
                SaveLibraryStateInBackground();
            }

            if (wasCurrentlyPlaying)
            {
                LoadAndPlay(entry);
                if (resumeTime > TimeSpan.FromSeconds(1))
                    SetPlaybackPosition(resumeTime);
                if (!wasPlayingActive)
                    PlayPause_Click(this, new RoutedEventArgs());
            }
        }
        catch (Exception ex)
        {
            TagEditorStatusText.Text = "Could not write tags: " + ex.Message;
        }
    }

    private async void ExportCurrentTrackCarUsb_Click(object sender, RoutedEventArgs e)
    {
        var target = playingEntry ?? (MediaList.SelectedItem as MediaEntry);
        if (target is not null)
            await ExportTrackForCarUsbAsync(target);
    }

    private async Task ExportTrackForCarUsbAsync(MediaEntry entry)
    {
        if (entry.IsRemote || !File.Exists(entry.Source))
        {
            MessageBox.Show(this, "Select a local audio track to export.", "Car USB Audio Exporter", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            string musicDir = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrWhiteSpace(musicDir))
                musicDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            string exportFolder = Path.Combine(musicDir, "Capsaicin Car USB Exports");
            Directory.CreateDirectory(exportFolder);

            string safeArtist = string.Join("_", (string.IsNullOrWhiteSpace(entry.DisplayArtist) ? "Track" : entry.DisplayArtist).Split(Path.GetInvalidFileNameChars())).Trim();
            string safeTitle = string.Join("_", entry.DisplayTitle.Split(Path.GetInvalidFileNameChars())).Trim();
            string outPath = Path.Combine(exportFolder, $"{safeArtist} - {safeTitle}.wav");

            SetScanStatus($"Exporting '{entry.DisplayTitle}' to 16-bit/44.1kHz Car USB WAV…");
            NowPlaying.Text = $"💾 Exporting Car USB Audio → {Path.GetFileName(outPath)}…";

            await Task.Run(() =>
            {
                using var reader = new AudioFileReader(entry.Source);
                WaveFileWriter.CreateWaveFile16(outPath, reader);

                try
                {
                    var srcDetails = TrackDetails.Read(entry.Source);
                    using var destTag = TagLib.File.Create(outPath);
                    destTag.Tag.Title = !string.IsNullOrWhiteSpace(srcDetails.Title) ? srcDetails.Title : entry.DisplayTitle;
                    destTag.Tag.Performers = [!string.IsNullOrWhiteSpace(srcDetails.Artist) ? srcDetails.Artist : entry.DisplayArtist];
                    destTag.Tag.Album = !string.IsNullOrWhiteSpace(srcDetails.Album) ? srcDetails.Album : entry.FolderAlbum;
                    if (srcDetails.Year > 0) destTag.Tag.Year = (uint)srcDetails.Year;
                    destTag.Save();
                }
                catch { }
            });

            NowPlaying.Text = $"✓ Exported for Car USB → {Path.GetFileName(outPath)}";
            SetScanStatus($"Car USB Export ready: {outPath}");
        }
        catch (Exception ex)
        {
            SetScanStatus($"Car USB Export failed: {ex.Message}");
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DjPanel.DragFormat)) return; // a song dragged onto a DJ deck (DjPanel handles it)
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] droppedPaths || droppedPaths.Length == 0) return;

        MediaEntry? firstToPlay = null;
        foreach (string path in droppedPaths)
        {
            if (Directory.Exists(path))
            {
                await ScanFolderAsync(path);
                continue;
            }
            if (!File.Exists(path)) continue;

            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".srt" or ".vtt")
            {
                LoadSubtitleFile(path);
                continue;
            }

            if (extensions.Contains(ext))
            {
                var entry = allEntries.Find(item => !item.IsRemote && StringComparer.OrdinalIgnoreCase.Equals(item.Source, path));
                if (entry is null)
                {
                    entry = new MediaEntry(Path.GetFileName(path), path);
                    allEntries.Add(entry);
                }
                firstToPlay ??= entry;
            }
        }

        if (firstToPlay is not null)
        {
            RebuildGroups();
            RefreshLibrary();
            SaveLibraryStateInBackground();
            CloseAlbumBrowser_Click(sender, new RoutedEventArgs());
            LoadAndPlay(firstToPlay);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleMenuShortcut(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && isFullscreenVideo)
        {
            SetFullscreenVideo(false);
            e.Handled = true;
            return;
        }

        // Do not intercept typing when a TextBox has keyboard focus
        if (Keyboard.FocusedElement is TextBox) return;

        switch (e.Key)
        {
            case Key.Space:
                PlayPause_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Right:
                SeekByOffset(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(5));
                e.Handled = true;
                break;
            case Key.Left:
                SeekByOffset(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? TimeSpan.FromSeconds(-30) : TimeSpan.FromSeconds(-5));
                e.Handled = true;
                break;
            case Key.Up:
                Volume.Value = Math.Clamp(Volume.Value + 5, 0, 200);
                e.Handled = true;
                break;
            case Key.Down:
                Volume.Value = Math.Clamp(Volume.Value - 5, 0, 200);
                e.Handled = true;
                break;
            case Key.M:
                MuteToggle_Click(this, null!);
                e.Handled = true;
                break;
            case Key.F:
            case Key.F11:
                ToggleFullscreenVideo_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.E:
                FrameStep_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.S:
                TakeSnapshot_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.C:
                CycleAspect_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.L:
                CycleAbLoop_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.OemOpenBrackets:
                ChangeSpeedByStep(-1);
                e.Handled = true;
                break;
            case Key.OemCloseBrackets:
                ChangeSpeedByStep(1);
                e.Handled = true;
                break;
        }
    }

    private TimeSpan GetCurrentPlaybackPosition()
    {
        if (usingNetworkCast) return castPosition;
        if (usingEqEngine && eqEngine.IsActive) return eqEngine.CurrentTime;
        if (mediaOpened) return VideoSurface.Position;
        return TimeSpan.Zero;
    }

    private TimeSpan GetCurrentPlaybackDuration()
    {
        if (usingNetworkCast) return castDuration;
        if (usingEqEngine && eqEngine.IsActive) return eqEngine.TotalTime;
        if (mediaOpened && VideoSurface.NaturalDuration.HasTimeSpan) return VideoSurface.NaturalDuration.TimeSpan;
        return TimeSpan.Zero;
    }

    private void SeekByOffset(TimeSpan delta)
    {
        TimeSpan dur = GetCurrentPlaybackDuration();
        if (dur <= TimeSpan.Zero) return;
        TimeSpan target = TimeSpan.FromSeconds(Math.Clamp((GetCurrentPlaybackPosition() + delta).TotalSeconds, 0, dur.TotalSeconds));
        SetPlaybackPosition(target);
    }

    private void SetPlaybackPosition(TimeSpan target)
    {
        if (usingNetworkCast)
        {
            castPosition = target;
            _ = castEngine.SeekAsync(target);
        }
        else if (usingEqEngine && eqEngine.IsActive)
        {
            eqEngine.CurrentTime = target;
        }
        else if (mediaOpened)
        {
            VideoSurface.Position = target;
        }
    }

    private void SaveCurrentResumePosition()
    {
        if (playingEntry is null || playingEntry.IsRemote) return;
        TimeSpan pos = GetCurrentPlaybackPosition();
        TimeSpan dur = GetCurrentPlaybackDuration();
        // Remember resume position for movies, videos, or long mixes (> 3 minutes)
        if (dur.TotalSeconds >= 180 && pos.TotalSeconds >= 10 && pos.TotalSeconds < dur.TotalSeconds * 0.95)
        {
            resumePositions[playingEntry.Source] = Math.Round(pos.TotalSeconds, 1);
        }
        else if (dur.TotalSeconds >= 180 && pos.TotalSeconds >= dur.TotalSeconds * 0.95)
        {
            resumePositions.Remove(playingEntry.Source);
        }
    }

    private void MuteToggle_Click(object sender, MouseButtonEventArgs e)
    {
        if (!isMuted && Volume.Value > 0)
        {
            isMuted = true;
            preMuteVolume = Volume.Value;
            Volume.Value = 0;
        }
        else
        {
            isMuted = false;
            Volume.Value = preMuteVolume > 0 ? preMuteVolume : 75;
        }
    }

    // =====================================================================

    // Windows media overlay + global media keys (System Media Transport Controls)
    private MediaTransportService? mediaTransport;
    private bool smtcActive;

    private void StartMediaTransport()
    {
        var service = new MediaTransportService(this);
        service.PlayRequested += () => { if (!isPlaying) PlayPause_Click(this, new RoutedEventArgs()); };
        service.PauseRequested += () => { if (isPlaying) PlayPause_Click(this, new RoutedEventArgs()); };
        service.NextRequested += Next;
        service.PreviousRequested += () => Previous_Click(this, new RoutedEventArgs());
        service.StopRequested += () => Stop_Click(this, new RoutedEventArgs());
        if (service.Start())
        {
            mediaTransport = service;
            smtcActive = true;
        }
        else
        {
            service.Dispose();
        }
    }

    private void UpdateMediaTransport()
    {
        if (mediaTransport is null || closed) return;
        var entry = playingEntry;
        bool hasMedia = entry is not null && (mediaOpened || isPlaying);

        string title = trackDetails?.Title is { Length: > 0 } t ? t : entry?.DisplayTitle ?? "";
        string artist = trackDetails?.Artist is { Length: > 0 } a ? a : entry?.DisplayArtist ?? "";
        string album = trackDetails?.Album is { Length: > 0 } al ? al : entry?.FolderAlbum ?? "";
        string key = hasMedia ? $"{entry!.Source}|{title}|{artist}|{album}" : "";

        Func<byte[]?>? cover = entry is { IsRemote: false } ? () => AlbumArtwork.ReadRawBytes(entry.Source) : null;
        mediaTransport.Update(title, artist, album, key, isPlaying, hasMedia, cover);
    }

    private void HookMediaKeys()
    {
        try
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                source.AddHook(WndProc);
            }
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_APPCOMMAND = 0x0319;
        // When the Windows media controls are active they already deliver the keys (also in the background).
        if (msg == WM_APPCOMMAND && !smtcActive)
        {
            int cmd = (int)((uint)lParam >> 16) & ~0xF000;
            switch (cmd)
            {
                case 14:
                case 46:
                case 47:
                    PlayPause_Click(this, new RoutedEventArgs());
                    handled = true;
                    break;
                case 11:
                    Next();
                    handled = true;
                    break;
                case 12:
                    Previous_Click(this, new RoutedEventArgs());
                    handled = true;
                    break;
                case 13:
                    Stop_Click(this, new RoutedEventArgs());
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private void SetupPhoneRemoteServer()
    {
        remoteServer.GetStateCallback = () => Dispatcher.Invoke(() =>
            new RemoteStateDto(
                playingEntry?.DisplayTitle ?? "Ready",
                playingEntry?.DisplayArtist ?? "",
                playingEntry?.FolderAlbum ?? "",
                Clock.Text,
                (int)Math.Round(Volume.Value),
                isPlaying,
                playingEntry?.IsLiked ?? false,
                castEngine.ActiveRenderer?.FriendlyName ?? "This PC"));

        remoteServer.SearchTracksCallback = query => Dispatcher.Invoke(() =>
        {
            var q = (query ?? "").Trim();
            return allEntries
                .Select((entry, idx) => (entry, idx))
                .Where(x => string.IsNullOrEmpty(q) ||
                            x.entry.LibraryRowText.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            x.entry.DisplayArtist.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Take(60)
                .Select(x => new RemoteTrackDto(x.idx, x.entry.LibraryRowText, x.entry.DisplayArtist))
                .ToList();
        });

        remoteServer.CommandCallback = (action, val) => Dispatcher.Invoke(() =>
        {
            switch (action)
            {
                case "playpause":
                    PlayPause_Click(this, new RoutedEventArgs());
                    break;
                case "next":
                    Next();
                    break;
                case "prev":
                    Previous_Click(this, new RoutedEventArgs());
                    break;
                case "like":
                    if (playingEntry is not null) ToggleTrackLike(playingEntry);
                    break;
                case "theme":
                    CycleTheme_Click(this, new RoutedEventArgs());
                    break;
                case "vol":
                    if (double.TryParse(val, out double v)) Volume.Value = Math.Clamp(v, 0, 200);
                    break;
                case "playindex":
                    if (int.TryParse(val, out int idx) && idx >= 0 && idx < allEntries.Count)
                        LoadAndPlay(allEntries[idx]);
                    break;
            }
        });

        remoteServer.Start();
        PhoneRemoteUrlText.Text = remoteServer.RemoteUrl;
    }

    private void TogglePhoneRemote_Click(object sender, RoutedEventArgs e)
    {
        PhoneRemoteUrlText.Text = remoteServer.RemoteUrl;
        PhoneRemotePanel.Visibility = PhoneRemotePanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void CopyRemoteUrl_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(remoteServer.RemoteUrl);
            PhoneRemoteUrlText.Text = remoteServer.RemoteUrl + " (Copied!)";
        }
        catch { }
    }

    private int updateCheckTickCounter;
    private int playGeneration;
    private double savedSidebarWidth = 278;
    private bool isSeekDragging;

    // ---------------- Updates: GitHub Releases (+ local dev builds on this PC) ----------------

    private ReleaseInfo? latestRelease;
    private DateTime nextGitHubCheckUtc = DateTime.MinValue;
    private bool updateBusy;

    /// <summary>Called on startup and every ~10 seconds. Checks GitHub at most every 6 hours.</summary>
    private void RefreshUpdateButtonBadge()
    {
        if (updateBusy) return;

        if (autoCheckUpdates && DateTime.UtcNow >= nextGitHubCheckUtc)
        {
            nextGitHubCheckUtc = DateTime.UtcNow.AddHours(6);
            _ = Task.Run(async () =>
            {
                var release = await UpdateService.GetLatestReleaseAsync();
                await Dispatcher.InvokeAsync(() =>
                {
                    latestRelease = release ?? latestRelease;
                    ShowUpdateBadge();
                });
            });
        }
        ShowUpdateBadge();
    }

    private void ShowUpdateBadge()
    {
        if (updateBusy) return;
        try
        {
            bool available = UpdateService.IsNewer(latestRelease) || UpdateService.FindUninstalledLocalBuild() is not null;
            CheckUpdateText.Text = available ? "🔥 Update Ready!" : "🔄 Check Update";
            CheckUpdateText.Foreground = available
                ? (Brush)FindResource("AccentWarm")
                : new SolidColorBrush(Color.FromRgb(234, 241, 246));
            CheckUpdateButton.ToolTip = $"Capsaicin v{UpdateService.CurrentVersionText} · Updates from {UpdateService.ReleasesPage}";
        }
        catch { }
    }

    private async void CheckForUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (updateBusy) return;
        updateBusy = true;
        CheckUpdateText.Text = "Checking…";
        string current = UpdateService.CurrentVersionText;

        try
        {
            var release = await UpdateService.GetLatestReleaseAsync();
            if (release is not null) latestRelease = release;
            nextGitHubCheckUtc = DateTime.UtcNow.AddHours(6);

            // 1. A newer public release on GitHub
            if (UpdateService.IsNewer(release))
            {
                string notes = (release!.Notes ?? "").Trim();
                if (notes.Length > 700) notes = notes[..700] + "…";
                string prompt = $"Capsaicin v{release.Version.ToString(3)} is available. You have v{current}.\n\n" +
                                (notes.Length > 0 ? notes + "\n\n" : "") +
                                "Download and install it now? Capsaicin will restart. Your library, liked songs and settings are kept.";
                if (MessageBox.Show(this, prompt, "Capsaicin Update", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                    return;

                var progress = new Progress<double>(p => CheckUpdateText.Text = $"Downloading {p * 100:0}%");
                string installer = await UpdateService.DownloadInstallerAsync(release, progress);
                LaunchInstallerAndExit(installer);
                return;
            }

            // 2. Developer PC: a freshly built installer in dist\ that isn't installed yet
            string? localBuild = UpdateService.FindUninstalledLocalBuild();
            if (localBuild is not null)
            {
                string when = File.GetLastWriteTime(localBuild).ToString("MMM d, h:mm tt");
                if (MessageBox.Show(this,
                        $"A new local build is ready (built {when}).\n\nInstall it now? Capsaicin will restart.",
                        "Capsaicin Update", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    LaunchInstallerAndExit(localBuild);
                }
                return;
            }

            // 3. Nothing new
            string message = release is null
                ? $"You're running Capsaicin v{current}.\n\nCouldn't reach GitHub to check for updates, or no release has been published yet."
                : $"You're up to date. Capsaicin v{current} is the latest version.";
            MessageBox.Show(this, message, "Capsaicin Update", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The update couldn't be completed:\n\n" + ex.Message, "Capsaicin Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            updateBusy = false;
            ShowUpdateBadge();
        }
    }

    private void LaunchInstallerAndExit(string installerPath)
    {
        SaveCurrentResumePosition();
        SaveLibraryStateInBackground(waitForWrite: true); // the installer closes Capsaicin right away
        string targetDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = $"--silent-update \"{targetDir}\"",
            UseShellExecute = true
        });

        Close();
    }

    private void ToggleMiniPlayer_Click(object sender, RoutedEventArgs e)
    {
        isMiniPlayerMode = !isMiniPlayerMode;
        if (isMiniPlayerMode)
        {
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
            savedWindowWidth = Width;
            savedWindowHeight = Height;
            TopHeaderRow.Height = new GridLength(0);
            MainBodyRow.Height = new GridLength(0);
            TopHeaderBar.Visibility = Visibility.Collapsed;
            MainBodyGrid.Visibility = Visibility.Collapsed;
            RestoreFromMiniBtn.Visibility = Visibility.Visible;
            Width = 740;
            Height = 132;
            Topmost = true;
        }
        else
        {
            Topmost = false;
            TopHeaderBar.Visibility = Visibility.Visible;
            MainBodyGrid.Visibility = Visibility.Visible;
            RestoreFromMiniBtn.Visibility = Visibility.Collapsed;
            TopHeaderRow.Height = new GridLength(46);
            MainBodyRow.Height = new GridLength(1, GridUnitType.Star);
            Width = Math.Max(980, savedWindowWidth);
            Height = Math.Max(660, savedWindowHeight);
        }
    }

    private void VideoSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleFullscreenVideo_Click(sender, e);
        }
    }

    private void ToggleFullscreenVideo_Click(object sender, RoutedEventArgs e)
    {
        SetFullscreenVideo(!isFullscreenVideo);
    }

    private void SetFullscreenVideo(bool full)
    {
        isFullscreenVideo = full;
        if (isFullscreenVideo)
        {
            if (SidebarColumn.ActualWidth > 100) savedSidebarWidth = SidebarColumn.ActualWidth;
            bool isAudioPartyMode = HeroStage.Visibility == Visibility.Visible;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            TopHeaderRow.Height = new GridLength(0);
            TopHeaderBar.Visibility = Visibility.Collapsed;
            SidebarColumn.MinWidth = 0;
            SidebarColumn.Width = new GridLength(0);
            SidebarSplitter.Visibility = Visibility.Collapsed;
            SidebarPanel.Visibility = Visibility.Collapsed;
            // In Audio Living Room Party Visualizer Mode, keep the Scoville Spectrum + EQ deck glowing across the bottom!
            BottomMetersRow.Height = isAudioPartyMode ? new GridLength(168) : new GridLength(0);
            MetersAndEqGrid.Visibility = isAudioPartyMode ? Visibility.Visible : Visibility.Collapsed;
            FullscreenVideoBtn.Content = "Exit Theater ✕";
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = WindowState.Normal;
            TopHeaderRow.Height = new GridLength(46);
            TopHeaderBar.Visibility = Visibility.Visible;
            SidebarColumn.MinWidth = 200;
            SidebarColumn.Width = new GridLength(savedSidebarWidth);
            SidebarSplitter.Visibility = Visibility.Visible;
            SidebarPanel.Visibility = Visibility.Visible;
            ApplyEqPanelState(); // meter + EQ stay tucked away unless the EQ panel is open
            FullscreenVideoBtn.Content = "Theater ⛶";
        }
    }

    private void QuickTubeBtn_Click(object sender, RoutedEventArgs e)
    {
        TubeWarmthCheck.IsChecked = !(TubeWarmthCheck.IsChecked == true);
    }

    private void QuickCrossfeedBtn_Click(object sender, RoutedEventArgs e)
    {
        CrossfeedCheck.IsChecked = !(CrossfeedCheck.IsChecked == true);
    }

    private void QuickAutoLevelBtn_Click(object sender, RoutedEventArgs e)
    {
        AutoLevelCheck.IsChecked = !(AutoLevelCheck.IsChecked == true);
    }

    private void DspExtras_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        eqEngine.TubeWarmthEnabled = TubeWarmthCheck.IsChecked == true;
        eqEngine.CrossfeedEnabled = CrossfeedCheck.IsChecked == true;
        eqEngine.AutoLevelEnabled = AutoLevelCheck.IsChecked == true;
        UpdateDspQuickButtons();
        UpdateSignalPathUi();
        SaveLibraryStateInBackground();
    }

    private void UpdateDspQuickButtons()
    {
        var activeBrush = (Brush)FindResource("Accent");
        var normalBrush = new SolidColorBrush(Color.FromRgb(210, 224, 235));

        QuickTubeBtn.Content = eqEngine.TubeWarmthEnabled ? "Tube Warmth ✓" : "Tube Warmth";
        QuickTubeBtn.Foreground = eqEngine.TubeWarmthEnabled ? activeBrush : normalBrush;

        QuickCrossfeedBtn.Content = eqEngine.CrossfeedEnabled ? "Headphone Stage ✓" : "Headphone Stage";
        QuickCrossfeedBtn.Foreground = eqEngine.CrossfeedEnabled ? activeBrush : normalBrush;

        QuickAutoLevelBtn.Content = eqEngine.AutoLevelEnabled ? "Auto-Level ✓" : "Auto-Level";
        QuickAutoLevelBtn.Foreground = eqEngine.AutoLevelEnabled ? activeBrush : normalBrush;

        QuickAutoEqBtn.Content = autoEqEnabled ? "Auto-EQ ✓" : "Auto-EQ";
        QuickAutoEqBtn.Foreground = autoEqEnabled ? activeBrush : normalBrush;
    }

    private void RowLikeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MediaEntry entry })
        {
            ToggleTrackLike(entry);
        }
    }

    private void HeroLike_Click(object sender, RoutedEventArgs e)
    {
        if (playingEntry is not null)
        {
            ToggleTrackLike(playingEntry);
        }
    }

    private void ToggleTrackLike(MediaEntry entry)
    {
        entry.IsLiked = !entry.IsLiked;
        if (entry.IsLiked) likedPaths.Add(entry.Source);
        else likedPaths.Remove(entry.Source);

        if (ReferenceEquals(playingEntry, entry))
            HeroLikeBtn.Content = entry.IsLiked ? "♥ Liked" : "♡ Like";

        RebuildGroups();
        if (sidebarMode == SidebarMode.Playlists || activePlaylistFilter is not null)
            RefreshLibrary();
        SaveLibraryStateInBackground();
    }

    private void CycleTheme_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme((currentThemeIndex + 1) % Themes.Length);
        SaveLibraryStateInBackground();
    }

    public void ApplyTheme(int index)
    {
        currentThemeIndex = ((index % Themes.Length) + Themes.Length) % Themes.Length;
        var t = Themes[currentThemeIndex];

        static Color Lift(Color c, int delta) => Color.FromRgb(
            (byte)Math.Clamp(c.R + delta, 0, 255),
            (byte)Math.Clamp(c.G + delta, 0, 255),
            (byte)Math.Clamp(c.B + delta, 0, 255));

        Resources["Ink"] = new SolidColorBrush(t.Ink);

        // High-Gloss Split-Horizon Panel Gradient
        var panelGloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.18, 1) };
        panelGloss.GradientStops.Add(new GradientStop(Lift(t.Panel, 24), 0.0));
        panelGloss.GradientStops.Add(new GradientStop(Lift(t.Panel, 8), 0.12));
        panelGloss.GradientStops.Add(new GradientStop(t.Panel, 0.46));
        panelGloss.GradientStops.Add(new GradientStop(Lift(t.Ink, 3), 0.47));
        panelGloss.GradientStops.Add(new GradientStop(Lift(t.Ink, 7), 1.0));
        Resources["Panel"] = panelGloss;

        // High-Gloss Button & Control Surface Gradient
        var surfaceGloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        surfaceGloss.GradientStops.Add(new GradientStop(Lift(t.Surface, 34), 0.0));
        surfaceGloss.GradientStops.Add(new GradientStop(Lift(t.Surface, 10), 0.48));
        surfaceGloss.GradientStops.Add(new GradientStop(Lift(t.Panel, 4), 0.50));
        surfaceGloss.GradientStops.Add(new GradientStop(t.Surface, 1.0));
        Resources["Surface"] = surfaceGloss;

        // Luminous Crystal Top-Bevel Rim Border
        var strokeGloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        strokeGloss.GradientStops.Add(new GradientStop(Color.FromArgb(185, 232, 248, 255), 0.0));
        strokeGloss.GradientStops.Add(new GradientStop(t.Stroke, 0.35));
        strokeGloss.GradientStops.Add(new GradientStop(Color.FromArgb(45, t.Accent.R, t.Accent.G, t.Accent.B), 1.0));
        Resources["Stroke"] = strokeGloss;

        Resources["Muted"] = new SolidColorBrush(t.Muted);
        Resources["Accent"] = new SolidColorBrush(t.Accent);
        Resources["AccentWarm"] = new SolidColorBrush(t.AccentWarm);
        Resources["PlayDiscBorderBrush"] = new SolidColorBrush(Color.FromArgb(210, t.BrandStart.R, t.BrandStart.G, t.BrandStart.B));

        var spiceBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.3) };
        spiceBrush.GradientStops.Add(new GradientStop(t.BrandStart, 0.0));
        spiceBrush.GradientStops.Add(new GradientStop(t.BrandMid, 0.52));
        spiceBrush.GradientStops.Add(new GradientStop(t.BrandEnd, 1.0));
        Resources["SpiceBrush"] = spiceBrush;
        Resources["BrandBrush"] = spiceBrush;

        var playBrush = new RadialGradientBrush
        {
            Center = new Point(0.38, 0.28),
            GradientOrigin = new Point(0.38, 0.28),
            RadiusX = 0.78,
            RadiusY = 0.78
        };
        playBrush.GradientStops.Add(new GradientStop(t.PlayStart, 0.0));
        playBrush.GradientStops.Add(new GradientStop(t.PlayMid, 0.58));
        playBrush.GradientStops.Add(new GradientStop(t.PlayEnd, 1.0));
        Resources["PlayDiscBrush"] = playBrush;

        var activeRow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        activeRow.GradientStops.Add(new GradientStop(Color.FromArgb(180, t.Accent.R, t.Accent.G, t.Accent.B), 0.0));
        activeRow.GradientStops.Add(new GradientStop(Color.FromArgb(140, t.Accent.R, t.Accent.G, t.Accent.B), 0.48));
        activeRow.GradientStops.Add(new GradientStop(t.Surface, 0.50));
        activeRow.GradientStops.Add(new GradientStop(Color.FromArgb(155, t.AccentWarm.R, t.AccentWarm.G, t.AccentWarm.B), 1.0));
        Resources["ActiveRowBrush"] = activeRow;

        ThemeSelectorText.Text = $"🌶 Theme: {t.Name} ▾";
        TransportGlowStop.Color = Color.FromArgb(95, t.AccentWarm.R, t.AccentWarm.G, t.AccentWarm.B);
        if (!hasLocalCover)
        {
            AmbientColor.Color = Color.FromArgb(100, t.AccentWarm.R, t.AccentWarm.G, t.AccentWarm.B);
            AmbientLeftColor.Color = Color.FromArgb(85, t.Accent.R, t.Accent.G, t.Accent.B);
        }

        var meterGrad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        meterGrad.GradientStops.Add(new GradientStop(t.MeterTop, 0.0));
        meterGrad.GradientStops.Add(new GradientStop(t.MeterMid, 0.48));
        meterGrad.GradientStops.Add(new GradientStop(t.MeterBottom, 1.0));
        meterGrad.Freeze();

        var peakBrush = new SolidColorBrush(t.PeakCap);
        peakBrush.Freeze();

        foreach (var (fill, peak) in bars)
        {
            fill.Fill = meterGrad;
            peak.Fill = peakBrush;
        }

        UpdateSidebarTabStyles();
        UpdateDspQuickButtons();
        RenderEqualizerSpline();
    }

    private void PopulateCastZoneList(IReadOnlyList<NetworkRenderer> renderers)
    {
        suppressZoneSelectionChange = true;
        var currentActiveId = castEngine.ActiveRenderer?.AvTransportUrl;

        castZoneItems.Clear();
        castZoneItems.Add(new CastZoneItem(null, "💻 This Computer (Local WASAPI DAC)"));
        foreach (var r in renderers)
            castZoneItems.Add(new CastZoneItem(r, r.DisplayLabel));

        NetworkDevicesList.ItemsSource = null;
        NetworkDevicesList.ItemsSource = castZoneItems;

        int selectedIdx = 0;
        if (!string.IsNullOrEmpty(currentActiveId))
        {
            int matchIdx = castZoneItems.FindIndex(z => z.Renderer?.AvTransportUrl == currentActiveId);
            if (matchIdx >= 0) selectedIdx = matchIdx;
        }
        NetworkDevicesList.SelectedIndex = selectedIdx;
        suppressZoneSelectionChange = false;
    }

    private async void ScanNetwork_Click(object sender, RoutedEventArgs e)
    {
        await ScanNetworkDevicesAsync(ManualCastIpBox.Text.Trim());
    }

    private async void AddManualCastIp_Click(object sender, RoutedEventArgs e)
    {
        string ip = ManualCastIpBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(ip)) return;
        await ScanNetworkDevicesAsync(ip);
    }

    private async Task ScanNetworkDevicesAsync(string? manualIp = null)
    {
        ScanNetworkBtn.IsEnabled = false;
        CastStatusText.Text = "Scanning Wi-Fi / LAN for WiiM Ultra & UPnP stereos…";
        try
        {
            var found = await NetworkCastEngine.DiscoverRenderersAsync(manualIp);
            if (closed) return;

            PopulateCastZoneList(found);
            CastStatusText.Text = found.Count == 0
                ? "No network stereos responded yet. Make sure your WiiM Ultra is on the same Wi-Fi/LAN or enter its IP below."
                : $"Found {found.Count} network stereo(s). Click your WiiM Ultra below to stream directly to it!";
        }
        catch
        {
            if (!closed)
                CastStatusText.Text = "Network scan finished. Enter your WiiM Ultra IP below if not listed.";
        }
        finally
        {
            if (!closed) ScanNetworkBtn.IsEnabled = true;
        }
    }

    private async void NetworkDevicesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressZoneSelectionChange || NetworkDevicesList.SelectedItem is not CastZoneItem item) return;

        var previousRenderer = castEngine.ActiveRenderer;
        if (previousRenderer is not null && previousRenderer != item.Renderer)
        {
            _ = castEngine.StopAsync();
        }

        castEngine.ActiveRenderer = item.Renderer;
        UpdateSignalPathUi();

        if (playingEntry is { } entry)
        {
            LoadAndPlay(entry);
        }
        else if (item.Renderer is not null)
        {
            NowPlaying.Text = $"Output ready → {item.Renderer.FriendlyName} ({item.Renderer.HostIp})";
        }
        await Task.CompletedTask;
    }

    private void PopulateDacDevices()
    {
        var devices = AudioEqualizerEngine.GetOutputDevices();
        DacDeviceCombo.ItemsSource = devices;
        DacDeviceCombo.SelectedIndex = 0;
    }

    private void DacDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || DacDeviceCombo.SelectedItem is not AudioDeviceOption opt) return;
        eqEngine.SelectedDeviceId = opt.Id;
        if (isRestoringOutputSettings) return;
        ReopenLocalOutput();
        SaveLibraryStateInBackground();
    }

    private bool isRestoringOutputSettings;

    private void ExclusiveMode_Changed(object sender, RoutedEventArgs e)
    {
        eqEngine.ExclusiveMode = ExclusiveModeCheck.IsChecked == true;
        if (!IsLoaded || isRestoringOutputSettings) return;
        ReopenLocalOutput();
        SaveLibraryStateInBackground();
    }

    /// <summary>Re-opens the current local track on the new output settings, keeping position and pause state.</summary>
    private void ReopenLocalOutput()
    {
        if (usingEqEngine && playingEntry is { IsRemote: false } current)
        {
            TimeSpan resumePos = eqEngine.CurrentTime;
            bool wasPlaying = isPlaying;
            if (eqEngine.TryOpenAndPlay(current.Source))
            {
                eqEngine.CurrentTime = resumePos;
                if (!wasPlaying) eqEngine.Pause();
            }
        }
        UpdateSignalPathUi();
    }

    private void BitPerfect_Changed(object sender, RoutedEventArgs e)
    {
        eqEngine.BitPerfectBypass = BitPerfectCheck.IsChecked == true;
        UpdateSignalPathUi();
    }

    private void ToggleSignalPath_Click(object sender, RoutedEventArgs e)
    {
        UpdateSignalPathUi();
        SignalPathPanel.Visibility = SignalPathPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void SignalBadge_Click(object sender, MouseButtonEventArgs e)
    {
        ToggleSignalPath_Click(sender, e);
    }

    private void UpdateSignalPathUi()
    {
        string codec = playingEntry is null
            ? "FLAC / PCM"
            : playingEntry.IsRemote
                ? "Internet radio · " + NetworkCastEngine.DescribeStreamFormat(playingEntry.Source)
                : playingEntry.Extension.TrimStart('.').ToUpperInvariant();
        int bits = trackDetails?.BitsPerSample ?? 24;
        int rate = trackDetails?.SampleRate ?? 44100;
        int ch = trackDetails?.Channels ?? 2;

        if (playingEntry is { IsRemote: true } stream && castEngine.ActiveRenderer is { } radioTarget && usingNetworkCast)
        {
            SignalQualityBadge.Text = $"Signal Path: Direct Stream → {radioTarget.FriendlyName}";
            SignalSourceText.Text = $"Internet radio · {NetworkCastEngine.DescribeStreamFormat(stream.Source)}";
            SignalDspText.Text = $"None: {radioTarget.FriendlyName} pulls the stream from the station itself (PC EQ/DSP not applied)";
            SignalOutputText.Text = $"📡 {radioTarget.FriendlyName} ({radioTarget.HostIp}) · UPnP/DLNA";
            SignalHeaderText.Text = $"Play On: {radioTarget.FriendlyName} ▾";
            HeroSignalText.Text = $"📡 {radioTarget.FriendlyName}";
            return;
        }

        if (castEngine.ActiveRenderer is { } netRenderer)
        {
            string rateStr = rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "44.1 kHz";
            string bitStr = bits > 0 ? $"{bits}-bit" : "24-bit";
            SignalQualityBadge.Text = $"Signal Path: Lossless Network Cast → {netRenderer.FriendlyName}";
            SignalSourceText.Text = $"{codec} · {bitStr} / {rateStr} · {(ch == 1 ? "Mono" : "Stereo")}";
            SignalDspText.Text = "Bit-Perfect Uncompressed HTTP Stream + DIDL Cover Art";
            SignalOutputText.Text = $"📡 {netRenderer.FriendlyName} ({netRenderer.HostIp}) · UPnP/DLNA";

            SignalHeaderText.Text = $"Play On: {netRenderer.FriendlyName} ▾";
            HeroSignalText.Text = $"📡 {netRenderer.FriendlyName}";
            return;
        }

        var info = eqEngine.GetSignalPath(codec, bits, rate, ch);
        SignalQualityBadge.Text = $"Signal Path: {info.TierName}";
        SignalSourceText.Text = info.SourceStage;
        SignalDspText.Text = info.DspStage;
        SignalOutputText.Text = info.OutputStage;

        bool exclusiveShown = eqEngine.IsExclusiveActive || (eqEngine.ExclusiveMode && !usingEqEngine);
        SignalHeaderText.Text = info.IsBitPerfect
            ? "Play On: This PC (Bit-Perfect) ▾"
            : exclusiveShown
                ? "Play On: This PC (Exclusive) ▾"
                : "Play On: This PC (Shared) ▾";
        HeroSignalText.Text = info.IsBitPerfect
            ? "Bit-Perfect · WASAPI Exclusive"
            : eqEngine.IsExclusiveActive ? "DSP → WASAPI Exclusive" : "DSP → WASAPI Shared";
    }

    private void OpenCdRipper_Click(object sender, RoutedEventArgs e)
    {
        string defaultFolder = scannedFolders.FirstOrDefault() ?? "";
        var ripper = new CdRipperWindow(defaultFolder) { Owner = this };
        ripper.ShowDialog();

        if (ripper.AutoImportEnabled && ripper.RippedFilePaths.Count > 0)
        {
            var existing = allEntries.Where(entry => !entry.IsRemote)
                .Select(entry => entry.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

            int addedCount = 0;
            foreach (var path in ripper.RippedFilePaths)
            {
                if (File.Exists(path) && existing.Add(path))
                {
                    allEntries.Add(new MediaEntry(Path.GetFileName(path), path));
                    addedCount++;
                }
            }

            if (addedCount > 0)
            {
                RebuildGroups();
                RefreshLibrary();
                SaveLibraryStateInBackground();
                SetScanStatus($"Imported {addedCount} bit-perfect CD track(s) into library.");
            }
        }
    }

    private async Task RestoreSavedLibraryAsync()
    {
        var state = await Task.Run(LibraryStore.Load);
        if (closed) return;

        ApplyTheme(state.ThemeIndex);
        Volume.Value = Math.Clamp(state.Volume, 0, 200);
        eqEngine.Volume = (float)(Volume.Value / 100.0);

        eqEngine.TubeWarmthEnabled = state.TubeWarmthEnabled;
        eqEngine.CrossfeedEnabled = state.CrossfeedEnabled;
        eqEngine.AutoLevelEnabled = state.AutoLevelEnabled;
        autoEqEnabled = state.AutoEqEnabled;
        autoCheckUpdates = state.AutoCheckUpdates;
        isRestoringOutputSettings = true; // don't save a half-loaded library while restoring these
        eqEngine.ExclusiveMode = state.ExclusiveMode;
        ExclusiveModeCheck.IsChecked = state.ExclusiveMode;
        if (!string.IsNullOrEmpty(state.OutputDeviceId) &&
            DacDeviceCombo.ItemsSource is IEnumerable<AudioDeviceOption> savedDevices &&
            savedDevices.Any(d => d.Id == state.OutputDeviceId))
        {
            eqEngine.SelectedDeviceId = state.OutputDeviceId;
            DacDeviceCombo.SelectedValue = state.OutputDeviceId;
        }
        isRestoringOutputSettings = false;
        UpdateSignalPathUi();
        TubeWarmthCheck.IsChecked = state.TubeWarmthEnabled;
        CrossfeedCheck.IsChecked = state.CrossfeedEnabled;
        AutoLevelCheck.IsChecked = state.AutoLevelEnabled;
        UpdateDspQuickButtons();

        if (state.IsShuffle)
        {
            isShuffle = true;
            ShuffleGlyph.Stroke = (Brush)FindResource("Accent");
        }

        if (state.CustomEqGains is { Length: 8 })
        {
            Array.Copy(state.CustomEqGains, currentEqGains, 8);
            currentEqPresetIndex = Math.Clamp(state.EqPresetIndex, 0, EqPresets.Length - 1);
            EqPresetLabel.Text = state.EqPresetIndex < 0
                ? "Preset: Custom Curve ▾"
                : $"Preset: {EqPresets[currentEqPresetIndex].Name} ▾";
            ApplyEqToEngine();
            RenderEqualizerSpline();
            UpdateSignalPathUi();
        }

        foreach (var liked in state.LikedTrackPaths)
            likedPaths.Add(liked);

        foreach (var kv in state.PlayCounts)
            playCounts[kv.Key] = kv.Value;

        foreach (var kv in state.ResumePositionsSeconds)
            resumePositions[kv.Key] = kv.Value;

        recentPaths.Clear();
        recentPaths.AddRange(state.RecentPaths.Take(MaxRecentPaths));

        MediaEntry.ArtistAliases.Clear();
        foreach (var kv in state.ArtistAliases)
            MediaEntry.ArtistAliases[kv.Key] = kv.Value;

        tagArtists.Clear();
        foreach (var kv in state.TagArtists)
            tagArtists[kv.Key] = kv.Value;

        foreach (var kv in state.SavedStreams)
        {
            // Nightride FM's old .m4a (AAC) link doesn't play through Media Foundation; use their official MP3 stream.
            string streamUrl = string.Equals(kv.Key, "https://stream.nightride.fm/nightride.m4a", StringComparison.OrdinalIgnoreCase)
                ? "https://stream.nightride.fm/nightride.mp3"
                : kv.Key;
            if (savedStreams.ContainsKey(streamUrl)) continue;
            savedStreams[streamUrl] = kv.Value;
            allEntries.Add(new MediaEntry(kv.Value, streamUrl, isRemote: true));
        }

        foreach (var folder in state.ScannedFolders)
        {
            if (!scannedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                scannedFolders.Add(folder);
        }

        if (state.TrackPaths.Count > 0)
        {
            SetScanStatus("Restoring saved library…");
            var restored = await Task.Run(() =>
                state.TrackPaths
                    .Where(path => MediaEntry.IsValidMediaFile(path, extensions))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(path =>
                    {
                        var entry = new MediaEntry(Path.GetFileName(path), path);
                        if (likedPaths.Contains(path)) entry.IsLiked = true;
                        if (tagArtists.TryGetValue(path, out var tagArtist)) entry.TagArtist = tagArtist;
                        return entry;
                    })
                    .ToList());

            if (closed) return;
            allEntries.AddRange(restored);
            RebuildGroups();
            RefreshLibrary();

            int flac = allEntries.Count(entry => HasFormat(entry, ".flac"));
            int mp3 = allEntries.Count(entry => HasFormat(entry, ".mp3"));
            SetScanStatus($"Library ready - {allEntries.Count:N0} tracks remembered ({flac:N0} FLAC, {mp3:N0} MP3).");

            // Keep a copy of the last library that loaded with songs in it (library.backup.json).
            _ = Task.Run(LibraryStore.BackupCurrent);
        }

        libraryRestored = true;
    }

    // False until RestoreSavedLibraryAsync has put every saved track, stream, like and play count back.
    // Saving earlier would overwrite library.json with a half-empty library (settings restored during
    // startup fire change handlers that save).
    private bool libraryRestored;

    private void SaveLibraryStateInBackground(bool waitForWrite = false)
    {
        if (!libraryRestored) return;
        var state = new SavedLibraryState
        {
            ScannedFolders = scannedFolders.ToList(),
            TrackPaths = allEntries.Where(e => !e.IsRemote).Select(e => e.Source).ToList(),
            LikedTrackPaths = likedPaths.ToList(),
            PlayCounts = new Dictionary<string, int>(playCounts, StringComparer.OrdinalIgnoreCase),
            ResumePositionsSeconds = new Dictionary<string, double>(resumePositions, StringComparer.OrdinalIgnoreCase),
            RecentPaths = recentPaths.ToList(),
            ArtistAliases = new Dictionary<string, string>(MediaEntry.ArtistAliases, StringComparer.OrdinalIgnoreCase),
            TagArtists = new Dictionary<string, string>(tagArtists, StringComparer.OrdinalIgnoreCase),
            SavedStreams = new Dictionary<string, string>(savedStreams, StringComparer.OrdinalIgnoreCase),
            Volume = Volume.Value,
            IsShuffle = isShuffle,
            EqPresetIndex = currentEqPresetIndex,
            CustomEqGains = currentEqGains.ToArray(),
            ThemeIndex = currentThemeIndex,
            TubeWarmthEnabled = eqEngine.TubeWarmthEnabled,
            CrossfeedEnabled = eqEngine.CrossfeedEnabled,
            AutoLevelEnabled = eqEngine.AutoLevelEnabled,
            AutoEqEnabled = autoEqEnabled,
            ExclusiveMode = eqEngine.ExclusiveMode,
            AutoCheckUpdates = autoCheckUpdates,
            OutputDeviceId = eqEngine.SelectedDeviceId ?? ""
        };
        if (waitForWrite)
            LibraryStore.Save(state); // closing / updating: finish writing before the process ends
        else
            _ = LibraryStore.SaveAsync(state);
    }

    private void RebuildGroups()
    {
        allAlbums = allEntries
            .Where(e => !e.IsRemote && !IsVideoEntry(e))
            .GroupBy(
                e => string.IsNullOrWhiteSpace(e.FolderAlbum) ? "Singles & Unsorted" : e.FolderAlbum,
                StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                string artist = first.TagArtist.Length > 0 ? first.DisplayArtist
                    : !string.IsNullOrWhiteSpace(first.FolderArtist) ? MediaEntry.ResolveArtist(first.FolderArtist) : first.DisplayArtist;
                return new AlbumGroup
                {
                    AlbumTitle = g.Key,
                    ArtistName = string.IsNullOrWhiteSpace(artist) ? "Various Artists" : artist,
                    Tracks = g.OrderBy(t => t.TrackSortNumber).ThenBy(t => t.DisplayTitle, StringComparer.OrdinalIgnoreCase).ToList()
                };
            })
            .OrderBy(a => a.AlbumTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        allArtists = allEntries
            .Where(e => !e.IsRemote && !IsVideoEntry(e))
            .GroupBy(
                e => string.IsNullOrWhiteSpace(e.DisplayArtist) ? "Unknown Artist" : e.DisplayArtist,
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new ArtistGroup
            {
                ArtistName = g.Key,
                AlbumCount = g.Select(t => t.FolderAlbum).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                Tracks = g.OrderBy(t => t.FolderAlbum, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(t => t.TrackSortNumber)
                          .ThenBy(t => t.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                          .ToList()
            })
            .OrderBy(a => a.ArtistName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var duplicateTracks = FindDuplicateEntries();

        allPlaylists =
        [
            new PlaylistGroup
            {
                Name = "Up-Next Party Queue",
                Icon = "⚡",
                Tracks = partyQueue.ToList()
            },
            new PlaylistGroup
            {
                Name = "Liked Songs",
                Icon = "♥",
                Tracks = allEntries.Where(e => e.IsLiked).ToList()
            },
            new PlaylistGroup
            {
                Name = "Most Played Heat",
                Icon = "🔥",
                Tracks = allEntries
                    .Where(e => playCounts.TryGetValue(e.Source, out int c) && c > 0)
                    .OrderByDescending(e => playCounts.GetValueOrDefault(e.Source, 0))
                    .Take(50)
                    .ToList()
            },
            new PlaylistGroup
            {
                Name = "Lossless Studio Masters",
                Icon = "💎",
                Tracks = allEntries.Where(e => HasFormat(e, ".flac") || HasFormat(e, ".wav")).ToList()
            },
            new PlaylistGroup
            {
                Name = "Duplicate Songs Finder",
                Icon = "🔍",
                Tracks = duplicateTracks
            }
        ];

        AlbumGridList.ItemsSource = allAlbums;
        ArtistGridList.ItemsSource = allArtists;
        AlbumBrowserSubtitle.Text = allAlbums.Count > 0
            ? $"Showing {allAlbums.Count:N0} albums across {allArtists.Count:N0} artists · Click an album to view tracks or double-click to play"
            : "Add your music folder to browse albums by cover art";
        QueueHomeUpdate();
    }

    private void BuildMeters()
    {
        var litGradient = new LinearGradientBrush(
            Color.FromRgb(255, 68, 72),
            Color.FromRgb(255, 208, 82),
            90);

        var unlitBrush = new SolidColorBrush(Color.FromArgb(42, 80, 95, 110));

        var segments = new DrawingBrush(new GeometryDrawing(Brushes.White, null,
            new RectangleGeometry(new Rect(0, 1, 1, 2.6))))
        {
            Viewport = new Rect(0, 0, 80, 4),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 1, 4),
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            TileMode = TileMode.Tile
        };

        var peakBrush = new SolidColorBrush(Color.FromRgb(122, 245, 218));

        litGradient.Freeze();
        unlitBrush.Freeze();
        segments.Freeze();
        peakBrush.Freeze();

        for (int i = 0; i < peaks.Length; i++)
        {
            var column = new Grid { Margin = new Thickness(1.6, 0, 1.6, 0), ClipToBounds = true };

            var backdrop = new Rectangle
            {
                VerticalAlignment = VerticalAlignment.Stretch,
                Fill = unlitBrush,
                OpacityMask = segments
            };

            var bar = new Rectangle
            {
                Height = 4,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = litGradient,
                OpacityMask = segments
            };

            var peak = new Rectangle
            {
                Height = 2.4,
                RadiusX = 1,
                RadiusY = 1,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = peakBrush,
                Visibility = Visibility.Hidden
            };

            column.Children.Add(backdrop);
            column.Children.Add(bar);
            column.Children.Add(peak);
            bars.Add((bar, peak));
            Bars.Children.Add(column);
        }
    }

    private void BuildEqualizer()
    {
        foreach (var frequency in EqFreqNames)
        {
            EqFreqLabels.Children.Add(new TextBlock
            {
                Text = frequency,
                FontSize = 9,
                Foreground = (Brush)FindResource("Muted"),
                TextAlignment = TextAlignment.Center
            });
        }
        RenderEqualizerSpline();
    }

    private void EqCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderEqualizerSpline();

    private void EqPresetButton_Click(object sender, RoutedEventArgs e)
    {
        currentEqPresetIndex = (currentEqPresetIndex + 1) % EqPresets.Length;
        Array.Copy(EqPresets[currentEqPresetIndex].Gains, currentEqGains, currentEqGains.Length);
        EqPresetLabel.Text = $"Preset: {EqPresets[currentEqPresetIndex].Name} ▾";
        ApplyEqToEngine();
        RenderEqualizerSpline();
        UpdateSignalPathUi();
        SaveLibraryStateInBackground();
    }

    private void EqCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        isDraggingEq = true;
        EqCanvas.CaptureMouse();
        UpdateEqFromMouse(e.GetPosition(EqCanvas));
    }

    private void EqCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!isDraggingEq) return;
        UpdateEqFromMouse(e.GetPosition(EqCanvas));
    }

    private void EqCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!isDraggingEq) return;
        isDraggingEq = false;
        EqCanvas.ReleaseMouseCapture();
        SaveLibraryStateInBackground();
    }

    private void UpdateEqFromMouse(Point pos)
    {
        double width = EqCanvas.ActualWidth;
        double height = EqCanvas.ActualHeight;
        if (width < 20 || height < 20) return;

        int count = currentEqGains.Length;
        int band = Math.Clamp((int)(pos.X / (width / count)), 0, count - 1);
        double midY = height / 2.0;
        double usableHalf = Math.Max(10, midY - 8);
        double gainDb = Math.Clamp((midY - pos.Y) / usableHalf * 10.0, -10.0, 10.0);

        // The dragged point is where the curve should end up, so the user's own part excludes the Auto-EQ offset.
        double shown = Math.Round(gainDb, 1);
        currentEqGains[band] = Math.Round(shown - autoEqOffsets[band], 1);
        currentEqPresetIndex = -1;
        string sign = shown >= 0 ? "+" : "";
        EqPresetLabel.Text = $"{EqFreqNames[band]}Hz: {sign}{shown:0.0}dB ▾";

        ApplyEqToEngine();
        RenderEqualizerSpline();
        UpdateSignalPathUi();
    }

    private void RenderEqualizerSpline()
    {
        if (EqCanvas is null) return;
        double width = EqCanvas.ActualWidth;
        double height = EqCanvas.ActualHeight;
        if (width < 20 || height < 20) return;

        var t = Themes[currentThemeIndex];
        EqCanvas.Children.Clear();
        int count = currentEqGains.Length;
        double stepX = width / count;
        double midY = height / 2.0;

        var gridBrush = new SolidColorBrush(Color.FromArgb(45, 140, 165, 185));
        var zeroLineBrush = new SolidColorBrush(Color.FromArgb(70, 160, 185, 205));
        gridBrush.Freeze();
        zeroLineBrush.Freeze();

        EqCanvas.Children.Add(new Line
        {
            X1 = 0, Y1 = midY, X2 = width, Y2 = midY,
            Stroke = zeroLineBrush, StrokeThickness = 1
        });

        var points = new Point[count];
        for (int i = 0; i < count; i++)
        {
            double x = stepX * (i + 0.5);
            double normalized = Math.Clamp((currentEqGains[i] + autoEqOffsets[i]) / 10.0, -1.0, 1.0);
            double y = midY - normalized * (midY - 8);
            points[i] = new Point(x, y);

            EqCanvas.Children.Add(new Line
            {
                X1 = x, Y1 = 2, X2 = x, Y2 = height - 2,
                Stroke = gridBrush, StrokeThickness = 1
            });
        }

        var strokeFigure = new PathFigure { StartPoint = new Point(0, points[0].Y), IsClosed = false };
        var fillFigure = new PathFigure { StartPoint = new Point(0, height), IsClosed = true };
        fillFigure.Segments.Add(new LineSegment(new Point(0, points[0].Y), true));

        strokeFigure.Segments.Add(new LineSegment(points[0], true));
        fillFigure.Segments.Add(new LineSegment(points[0], true));

        for (int i = 0; i < count - 1; i++)
        {
            var p0 = points[Math.Max(i - 1, 0)];
            var p1 = points[i];
            var p2 = points[i + 1];
            var p3 = points[Math.Min(i + 2, count - 1)];

            var cp1 = new Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0);
            var cp2 = new Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0);

            strokeFigure.Segments.Add(new BezierSegment(cp1, cp2, p2, true));
            fillFigure.Segments.Add(new BezierSegment(cp1, cp2, p2, true));
        }

        strokeFigure.Segments.Add(new LineSegment(new Point(width, points[^1].Y), true));
        fillFigure.Segments.Add(new LineSegment(new Point(width, points[^1].Y), true));
        fillFigure.Segments.Add(new LineSegment(new Point(width, height), true));

        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(105, t.AccentWarm.R, t.AccentWarm.G, t.AccentWarm.B),
            Color.FromArgb(8, t.Ink.R, t.Ink.G, t.Ink.B),
            90);
        fillBrush.Freeze();

        EqCanvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = new PathGeometry([fillFigure]),
            Fill = fillBrush
        });

        EqCanvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = new PathGeometry([strokeFigure]),
            Stroke = new SolidColorBrush(t.BrandStart),
            StrokeThickness = 1.9,
            Effect = new DropShadowEffect
            {
                Color = t.AccentWarm,
                BlurRadius = 8,
                ShadowDepth = 0,
                Opacity = 0.65
            }
        });

        var nodeFill = new SolidColorBrush(Color.FromRgb(255, 245, 235));
        nodeFill.Freeze();
        foreach (var pt in points)
        {
            var dot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = nodeFill,
                Effect = new DropShadowEffect
                {
                    Color = t.AccentWarm,
                    BlurRadius = 7,
                    ShadowDepth = 0,
                    Opacity = 0.9
                }
            };
            Canvas.SetLeft(dot, pt.X - 3.25);
            Canvas.SetTop(dot, pt.Y - 3.25);
            EqCanvas.Children.Add(dot);
        }
    }

    private void StartVisualizer()
    {
        try
        {
            capture = new WasapiLoopbackCapture();
            capture.DataAvailable += (_, e) =>
            {
                try
                {
                    var format = capture.WaveFormat;
                    double sum = 0, low = 0, mid = 0, high = 0;
                    double prev = 0, lowPass = 0;
                    int n = 0;

                    void ProcessSample(double sample)
                    {
                        sum += sample * sample;
                        lowPass = lowPass * 0.88 + sample * 0.12;
                        double diff = sample - prev;
                        double bandMid = sample - lowPass;
                        low += lowPass * lowPass;
                        mid += bandMid * bandMid;
                        high += diff * diff;
                        prev = sample;
                        n++;
                    }

                    if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
                    {
                        int step = Math.Max(4, format.Channels * 4);
                        for (int i = 0; i + 4 <= e.BytesRecorded; i += step)
                            ProcessSample(BitConverter.ToSingle(e.Buffer, i));
                    }
                    else if (format.BitsPerSample == 16)
                    {
                        int step = Math.Max(2, format.Channels * 2);
                        for (int i = 0; i + 2 <= e.BytesRecorded; i += step)
                            ProcessSample(BitConverter.ToInt16(e.Buffer, i) / 32768.0);
                    }

                    if (n > 0 && !meterFromEngine) // engine meter takes over while Capsaicin's own audio engine is playing
                    {
                        loudness = (float)Math.Clamp(Math.Sqrt(sum / n) * 5.2, 0, 1);
                        bandLevels[0] = (float)Math.Clamp(Math.Sqrt(low / n) * 6.5, 0, 1);
                        bandLevels[1] = (float)Math.Clamp(Math.Sqrt(mid / n) * 5.5, 0, 1);
                        bandLevels[2] = (float)Math.Clamp(Math.Sqrt(high / n) * 7.5, 0, 1);
                        bandLevels[3] = loudness;
                    }
                }
                catch { }
            };
            capture.StartRecording();
        }
        catch { loudness = 0; }
    }

    private async void UiTimer_Tick(object? sender, EventArgs e)
    {
        updateCheckTickCounter++;
        if (updateCheckTickCounter % 200 == 0)
            RefreshUpdateButtonBadge();
        if (updateCheckTickCounter % 10 == 0)
            UpdateMediaTransport();

        // 1. Check Sleep Timer
        if (sleepStopAtUtc is { } stopUtc)
        {
            var rem = stopUtc - DateTime.UtcNow;
            if (rem <= TimeSpan.Zero)
            {
                sleepStopAtUtc = null;
                sleepOptionIndex = 0;
                SleepTimerText.Text = "🌙 Sleep: Done";
                if (isPlaying) PlayPause_Click(this, new RoutedEventArgs());
            }
            else
            {
                SleepTimerText.Text = $"🌙 {Math.Ceiling(rem.TotalMinutes):0}m";
            }
        }

        TimeSpan position = TimeSpan.Zero;
        TimeSpan duration = TimeSpan.Zero;

        if (usingNetworkCast && isPlaying)
        {
            castPollCounter++;
            if (castPollCounter % 20 == 0)
            {
                var netPos = await castEngine.GetPositionAsync();
                if (netPos is { } np)
                {
                    castPosition = np.Position;
                    if (np.Duration > TimeSpan.Zero) castDuration = np.Duration;
                }
            }
            position = castPosition;
            duration = castDuration;
            SyncSeekFromPlayback(position, duration);
            Clock.Text = FormatTime(position) + " / " + FormatTime(duration);
        }
        else if (usingEqEngine && eqEngine.IsActive)
        {
            duration = eqEngine.TotalTime;
            position = eqEngine.CurrentTime;
            SyncSeekFromPlayback(position, duration);
            Clock.Text = FormatTime(position) + " / " + FormatTime(duration);
        }
        else if (mediaOpened && VideoSurface.NaturalDuration.HasTimeSpan)
        {
            duration = VideoSurface.NaturalDuration.TimeSpan;
            position = VideoSurface.Position;
            SyncSeekFromPlayback(position, duration);
            Clock.Text = FormatTime(position) + " / " + FormatTime(duration);
        }

        // 2. Enforce A-B Repeat Loop if both points are active
        if (loopPointA is { } ptA && loopPointB is { } ptB && position >= ptB)
        {
            SetPlaybackPosition(ptA);
            position = ptA;
        }

        // 3. Synchronized Lyrics
        if (trackDetails?.TimedLyrics is { Count: > 0 } timed)
        {
            var line = timed.LastOrDefault(line => line.Time <= position)?.Text ?? "";
            if (ActiveLyric.Text != line) ActiveLyric.Text = line;
        }

        // 4. Synchronized .SRT / .VTT Video Subtitles
        if (activeSubtitles.Count > 0)
        {
            string cueText = VideoCinemaEngine.GetActiveSubtitle(activeSubtitles, position, subtitleOffsetSeconds);
            if (!string.IsNullOrEmpty(cueText))
            {
                SubtitleOverlayText.Text = cueText;
                SubtitleBanner.Visibility = Visibility.Visible;
            }
            else
            {
                SubtitleBanner.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            SubtitleBanner.Visibility = Visibility.Collapsed;
        }

        PlayGlyph.Data = isPlaying ? PauseIcon : PlayIcon;
        PlayGlyph.Margin = isPlaying ? new Thickness(0) : new Thickness(2, 0, 0, 0);

        // Local audio engine (incl. WASAPI Exclusive, which loopback capture can't hear): meter it directly.
        meterFromEngine = usingEqEngine && eqEngine.IsActive && !usingNetworkCast;
        if (meterFromEngine)
        {
            var m = eqEngine.MeterLevels;
            loudness = m.Loudness;
            bandLevels[0] = m.Low;
            bandLevels[1] = m.Mid;
            bandLevels[2] = m.High;
            bandLevels[3] = m.Loudness;
        }

        var level = isPlaying ? Math.Max(loudness, usingNetworkCast ? 0.55f : 0.08f) : 0f;
        var now = DateTime.UtcNow;
        double t = now.Ticks / 3_200_000.0;

        for (var i = 0; i < bars.Count; i++)
        {
            double norm = (double)i / (bars.Count - 1);
            double lobe1 = Math.Exp(-Math.Pow((norm - 0.13) / 0.09, 2));
            double lobe2 = Math.Exp(-Math.Pow((norm - 0.37) / 0.10, 2));
            double lobe3 = Math.Exp(-Math.Pow((norm - 0.63) / 0.10, 2));
            double lobe4 = Math.Exp(-Math.Pow((norm - 0.84) / 0.09, 2));
            double envelope = 0.22 + 0.78 * Math.Max(Math.Max(lobe1, lobe2), Math.Max(lobe3, lobe4));

            float bandWeight = i < 9 ? bandLevels[0] : i < 18 ? bandLevels[1] : i < 27 ? bandLevels[2] : bandLevels[3];
            double activeLevel = isPlaying ? (level * 0.65 + bandWeight * 0.35) : 0;

            double ripple = 0.62 + 0.38 * Math.Abs(Math.Sin(i * 0.65 + t) * Math.Cos(i * 0.31 - t * 0.7));
            double height = isPlaying
                ? Math.Clamp(Math.Round(84 * activeLevel * envelope * ripple / 4) * 4, 4, 84)
                : 4;

            bars[i].Fill.Height = height;
            if (height >= peaks[i])
            {
                peaks[i] = height;
                peakUntil[i] = now.AddMilliseconds(480);
            }
            else if (now >= peakUntil[i])
            {
                peaks[i] = Math.Max(height, peaks[i] - 4);
            }

            bars[i].Peak.Visibility = peaks[i] > 8 ? Visibility.Visible : Visibility.Hidden;
            bars[i].Peak.Margin = new Thickness(0, 0, 0, peaks[i] + 2);
        }
    }

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");

    /// <param name="engineAlreadyPlaying">True when gapless playback already rolled the audio engine into this song:
    /// only the on-screen state is updated, the audio is not touched.</param>
    private async void LoadAndPlay(MediaEntry entry, bool engineAlreadyPlaying = false)
    {
        if (djMode) ExitDjMode(); // the normal player and DJ mode never play at once
        // File renamed since it was added (e.g. by a tag editor)? Pick up the new name from its folder.
        if (!entry.IsRemote && !engineAlreadyPlaying && !File.Exists(entry.Source) && RelinkRenamedFiles(entry) is { } renamed)
            entry = renamed;

        if (AlbumBrowserPanel.Visibility == Visibility.Visible)
        {
            CloseAlbumBrowser_Click(this, new RoutedEventArgs());
        }

        playGeneration++;
        preparedNextEntry = null;
        if (!engineAlreadyPlaying)
        {
            SaveCurrentResumePosition();
            VideoSurface.Close();
            eqEngine.StopAndClose();
        }
        ResetPlayback();
        if (!engineAlreadyPlaying && autoEqOffsets.Any(o => o != 0)) SetAutoEqOffsets(null); // previous song's tuning doesn't carry over

        playingEntry = entry;
        currentIndex = IndexOfEntry(entry);
        if (currentIndex >= 0)
        {
            allEntries[currentIndex].IsPlaying = true;
            MediaList.SelectedItem = allEntries[currentIndex];
            MediaList.ScrollIntoView(allEntries[currentIndex]);
        }

        if (!entry.IsRemote)
        {
            playCounts[entry.Source] = playCounts.GetValueOrDefault(entry.Source, 0) + 1;
            RememberRecent(entry);

            // Auto-check for companion .SRT or .VTT subtitle file
            string? companionSub = VideoCinemaEngine.FindCompanionSubtitleFile(entry.Source);
            if (!string.IsNullOrEmpty(companionSub))
                LoadSubtitleFile(companionSub);

            SaveLibraryStateInBackground();
        }

        HeroLikeBtn.Content = entry.IsLiked ? "♥ Liked" : "♡ Like";

        NowPlaying.Text = string.IsNullOrWhiteSpace(entry.DisplayArtist)
            ? entry.DisplayTitle
            : $"{entry.DisplayArtist} — {entry.DisplayTitle}";
        VideoPlaceholder.Text = "Opening " + entry.DisplayTitle + "…";

        if (engineAlreadyPlaying)
        {
            // Gapless hand-over: the audio is already running, just bring the screen up to date.
            usingEqEngine = true;
            mediaOpened = true;
            isPlaying = true;
            Seek.IsEnabled = eqEngine.TotalTime > TimeSpan.Zero;

            int advanceGen = playGeneration;
            if (autoEqEnabled)
            {
                if (autoEqCache.TryGetValue(entry.Source, out var cachedOffsets))
                {
                    SetAutoEqOffsets(cachedOffsets);
                }
                else
                {
                    SetAutoEqOffsets(null);
                    var late = await GetAutoEqOffsetsAsync(entry.Source);
                    if (advanceGen == playGeneration && autoEqEnabled) SetAutoEqOffsets(late);
                }
            }
            else if (autoEqOffsets.Any(o => o != 0))
            {
                SetAutoEqOffsets(null);
            }

            if (advanceGen != playGeneration) return;
            SchedulePrepareNext();
            await PopulateAudioHeroMetadataAsync(entry);
            return;
        }

        bool isRemoteVideo = entry.IsRemote &&
            (entry.Source.Contains("/Videos/", StringComparison.OrdinalIgnoreCase) || IptvClient.IsIptvVideoEntry(entry));
        if (entry.IsRemote && !isRemoteVideo && castEngine.ActiveRenderer is { } radioRenderer)
        {
            // Radio/streams: hand the station URL straight to the WiiM so it tunes in itself.
            int castGen = playGeneration;
            NowPlaying.Text = $"📡 Sending {entry.DisplayTitle} to {radioRenderer.FriendlyName}…";
            string station = entry.DisplayTitle.Replace("🌐", "").Replace("📻", "").Trim();
            bool radioOk = await castEngine.CastStreamUrlAsync(entry.Source, station);
            if (castGen != playGeneration) return;
            if (radioOk)
            {
                usingNetworkCast = true;
                mediaOpened = true;
                isPlaying = true;
                Seek.IsEnabled = false;
                NowPlaying.Text = $"📡 {radioRenderer.FriendlyName}: 📻 {station}";
                UpdateSignalPathUi();
                await PopulateAudioHeroMetadataAsync(entry);
                return;
            }

            CastStatusText.Text = $"{radioRenderer.FriendlyName} didn't accept the stream; playing on this PC instead. {castEngine.LastCastError}";
        }

        if (!entry.IsRemote && castEngine.ActiveRenderer is { } netRenderer)
        {
            usingNetworkCast = true;
            mediaOpened = true;
            isPlaying = true;
            Seek.IsEnabled = true;
            await PopulateAudioHeroMetadataAsync(entry);

            byte[]? rawCover = await Task.Run(() => AlbumArtwork.ReadRawBytes(entry.Source));
            string title = trackDetails?.Title ?? entry.DisplayTitle;
            string artist = trackDetails?.Artist ?? entry.DisplayArtist;
            string album = trackDetails?.Album ?? entry.FolderAlbum;

            bool castOk = await castEngine.CastMediaAsync(entry.Source, title, artist, album, rawCover);
            if (castOk)
            {
                NowPlaying.Text = $"📡 {netRenderer.FriendlyName}: {artist} — {title}";
                return;
            }

            usingNetworkCast = false;
            CastStatusText.Text = $"Could not stream to {netRenderer.FriendlyName}; playing on this PC instead. {castEngine.LastCastError}";
        }

        // Jellyfin videos and IPTV live TV / movies skip the audio engine and go straight to the video surface.
        if (entry.IsRemote && !isRemoteVideo)
        {
            int streamGen = playGeneration;
            NowPlaying.Text = $"📻 Tuning in: {entry.DisplayTitle}…";
            bool streamOk = await Task.Run(() => eqEngine.TryOpenStreamAndPlay(entry.Source));
            if (streamGen != playGeneration) return;
            if (streamOk)
            {
                usingEqEngine = true;
                mediaOpened = true;
                isPlaying = true;
                Seek.IsEnabled = eqEngine.TotalTime > TimeSpan.Zero;
                NowPlaying.Text = $"📻 Now streaming: {entry.DisplayTitle}";
                await PopulateAudioHeroMetadataAsync(entry);
                return;
            }
            lastStreamError = eqEngine.LastStreamError;
        }

        bool tryDspAudio = !entry.IsRemote && !IsVideoEntry(entry);

        // Auto-EQ: listen to the song first so it starts with its own tuning.
        if (tryDspAudio && autoEqEnabled)
        {
            int eqGen = playGeneration;
            NowPlaying.Text = $"🎚 Tuning EQ for {entry.DisplayTitle}…";
            var offsets = await GetAutoEqOffsetsAsync(entry.Source);
            if (eqGen != playGeneration) return;
            SetAutoEqOffsets(offsets);
        }

        if (tryDspAudio && eqEngine.TryOpenAndPlay(entry.Source))
        {
            usingEqEngine = true;
            mediaOpened = true;
            isPlaying = true;
            Seek.IsEnabled = eqEngine.TotalTime > TimeSpan.Zero;

            // Auto-Resume long audio mixes/podcasts where the user left off
            if (resumePositions.TryGetValue(entry.Source, out double savedSec) &&
                savedSec >= 10 && savedSec < eqEngine.TotalTime.TotalSeconds * 0.95)
            {
                eqEngine.CurrentTime = TimeSpan.FromSeconds(savedSec);
            }

            SchedulePrepareNext();
            await PopulateAudioHeroMetadataAsync(entry);
            return;
        }

        if (closed || !ReferenceEquals(playingEntry, entry)) return;
        usingEqEngine = false;
        VideoSurface.Source = new Uri(entry.Source, UriKind.Absolute);
        VideoSurface.Volume = Math.Min(1.0, Volume.Value / 100.0);
        ApplyPlaybackSpeed();
        VideoSurface.Play();
        isPlaying = true;
    }

    private void ResetPlayback()
    {
        isPlaying = false;
        usingEqEngine = false;
        usingNetworkCast = false;
        castPosition = TimeSpan.Zero;
        castDuration = TimeSpan.Zero;
        loopPointA = null;
        loopPointB = null;
        AbLoopBtn.Content = "Loop: A–B";
        AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246));
        activeSubtitles.Clear();
        subtitleOffsetSeconds = 0;
        SubtitleBanner.Visibility = Visibility.Collapsed;
        LoadSubBtn.Content = "Subtitles (.SRT)";
        LoadSubBtn.Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246));
        SubEarlierBtn.Visibility = Visibility.Collapsed;
        SubLaterBtn.Visibility = Visibility.Collapsed;
        loudness = 0;
        mediaOpened = false;
        if (currentIndex >= 0 && currentIndex < allEntries.Count)
            allEntries[currentIndex].IsPlaying = false;
        playingEntry = null;
        trackDetails = null;
        hasLocalCover = false;
        HeroStage.Visibility = Visibility.Collapsed;
        TrackPanel.Visibility = Visibility.Collapsed;
        ToggleDetailsButton.Visibility = Visibility.Collapsed;
        ReleaseChoices.ItemsSource = null;
        ReleaseChoices.Visibility = Visibility.Collapsed;
        UseReleaseButton.Visibility = Visibility.Collapsed;
        MatchStatus.Text = "";
        LinerNotesText.Text = "";
        ActiveLyric.Text = "";
        LosslessVerifyText.Text = "";
        FallbackCoverArt.Visibility = Visibility.Collapsed;
        var t = Themes[currentThemeIndex];
        AmbientColor.Color = Color.FromArgb(100, t.AccentWarm.R, t.AccentWarm.G, t.AccentWarm.B);
        AmbientLeftColor.Color = Color.FromArgb(85, t.Accent.R, t.Accent.G, t.Accent.B);
        AlbumCover.Source = null;
        AlbumCover.Visibility = Visibility.Collapsed;
        Seek.IsEnabled = false;
        isSyncingSeekFromPlayback = true;
        Seek.Value = 0;
        isSyncingSeekFromPlayback = false;
        Clock.Text = "00:00 / 00:00";
        VideoPlaceholderPanel.Visibility = AlbumBrowserPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void VideoSurface_MediaOpened(object sender, RoutedEventArgs e)
    {
        mediaOpened = true;
        Seek.IsEnabled = VideoSurface.NaturalDuration.HasTimeSpan &&
            VideoSurface.NaturalDuration.TimeSpan > TimeSpan.Zero;

        // Auto-Resume movies / long videos where the user left off
        if (playingEntry is { IsRemote: false } cur &&
            VideoSurface.NaturalDuration.HasTimeSpan &&
            resumePositions.TryGetValue(cur.Source, out double savedSec) &&
            savedSec >= 10 && savedSec < VideoSurface.NaturalDuration.TimeSpan.TotalSeconds * 0.95)
        {
            var resumeTs = TimeSpan.FromSeconds(savedSec);
            VideoSurface.Position = resumeTs;
            NowPlaying.Text = $"{cur.DisplayTitle} · Resumed at {FormatTime(resumeTs)}";
        }

        bool isVideo = VideoSurface.NaturalVideoWidth > 0;
        if (isVideo)
        {
            AlbumBrowserPanel.Visibility = Visibility.Collapsed;
            AlbumBrowserToggleText.Text = "Album Covers";
            VideoPlaceholderPanel.Visibility = Visibility.Collapsed;
            HeroStage.Visibility = Visibility.Collapsed;
            return;
        }

        if (playingEntry is { } entry)
        {
            await PopulateAudioHeroMetadataAsync(entry);
        }
    }

    private async Task PopulateAudioHeroMetadataAsync(MediaEntry entry)
    {
        VideoPlaceholderPanel.Visibility = Visibility.Collapsed;
        HeroStage.Visibility = Visibility.Visible;
        FallbackCoverArt.Visibility = Visibility.Visible;
        AlbumCover.Visibility = Visibility.Collapsed;

        string extUpper = entry.IsRemote ? "STREAM" : entry.Extension.TrimStart('.').ToUpperInvariant();
        TrackHeading.Text = !string.IsNullOrWhiteSpace(entry.FolderAlbum)
            ? entry.FolderAlbum.ToUpperInvariant()
            : entry.DisplayTitle.ToUpperInvariant();
        TrackArtistHeading.Text = !string.IsNullOrWhiteSpace(entry.DisplayArtist)
            ? entry.DisplayArtist
            : "Unknown Artist";
        TrackSubHeading.Text = entry.DisplayTitle;
        if (entry.IsRemote && !IsJellyfinEntry(entry))
        {
            // Radio / IPTV radio: station name up top, no "Unknown Artist".
            TrackHeading.Text = StripLeadingGlyph(entry.DisplayTitle).ToUpperInvariant();
            TrackArtistHeading.Text = entry.Group.Length > 0 ? entry.Group : "Internet Radio";
            TrackSubHeading.Text = "Live stream";
        }
        FormatBadge.Text = $"{extUpper} | Stereo";
        LosslessVerifyText.Text = entry.IsRemote ? "🌐 Live Network Audio Stream" : "Inspecting audio spectrum…";
        UpdateSignalPathUi();

        if (entry.IsRemote)
        {
            if (StationArtwork.IsInternetRadio(entry.Source))
                _ = LoadStationArtworkAsync(entry);
            return;
        }

        var local = await Task.Run(() => (
            Details: TrackDetails.Read(entry.Source),
            Cover: AlbumArtwork.Read(entry.Source),
            Authenticity: AudioEqualizerEngine.InspectLosslessAuthenticity(entry.Source, entry.Extension)));
        if (closed || !ReferenceEquals(playingEntry, entry)) return;

        trackDetails = local.Details;
        LosslessVerifyText.Text = local.Authenticity;
        UpdateSignalPathUi();

        string headlineAlbum = !string.IsNullOrWhiteSpace(local.Details.Album)
            ? local.Details.Album
            : (!string.IsNullOrWhiteSpace(entry.FolderAlbum) ? entry.FolderAlbum : local.Details.Title);
        string artistName = !string.IsNullOrWhiteSpace(local.Details.Artist)
            ? local.Details.Artist
            : (!string.IsNullOrWhiteSpace(entry.DisplayArtist) ? entry.DisplayArtist : "Unknown Artist");
        string songTitle = !string.IsNullOrWhiteSpace(local.Details.Title)
            ? local.Details.Title
            : entry.DisplayTitle;

        TrackHeading.Text = headlineAlbum.ToUpperInvariant();
        TrackArtistHeading.Text = artistName;
        TrackSubHeading.Text = songTitle;
        NowPlaying.Text = castEngine.ActiveRenderer is { } net
            ? $"📡 {net.FriendlyName}: {artistName} — {songTitle}"
            : $"{artistName} — {songTitle}";

        var ratePart = local.Details.BitsPerSample > 0 && local.Details.SampleRate > 0
            ? $"{local.Details.BitsPerSample}-bit / {local.Details.SampleRate / 1000d:0.#}kHz"
            : local.Details.SampleRate > 0
                ? $"{local.Details.SampleRate / 1000d:0.#}kHz"
                : "";
        var channelPart = local.Details.Channels == 2 ? "Stereo" : local.Details.Channels == 1 ? "Mono" : "Stereo";

        FormatBadge.Text = string.Join(" | ", new[] { extUpper, ratePart, channelPart }.Where(s => s.Length > 0));

        TrackCredit.Text = string.Join(" · ", new[] { artistName, headlineAlbum }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var linerMeta = new List<string>();
        if (local.Details.Year > 0) linerMeta.Add($"Released {local.Details.Year}");
        if (!string.IsNullOrWhiteSpace(local.Details.Genre)) linerMeta.Add($"Genre: {local.Details.Genre}");
        if (!string.IsNullOrWhiteSpace(ratePart)) linerMeta.Add($"Master: {ratePart}");
        LinerNotesText.Text = string.Join(" · ", linerMeta);

        LyricsText.Text = string.IsNullOrWhiteSpace(local.Details.Lyrics)
            ? "Searching online lyrics database (LRCLIB)…"
            : local.Details.Lyrics;
        LyricsScroll.ScrollToTop();
        ToggleDetailsButton.Visibility = Visibility.Visible;

        FindReleaseButton.IsEnabled = !string.IsNullOrWhiteSpace(headlineAlbum) &&
            !string.IsNullOrWhiteSpace(artistName);

        hasLocalCover = local.Cover is not null;
        if (local.Cover is not null)
        {
            ShowCover(local.Cover);
        }
        else
        {
            // Automatically fetch & cache official 600x600 album art online (handles numbered/year folders like "07. Adore (1998)" or "1993 Thor Arise")
            var onlineCover = await AlbumArtwork.FetchOnlineCoverAsync(artistName, headlineAlbum, songTitle, entry.Source, 600);
            if (!closed && ReferenceEquals(playingEntry, entry) && onlineCover is not null)
            {
                hasLocalCover = true;
                ShowCover(onlineCover);
            }
        }

        if (string.IsNullOrWhiteSpace(local.Details.Lyrics))
        {
            var onlineLyrics = await MusicBrainz.FetchOnlineLyricsAsync(artistName, songTitle, headlineAlbum);
            if (!closed && ReferenceEquals(playingEntry, entry))
            {
                if (onlineLyrics is { } fetched)
                {
                    trackDetails = local.Details with
                    {
                        Lyrics = fetched.PlainLyrics,
                        TimedLyrics = fetched.TimedLyrics
                    };
                    LyricsText.Text = fetched.PlainLyrics;
                }
                else
                {
                    LyricsText.Text = "No embedded lyrics or online LRCLIB match found.";
                }
            }
        }

        if (releaseMatches.TryGetValue((headlineAlbum, artistName), out var match))
        {
            await ApplyReleaseAsync(entry, match);
        }
        else if (!hasLocalCover && artistName != "Unknown Artist")
        {
            try
            {
                var (cleanArt, cleanAlb, _) = AlbumArtwork.CleanMetadataForCoverSearch(artistName, headlineAlbum, songTitle, entry.Source);
                var matches = await MusicBrainz.SearchAsync(
                    string.IsNullOrEmpty(cleanAlb) ? headlineAlbum : cleanAlb,
                    string.IsNullOrEmpty(cleanArt) ? artistName : cleanArt);
                if (!closed && ReferenceEquals(playingEntry, entry) && matches.Count > 0)
                {
                    releaseMatches[(headlineAlbum, artistName)] = matches[0];
                    await ApplyReleaseAsync(entry, matches[0]);
                }
            }
            catch { }
        }
    }

    private void ToggleAlbumBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (AlbumBrowserPanel.Visibility == Visibility.Visible)
        {
            CloseAlbumBrowser_Click(sender, e);
        }
        else
        {
            ShowAlbumGrid(allAlbums, "ALBUM COVER SHOWCASE", showBackToArtists: false);
        }
    }

    private void CloseAlbumBrowser_Click(object sender, RoutedEventArgs e)
    {
        LeaveHome(); // "Now Playing" also leaves the home screen
        AlbumBrowserPanel.Visibility = Visibility.Collapsed;
        AlbumBrowserToggleText.Text = "🖼 Album Covers";
        if (playingEntry is null)
            VideoPlaceholderPanel.Visibility = Visibility.Visible;
    }

    private void AlbumGridList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AlbumGridList.SelectedItem is not AlbumGroup album) return;
        ShowAlbumInSidebar(album);
    }

    // Clicking an album that is already highlighted doesn't raise SelectionChanged, so the left
    // panel stayed on whatever it showed before. Re-apply the album filter on mouse-up in that case.
    private void AlbumGridList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var src = e.OriginalSource as DependencyObject;
        while (src is not null && src is not ListBoxItem)
            src = src is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(src) : LogicalTreeHelper.GetParent(src);
        if (src is not ListBoxItem { DataContext: AlbumGroup album }) return;

        bool alreadyShown = sidebarMode == SidebarMode.Tracks &&
            activePlaylistFilter is null &&
            string.Equals(activeAlbumFilter, album.AlbumTitle, StringComparison.OrdinalIgnoreCase) &&
            MediaList.Items.Count > 0;
        if (!alreadyShown) ShowAlbumInSidebar(album);
    }

    private void ShowAlbumInSidebar(AlbumGroup album)
    {
        activeAlbumFilter = album.AlbumTitle;
        activeArtistFilter = null;
        activePlaylistFilter = null;
        sidebarMode = SidebarMode.Tracks;
        UpdateSidebarTabStyles();
        RefreshLibrary();

        // A leftover search or format filter (FLAC only, Duplicates, ...) can hide the whole album.
        if (MediaList.Items.Count == 0)
        {
            bool changed = false;
            if (!string.IsNullOrEmpty(SearchBox.Text)) { SearchBox.Text = ""; changed = true; }
            if (FormatFilter.SelectedIndex > 0) { FormatFilter.SelectedIndex = 0; changed = true; }
            if (changed) RefreshLibrary();
        }

        if (MediaList.Items.Count > 0)
            MediaList.ScrollIntoView(MediaList.Items[0]);
    }

    private void AlbumGridList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AlbumGridList.SelectedItem is not AlbumGroup album || album.Tracks.Count == 0) return;
        CloseAlbumBrowser_Click(sender, e);
        LoadAndPlay(album.Tracks[0]);
    }

    private void TabTracks_Click(object sender, RoutedEventArgs e)
    {
        sidebarMode = SidebarMode.Tracks;
        CloseAlbumBrowser_Click(sender, e);
        UpdateSidebarTabStyles();
        RefreshLibrary();
    }

    private void TabAlbums_Click(object sender, RoutedEventArgs e)
    {
        sidebarMode = SidebarMode.Albums;
        UpdateSidebarTabStyles();
        ShowAlbumGrid(allAlbums, "ALBUM COVER SHOWCASE", showBackToArtists: false);
        RefreshLibrary();
    }

    private void TabArtists_Click(object sender, RoutedEventArgs e)
    {
        sidebarMode = SidebarMode.Artists;
        activeArtistFilter = null;
        activeAlbumFilter = null;
        activePlaylistFilter = null;
        UpdateSidebarTabStyles();
        ShowArtistGrid();
        RefreshLibrary();
    }

    // ---------- Big right-hand showcase: albums or artists ----------

    private void OpenShowcasePanel()
    {
        AlbumBrowserPanel.Visibility = Visibility.Visible;
        VideoPlaceholderPanel.Visibility = Visibility.Collapsed;
        AlbumBrowserToggleText.Text = "Now Playing";
    }

    private void ShowAlbumGrid(IEnumerable<AlbumGroup> albums, string title, bool showBackToArtists)
    {
        var list = albums.ToList();
        OpenShowcasePanel();
        ArtistGridList.Visibility = Visibility.Collapsed;
        AlbumGridList.Visibility = Visibility.Visible;
        AlbumGridList.ItemsSource = list;
        if (list.Count > 0) AlbumGridList.ScrollIntoView(list[0]);
        AlbumBrowserTitle.Text = title;
        BackToArtistsButton.Visibility = showBackToArtists ? Visibility.Visible : Visibility.Collapsed;
        AlbumBrowserSubtitle.Text = showBackToArtists
            ? $"{list.Count:N0} {(list.Count == 1 ? "album" : "albums")} · Click an album to view tracks or double-click to play"
            : $"Showing {list.Count:N0} albums across {allArtists.Count:N0} artists · Click an album to view tracks or double-click to play";
    }

    private void ShowArtistGrid()
    {
        OpenShowcasePanel();
        AlbumGridList.Visibility = Visibility.Collapsed;
        ArtistGridList.Visibility = Visibility.Visible;
        ArtistGridList.SelectedItem = null;
        AlbumBrowserTitle.Text = "ARTIST SHOWCASE";
        BackToArtistsButton.Visibility = Visibility.Collapsed;
        AlbumBrowserSubtitle.Text = $"{allArtists.Count:N0} artists · Click an artist to see their albums or double-click to play";
        if (ArtistGridList.ItemsSource is null) ArtistGridList.ItemsSource = allArtists;
    }

    private void ShowArtistAlbums(ArtistGroup artist)
    {
        var artistTracks = artist.Tracks.ToHashSet();
        var albums = allAlbums.Where(a => a.Tracks.Any(artistTracks.Contains));
        ShowAlbumGrid(albums, artist.ArtistName.ToUpperInvariant(), showBackToArtists: true);

        // Left panel lists this artist's songs
        activeArtistFilter = artist.ArtistName;
        activeAlbumFilter = null;
        activePlaylistFilter = null;
        sidebarMode = SidebarMode.Tracks;
        UpdateSidebarTabStyles();
        RefreshLibrary();
    }

    private void ArtistGridList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ArtistGridList.SelectedItem is ArtistGroup artist)
            ShowArtistAlbums(artist);
    }

    private void ArtistGridList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ArtistGridList.SelectedItem is not ArtistGroup artist || artist.Tracks.Count == 0) return;
        CloseAlbumBrowser_Click(sender, e);
        LoadAndPlay(artist.Tracks[0]);
    }

    private void BackToArtists_Click(object sender, RoutedEventArgs e)
    {
        sidebarMode = SidebarMode.Artists;
        activeArtistFilter = null;
        UpdateSidebarTabStyles();
        ShowArtistGrid();
        RefreshLibrary();
    }

    private void TabPlaylists_Click(object sender, RoutedEventArgs e)
    {
        sidebarMode = SidebarMode.Playlists;
        CloseAlbumBrowser_Click(sender, e);
        RebuildGroups();
        UpdateSidebarTabStyles();
        RefreshLibrary();
    }

    private void UpdateSidebarTabStyles()
    {
        var activeBrush = (Brush)FindResource("Accent");
        var normalBrush = new SolidColorBrush(Color.FromRgb(220, 232, 242));
        TabTracksBtn.Foreground = sidebarMode == SidebarMode.Tracks ? activeBrush : normalBrush;
        TabAlbumsBtn.Foreground = sidebarMode == SidebarMode.Albums ? activeBrush : normalBrush;
        TabArtistsBtn.Foreground = sidebarMode == SidebarMode.Artists ? activeBrush : normalBrush;
        TabPlaylistsBtn.Foreground = sidebarMode == SidebarMode.Playlists ? activeBrush : normalBrush;

        MediaList.Visibility = sidebarMode == SidebarMode.Tracks ? Visibility.Visible : Visibility.Collapsed;
        GroupList.Visibility = sidebarMode == SidebarMode.Tracks ? Visibility.Collapsed : Visibility.Visible;
        UpdateNavStyles();
    }

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is AlbumGroup album)
        {
            activeAlbumFilter = album.AlbumTitle;
            activeArtistFilter = null;
            activePlaylistFilter = null;
            sidebarMode = SidebarMode.Tracks;
            CloseAlbumBrowser_Click(sender, e);
            UpdateSidebarTabStyles();
            RefreshLibrary();
        }
        else if (GroupList.SelectedItem is ArtistGroup artist)
        {
            ShowArtistAlbums(artist);
        }
        else if (GroupList.SelectedItem is PlaylistGroup playlist)
        {
            activePlaylistFilter = playlist;
            activeAlbumFilter = null;
            activeArtistFilter = null;
            sidebarMode = SidebarMode.Tracks;
            CloseAlbumBrowser_Click(sender, e);
            UpdateSidebarTabStyles();
            RefreshLibrary();
        }
    }

    private void ClearGroupFilter_Click(object sender, RoutedEventArgs e)
    {
        activeAlbumFilter = null;
        activeArtistFilter = null;
        activePlaylistFilter = null;
        RefreshLibrary();
    }

    private void ClearLibrary_Click(object sender, RoutedEventArgs e)
    {
        Stop_Click(sender, e);
        allEntries.Clear();
        scannedFolders.Clear();
        activeAlbumFilter = null;
        activeArtistFilter = null;
        activePlaylistFilter = null;
        RebuildGroups();
        RefreshLibrary();
        SaveLibraryStateInBackground();
        SetScanStatus("Library cleared. Click Add Folder to scan your music drive.");
    }

    private void ToggleDetails_Click(object sender, RoutedEventArgs e)
    {
        TrackPanel.Visibility = TrackPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void AlbumCover_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        AlbumCover.Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
    }

    private string? lastStationSongKey;

    /// <summary>Shows the station logo right away, then (for SomaFM) keeps the hero updated with the
    /// current song and its album cover until the station changes.</summary>
    private async Task LoadStationArtworkAsync(MediaEntry entry)
    {
        lastStationSongKey = null;
        string stationName = entry.DisplayTitle.Replace("🌐", "").Trim();
        var logo = await StationArtwork.FetchStationLogoAsync(entry.Source, stationName);
        if (closed || !ReferenceEquals(playingEntry, entry)) return;
        if (logo is not null) ShowCover(logo);

        string? somaId = StationArtwork.GetSomaFmChannelId(entry.Source);
        if (somaId is null) return;

        while (!closed && ReferenceEquals(playingEntry, entry))
        {
            var song = await StationArtwork.FetchSomaFmNowPlayingAsync(somaId);
            if (closed || !ReferenceEquals(playingEntry, entry)) return;
            if (song is { } np)
            {
                string key = np.Artist + "|" + np.Title;
                if (key != lastStationSongKey)
                {
                    lastStationSongKey = key;
                    TrackHeading.Text = stationName.ToUpperInvariant();
                    TrackArtistHeading.Text = string.IsNullOrWhiteSpace(np.Artist) ? "Internet Radio" : np.Artist;
                    TrackSubHeading.Text = string.IsNullOrWhiteSpace(np.Album) ? np.Title : $"{np.Title} · {np.Album}";
                    NowPlaying.Text = $"📻 {stationName}: {np.Artist} — {np.Title}";

                    var cover = await AlbumArtwork.FetchOnlineCoverAsync(np.Artist, np.Album, np.Title, null, 600);
                    if (closed || !ReferenceEquals(playingEntry, entry)) return;
                    if (cover is not null) ShowCover(cover);
                    else if (logo is not null) ShowCover(logo);
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(20));
        }
    }

    private void ShowCover(BitmapSource cover)
    {
        AlbumCover.Source = cover;
        FallbackCoverArt.Visibility = Visibility.Collapsed;
        AlbumCover.Visibility = Visibility.Visible;
        CoverFrame.Visibility = Visibility.Visible;

        var thumbnail = new TransformedBitmap(cover,
            new ScaleTransform(1d / cover.PixelWidth, 1d / cover.PixelHeight));
        var colorSample = new FormatConvertedBitmap(thumbnail, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        colorSample.CopyPixels(pixel, 4, 0);

        AmbientColor.Color = Color.FromArgb(145,
            (byte)Math.Clamp((int)pixel[2] + 45, 70, 220),
            (byte)Math.Clamp((int)pixel[1] + 25, 50, 175),
            (byte)Math.Clamp((int)pixel[0], 30, 140));
        VideoPlaceholderPanel.Visibility = Visibility.Collapsed;
    }

    private async void FindRelease_Click(object sender, RoutedEventArgs e)
    {
        if (playingEntry is not { } entry || trackDetails is not { } details) return;
        string album = !string.IsNullOrWhiteSpace(details.Album) ? details.Album : entry.FolderAlbum;
        string artist = !string.IsNullOrWhiteSpace(details.AlbumArtist) ? details.AlbumArtist : entry.DisplayArtist;
        if (string.IsNullOrWhiteSpace(album)) return;

        FindReleaseButton.IsEnabled = false;
        ReleaseChoices.Visibility = Visibility.Collapsed;
        UseReleaseButton.Visibility = Visibility.Collapsed;
        MatchStatus.Text = "Looking up album releases…";
        try
        {
            var matches = await MusicBrainz.SearchAsync(album, artist);
            if (closed || !ReferenceEquals(playingEntry, entry)) return;
            ReleaseChoices.ItemsSource = matches;
            ReleaseChoices.SelectedIndex = -1;
            ReleaseChoices.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UseReleaseButton.Visibility = ReleaseChoices.Visibility;
            MatchStatus.Text = matches.Count == 0 ? "No matching albums found." : "Choose your album edition.";
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException
            or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (!closed && ReferenceEquals(playingEntry, entry))
                MatchStatus.Text = "MusicBrainz lookup failed. Try again shortly.";
        }
        finally
        {
            if (!closed && ReferenceEquals(playingEntry, entry)) FindReleaseButton.IsEnabled = true;
        }
    }

    private async void UseRelease_Click(object sender, RoutedEventArgs e)
    {
        if (playingEntry is not { } entry || trackDetails is not { } details ||
            ReleaseChoices.SelectedItem is not ReleaseMatch match) return;

        string album = !string.IsNullOrWhiteSpace(details.Album) ? details.Album : entry.FolderAlbum;
        string artist = !string.IsNullOrWhiteSpace(details.AlbumArtist) ? details.AlbumArtist : entry.DisplayArtist;
        releaseMatches[(album, artist)] = match;
        ReleaseChoices.Visibility = Visibility.Collapsed;
        UseReleaseButton.Visibility = Visibility.Collapsed;
        await ApplyReleaseAsync(entry, match);
    }

    private async Task ApplyReleaseAsync(MediaEntry entry, ReleaseMatch match)
    {
        MatchStatus.Text = "Matched · " + match.Label;
        if (!string.IsNullOrWhiteSpace(match.Year) || !string.IsNullOrWhiteSpace(match.Country))
        {
            LinerNotesText.Text = string.Join(" · ", new[]
            {
                !string.IsNullOrWhiteSpace(match.Year) ? $"Release: {match.Year}" : "",
                !string.IsNullOrWhiteSpace(match.Country) ? $"Country: {match.Country}" : "",
                !string.IsNullOrWhiteSpace(match.Format) ? $"Packaging: {match.Format}" : ""
            }.Where(s => s.Length > 0));
        }

        if (hasLocalCover) return;
        if (releaseCovers.TryGetValue(match.Id, out var cached))
        {
            ShowCover(cached);
            return;
        }
        try
        {
            var bytes = await MusicBrainz.GetCoverAsync(match.Id);
            if (closed || !ReferenceEquals(playingEntry, entry)) return;
            using var stream = bytes is null ? null : new MemoryStream(bytes, writable: false);
            var cover = stream is null ? null : AlbumArtwork.Decode(stream);
            if (cover is not null)
            {
                releaseCovers[match.Id] = cover;
                ShowCover(cover);
            }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
        }
    }

    private void VideoSurface_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (playingEntry is not null && !playingEntry.IsRemote)
            resumePositions.Remove(playingEntry.Source);
        if (isPlaying && allEntries.Count > 0) Next();
    }

    private string lastStreamError = "";

    private void VideoSurface_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        // A late failure from a previously closed MediaElement source must not wipe out
        // audio that the DSP engine / cast target is now playing.
        if (usingEqEngine || usingNetworkCast || eqEngine.IsActive) return;

        bool wasStream = playingEntry?.IsRemote == true;
        bool wasIptvVideo = playingEntry is { } failedEntry && IptvClient.IsIptvVideoEntry(failedEntry);
        bool wasHls = wasIptvVideo && IptvClient.IsHls(playingEntry!.Source);
        string openError = eqEngine.LastOpenError;
        VideoSurface.Close();
        ResetPlayback();
        VideoPlaceholder.Text = wasIptvVideo
            ? "Couldn't open this channel." + (wasHls
                ? "\nIt's an HLS (.m3u8) stream, which Windows' built-in player can't open yet."
                : "\nThe provider may be offline, or Windows' built-in player doesn't support this stream format.")
            : wasStream
            ? "Couldn't tune in to this station." + (string.IsNullOrWhiteSpace(lastStreamError) ? "" : "\n" + lastStreamError)
            : "Windows could not play this file." + (string.IsNullOrWhiteSpace(openError) ? "" : "\n" + openError);
        NowPlaying.Text = currentIndex >= 0 && currentIndex < allEntries.Count
            ? "Playback failed · " + allEntries[currentIndex].DisplayTitle
            : "Playback failed";
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Media files|*.flac;*.mp4;*.mp3;*.wav;*.m4a;*.mkv;*.mov|All files|*.*"
        };
        if (picker.ShowDialog(this) != true) return;

        var entry = allEntries.Find(item =>
            !item.IsRemote && StringComparer.OrdinalIgnoreCase.Equals(item.Source, picker.FileName));
        if (entry is null)
        {
            entry = new MediaEntry(picker.SafeFileName, picker.FileName);
            allEntries.Add(entry);
            RebuildGroups();
            RefreshLibrary();
            SaveLibraryStateInBackground();
        }

        CloseAlbumBrowser_Click(sender, e);
        LoadAndPlay(entry);
    }

    private async void Folder_Click(object sender, RoutedEventArgs e)
    {
        using var picker = new Forms.FolderBrowserDialog
        {
            Description = "Select a folder, mapped drive (like H:), or UNC network share",
            ShowNewFolderButton = false
        };
        if (picker.ShowDialog() != Forms.DialogResult.OK) return;
        await ScanFolderAsync(picker.SelectedPath);
    }

    private async Task ScanFolderAsync(string folder)
    {
        AddFolderButton.IsEnabled = false;
        SetScanStatus($"Scanning {folder}…");
        ScanProgress.Visibility = Visibility.Visible;
        ScanProgress.IsIndeterminate = true;
        try
        {
            var entries = await Task.Run(() =>
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
                };

                return Directory.EnumerateFiles(folder, "*", options)
                    .Where(path => MediaEntry.IsValidMediaFile(path, extensions))
                    .Select(path =>
                    {
                        var item = new MediaEntry(Path.GetFileName(path), path);
                        if (likedPaths.Contains(path)) item.IsLiked = true;
                        return item;
                    })
                    .OrderBy(e => Path.GetDirectoryName(e.Source), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.TrackSortNumber)
                    .ThenBy(e => e.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });
            if (closed) return;

            if (!scannedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                scannedFolders.Add(folder);

            var existing = allEntries.Where(entry => !entry.IsRemote)
                .Select(entry => entry.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = entries.Where(entry => existing.Add(entry.Source)).ToList();
            allEntries.AddRange(added);
            RebuildGroups();
            RefreshLibrary();
            SaveLibraryStateInBackground();

            int flac = added.Count(entry => HasFormat(entry, ".flac"));
            int mp3 = added.Count(entry => HasFormat(entry, ".mp3"));
            int duplicates = entries.Count - added.Count;
            SetScanStatus(entries.Count == 0
                ? "Scan complete - No supported media files found."
                : $"Scan complete - {added.Count:N0} added ({flac:N0} FLAC, {mp3:N0} MP3) - {duplicates:N0} already in library.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            if (!closed) SetScanStatus("Scan failed - " + ex.Message);
        }
        finally
        {
            ScanProgress.IsIndeterminate = false;
            ScanProgress.Visibility = Visibility.Collapsed;
            AddFolderButton.IsEnabled = true;
        }
    }

    private void SetScanStatus(string status)
    {
        ScanStatus.Text = status;
        System.Windows.Automation.Peers.UIElementAutomationPeer
            .FromElement(ScanStatus)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private static bool HasFormat(MediaEntry entry, string extension) =>
        !entry.IsRemote && string.Equals(entry.Extension, extension, StringComparison.OrdinalIgnoreCase);

    private static bool IsVideoEntry(MediaEntry entry) =>
        !entry.IsRemote && videoExtensions.Contains(entry.Extension);

    private static bool IsJellyfinEntry(MediaEntry entry) =>
        entry.IsRemote && entry.Title.StartsWith("☁");

    private List<MediaEntry> FindDuplicateEntries()
    {
        return allEntries
            .Where(e => !e.IsRemote && !string.IsNullOrWhiteSpace(e.DisplayTitle))
            .GroupBy(
                e => $"{e.DisplayArtist.Trim().ToLowerInvariant()}||{e.DisplayTitle.Trim().ToLowerInvariant()}",
                StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.OrderBy(t => t.Extension))
            .ToList();
    }

    private void RefreshLibrary()
    {
        if (MediaList is null) return;
        UpdateNavStyles();

        var search = SearchBox.Text.Trim();
        var filterTag = (FormatFilter.SelectedItem as ComboBoxItem)?.Tag as string;

        if (activePlaylistFilter is not null)
        {
            ActiveFilterBanner.Visibility = Visibility.Visible;
            ActiveFilterText.Text = $"{activePlaylistFilter.Icon} {activePlaylistFilter.Name}";
        }
        else if (!string.IsNullOrEmpty(activeAlbumFilter))
        {
            ActiveFilterBanner.Visibility = Visibility.Visible;
            ActiveFilterText.Text = $"Album: {activeAlbumFilter}";
        }
        else if (!string.IsNullOrEmpty(activeArtistFilter))
        {
            ActiveFilterBanner.Visibility = Visibility.Visible;
            ActiveFilterText.Text = $"Artist: {activeArtistFilter}";
        }
        else
        {
            ActiveFilterBanner.Visibility = Visibility.Collapsed;
        }

        if (sidebarMode == SidebarMode.Albums)
        {
            var visibleAlbums = allAlbums.Where(a =>
                string.IsNullOrEmpty(search) ||
                a.AlbumTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.ArtistName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            GroupList.DisplayMemberPath = nameof(AlbumGroup.SidebarLabel);
            GroupList.ItemsSource = visibleAlbums;
            AlbumGridList.ItemsSource = visibleAlbums;
            LibrarySummary.Text = $"Showing {visibleAlbums.Count:N0} of {allAlbums.Count:N0} albums";
            LibraryFooterCount.Text = $"{visibleAlbums.Count:N0} albums";
            return;
        }

        if (sidebarMode == SidebarMode.Artists)
        {
            var visibleArtists = allArtists.Where(a =>
                string.IsNullOrEmpty(search) ||
                a.ArtistName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            GroupList.DisplayMemberPath = nameof(ArtistGroup.ArtistName);
            GroupList.ItemsSource = visibleArtists;
            ArtistGridList.ItemsSource = visibleArtists;
            LibrarySummary.Text = $"Showing {visibleArtists.Count:N0} of {allArtists.Count:N0} artists";
            LibraryFooterCount.Text = $"{visibleArtists.Count:N0} artists";
            return;
        }

        if (sidebarMode == SidebarMode.Playlists)
        {
            GroupList.DisplayMemberPath = nameof(PlaylistGroup.SidebarLabel);
            GroupList.ItemsSource = allPlaylists;
            LibrarySummary.Text = $"Spice Rack Smart Playlists ({allPlaylists.Count})";
            LibraryFooterCount.Text = $"{likedPaths.Count:N0} liked songs";
            return;
        }

        var duplicateList = FindDuplicateEntries();
        var duplicateSet = filterTag == "duplicates" ? duplicateList.ToHashSet() : null;

        IEnumerable<MediaEntry> sourceTracks = activePlaylistFilter is not null
            ? activePlaylistFilter.Tracks
            : allEntries;

        var visible = sourceTracks.Where(entry =>
        {
            bool formatMatch = filterTag switch
            {
                null => true,
                "video" => IsVideoEntry(entry),
                "duplicates" => duplicateSet is not null && duplicateSet.Contains(entry),
                "jellyfin" => IsJellyfinEntry(entry),
                "iptv" => IptvClient.IsIptvEntry(entry),
                "radio" => IsRadioEntry(entry),
                _ => HasFormat(entry, filterTag)
            };
            if (!formatMatch) return false;

            if (!string.IsNullOrEmpty(activeAlbumFilter))
            {
                string entryAlbum = string.IsNullOrWhiteSpace(entry.FolderAlbum) ? "Singles & Unsorted" : entry.FolderAlbum;
                if (!string.Equals(entryAlbum, activeAlbumFilter, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (!string.IsNullOrEmpty(activeArtistFilter))
            {
                string entryArtist = string.IsNullOrWhiteSpace(entry.DisplayArtist) ? "Unknown Artist" : entry.DisplayArtist;
                if (!string.Equals(entryArtist, activeArtistFilter, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (string.IsNullOrEmpty(search)) return true;
            return entry.LibraryRowText.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   entry.DisplayArtist.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   entry.FolderAlbum.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   entry.Group.Contains(search, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        // ☁ Jellyfin shows a poster grid instead of text rows (MainWindow.Posters.cs).
        ApplyMediaListLayout(filterTag == "jellyfin" && activePlaylistFilter is null);

        var selected = MediaList.SelectedItem;
        MediaList.ItemsSource = visible;
        if (selected is not null && visible.Contains(selected))
            MediaList.SelectedItem = selected;

        AllFormat.Content = $"All ({allEntries.Count:N0})";
        FlacFormat.Content = $"FLAC ({allEntries.Count(entry => HasFormat(entry, ".flac")):N0})";
        Mp3Format.Content = $"MP3 ({allEntries.Count(entry => HasFormat(entry, ".mp3")):N0})";
        Mp4Format.Content = $"MP4 / Video ({allEntries.Count(IsVideoEntry):N0})";
        DuplicatesFormat.Content = $"🔍 Duplicates ({duplicateList.Count:N0})";
        JellyfinFormat.Content = $"☁ Jellyfin ({allEntries.Count(IsJellyfinEntry):N0})";
        IptvFormat.Content = $"📺 Live TV ({allEntries.Count(IptvClient.IsIptvEntry):N0})";
        RadioFormat.Content = $"📻 Radio ({allEntries.Count(IsRadioEntry):N0})";
        LibrarySummary.Text = $"Showing {visible.Count:N0} of {allEntries.Count:N0} items";
        LibraryFooterCount.Text = $"{visible.Count:N0} items";
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => RefreshLibrary();

    private void FormatFilter_Changed(object sender, SelectionChangedEventArgs e) => RefreshLibrary();

    private void MediaList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Resolve the row actually under the mouse (not just SelectedItem) so the clicked song always plays
        MediaEntry? item = null;
        var src = e.OriginalSource as DependencyObject;
        while (src is not null && src is not ListBoxItem)
            src = src is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(src) : LogicalTreeHelper.GetParent(src);
        if (src is ListBoxItem lbi && lbi.DataContext is MediaEntry clicked)
            item = clicked;
        item ??= MediaList.SelectedItem as MediaEntry;
        if (item is null) return;
        if (TryLoadIntoDj(item)) { e.Handled = true; return; } // DJ mode: load onto a deck (MainWindow.Dj.cs)

        e.Handled = true;
        LeaveHome();
        CloseAlbumBrowser_Click(sender, new RoutedEventArgs());
        LoadAndPlay(item);
    }

    private int IndexOfEntry(MediaEntry entry)
    {
        for (int i = 0; i < allEntries.Count; i++)
            if (ReferenceEquals(allEntries[i], entry)) return i;
        return -1;
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        isShuffle = !isShuffle;
        SchedulePrepareNext();
        ShuffleGlyph.Stroke = isShuffle
            ? (Brush)FindResource("Accent")
            : new SolidColorBrush(Color.FromRgb(220, 230, 238));
        SaveLibraryStateInBackground();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (isPlaying)
        {
            SaveCurrentResumePosition();
            if (usingNetworkCast) await castEngine.PauseAsync();
            else if (usingEqEngine) eqEngine.Pause();
            else VideoSurface.Pause();
            isPlaying = false;
        }
        else if (mediaOpened)
        {
            if (usingNetworkCast) await castEngine.ResumeAsync();
            else if (usingEqEngine) eqEngine.Play();
            else VideoSurface.Play();
            isPlaying = true;
        }
        else if (MediaList.SelectedItem is MediaEntry selected)
        {
            LoadAndPlay(selected);
        }
        else if (allEntries.Count > 0)
        {
            LoadAndPlay(allEntries[Math.Max(currentIndex, 0)]);
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentResumePosition();
        SaveLibraryStateInBackground();
        if (usingNetworkCast) await castEngine.StopAsync();
        VideoSurface.Close();
        eqEngine.StopAndClose();
        ResetPlayback();
        VideoPlaceholder.Text = "Playback stopped";
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (allEntries.Count == 0) return;
        if (isShuffle && allEntries.Count > 1)
        {
            LoadAndPlay(allEntries[rng.Next(allEntries.Count)]);
            return;
        }
        LoadAndPlay(allEntries[(Math.Max(0, currentIndex) - 1 + allEntries.Count) % allEntries.Count]);
    }

    private void Next_Click(object sender, RoutedEventArgs e) => Next();

    private void Next()
    {
        // Use the song already lined up for gapless playback (keeps shuffle consistent), else pick one now.
        var entry = preparedNextEntry ?? ChooseNextEntry();
        preparedNextEntry = null;
        if (entry is null) return;

        ConsumeQueueHead(entry);
        LoadAndPlay(entry);
    }

    private MediaEntry? ChooseNextEntry()
    {
        if (partyQueue.Count > 0) return partyQueue[0];
        if (allEntries.Count == 0) return null;
        if (isShuffle && allEntries.Count > 1) return allEntries[rng.Next(allEntries.Count)];
        return allEntries[(currentIndex + 1) % allEntries.Count];
    }

    private void ConsumeQueueHead(MediaEntry entry)
    {
        if (partyQueue.Count == 0 || !ReferenceEquals(partyQueue[0], entry)) return;
        partyQueue.RemoveAt(0);
        RebuildGroups();
        if (sidebarMode == SidebarMode.Playlists || activePlaylistFilter?.Name == "Up-Next Party Queue")
            RefreshLibrary();
    }

    // ---------- Gapless playback ----------

    private MediaEntry? preparedNextEntry;

    /// <summary>Lines up the next song inside the audio engine so the current one flows straight into it.</summary>
    private async void SchedulePrepareNext()
    {
        preparedNextEntry = null;
        eqEngine.ClearPreparedNext();
        if (!usingEqEngine || playingEntry is not { IsRemote: false } current || IsVideoEntry(current)) return;
        if (castEngine.ActiveRenderer is not null) return;

        var next = ChooseNextEntry();
        if (next is null || next.IsRemote || IsVideoEntry(next)) return;

        int gen = playGeneration;
        bool ok = await Task.Run(() => eqEngine.PrepareNext(next.Source));
        if (!ok || gen != playGeneration || closed) return;

        preparedNextEntry = next;
        if (autoEqEnabled) _ = GetAutoEqOffsetsAsync(next.Source); // warm the cache so the tuning is ready at the switch
    }

    private void OnGaplessAdvanced(string path, int gen)
    {
        eqEngine.DisposeRetired();
        if (gen != playGeneration || closed) return;

        var entry = preparedNextEntry is { } p && string.Equals(p.Source, path, StringComparison.OrdinalIgnoreCase)
            ? p
            : allEntries.Find(e => !e.IsRemote && string.Equals(e.Source, path, StringComparison.OrdinalIgnoreCase));
        preparedNextEntry = null;
        if (entry is null) return;

        if (playingEntry is { IsRemote: false } finished) resumePositions.Remove(finished.Source);
        ConsumeQueueHead(entry);
        LoadAndPlay(entry, engineAlreadyPlaying: true);
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int pct = (int)Math.Round(e.NewValue);
        if (VolumeLabel is not null)
        {
            if (pct == 0)
            {
                VolumeLabel.Text = "Muted 🔇";
                VolumeLabel.Foreground = new SolidColorBrush(Color.FromRgb(240, 110, 100));
            }
            else if (pct > 100)
            {
                VolumeLabel.Text = $"Boost {pct}% 🔥";
                VolumeLabel.Foreground = (Brush)FindResource("AccentWarm");
            }
            else
            {
                VolumeLabel.Text = $"Vol {pct}%";
                VolumeLabel.Foreground = new SolidColorBrush(Color.FromRgb(184, 199, 212));
            }
        }

        float vol = (float)(e.NewValue / 100.0);
        eqEngine.Volume = vol;
        if (VideoSurface != null) VideoSurface.Volume = Math.Min(1.0, vol);
        if (usingNetworkCast) _ = castEngine.SetVolumeAsync(Math.Min(100, pct));
        if (IsLoaded) UpdateSignalPathUi(); // bit-perfect depends on volume being exactly 100%
    }

    // Seek bar: uses the Slider's built-in click-to-point (IsMoveToPointEnabled) and thumb dragging,
    // the same way the working Volume slider does. Timer updates are flagged so they never trigger a seek.
    private bool isSyncingSeekFromPlayback;
    private DateTime suppressSeekSyncUntilUtc = DateTime.MinValue;

    private void Seek_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
    {
        isSeekDragging = true;
    }

    private void Seek_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        isSeekDragging = false;
        ApplySeek();
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (isSyncingSeekFromPlayback || isSeekDragging) return;
        ApplySeek();
    }

    private void Seek_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
            ApplySeek();
    }

    private void ApplySeek()
    {
        TimeSpan dur = GetCurrentPlaybackDuration();
        if (dur > TimeSpan.Zero && Seek.Maximum > 0)
        {
            var target = TimeSpan.FromSeconds(dur.TotalSeconds * Seek.Value / Seek.Maximum);
            SetPlaybackPosition(target);
            // Give the audio engine / MediaElement a moment so the bar doesn't snap back to the old position.
            suppressSeekSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(700);
        }
    }

    private void SyncSeekFromPlayback(TimeSpan position, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return;
        if (!Seek.IsEnabled) Seek.IsEnabled = true; // never leave a seekable track with a dead bar
        if (isSeekDragging || DateTime.UtcNow < suppressSeekSyncUntilUtc) return;
        isSyncingSeekFromPlayback = true;
        try
        {
            Seek.Value = Math.Clamp(position.TotalSeconds / duration.TotalSeconds * Seek.Maximum, 0, Seek.Maximum);
        }
        finally
        {
            isSyncingSeekFromPlayback = false;
        }
    }

    private async void Jellyfin_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new JellyfinDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            NowPlaying.Text = "Connecting to Jellyfin…";
            SetScanStatus($"Connecting to Jellyfin server at {dialog.Url}…");
            var items = await new JellyfinClient().GetLibraryAsync(dialog.Url, dialog.Token, dialog.Username, dialog.UserPassword);
            if (closed) return;
            int added = 0;
            var fresh = new List<MediaEntry>();
            foreach (var item in items)
            {
                if (!allEntries.Any(x => x.Source == item.Source))
                {
                    fresh.Add(item);
                    added++;
                }
            }
            allEntries.InsertRange(0, fresh);
            activeAlbumFilter = null;
            activeArtistFilter = null;
            activePlaylistFilter = null;
            sidebarMode = SidebarMode.Tracks;
            UpdateSidebarTabStyles();
            FormatFilter.SelectedItem = JellyfinFormat;
            RebuildGroups();
            RefreshLibrary();
            NowPlaying.Text = $"☁ Loaded {items.Count} Jellyfin items ({added} new) — shown in the left list under ☁ Jellyfin.";
            SetScanStatus($"Connected to Jellyfin ({dialog.Url}) — {items.Count} media items available.");
            if (items.Count == 0)
                MessageBox.Show(this, "Connected to Jellyfin, but the server returned no audio/video items for this account.", "Connect Jellyfin", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            if (closed) return;
            MessageBox.Show(this, "Jellyfin connection failed: " + ex.Message, "Connect Jellyfin", MessageBoxButton.OK, MessageBoxImage.Warning);
            NowPlaying.Text = "Jellyfin disconnected";
        }
    }
}

