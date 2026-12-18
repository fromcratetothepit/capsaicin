using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Capsaicin;

/// <summary>
/// DJ mode: two decks, crossfader, 3-band EQ, waveforms, and automatic beatmatched transitions.
/// Auto Mix picks the transition style from how far apart the tempos are:
///   blend (within ~8%, half / double time counts): beat-locked, bass swap halfway, crossfade over N bars;
///   echo  (big tempo gap): the old song echoes out as the new one comes in on the beat;
///   cut   (AI's choice): a hard switch on the bar.
/// Auto DJ keeps going by itself (AI set first, then songs picked by tempo). The AI only plans; this class mixes.
/// </summary>
public partial class DjPanel : UserControl
{
    private enum MixStyle { Blend, Echo, Cut }

    private sealed class Transition
    {
        public required DjDeck From { get; init; }
        public required DjDeck To { get; init; }
        public required MixStyle Style { get; init; }
        public required double LengthBeats { get; init; }
        public double StartBeat = double.NaN;     // From-deck beat position when To actually started
        public DateTime StartTime;
        public float CrossFrom;
        public float CrossTo;
    }

    private readonly DjEngine engine = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(33) }; // never ahead of clicks
    private readonly Random rng = new();
    private readonly HashSet<string> played = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<DjPlannedTrack> aiQueue = new();
    private readonly Dictionary<DjDeck, DjPlannedTrack?> plannedFor = new();
    private DjDeck? live;
    private Transition? transition;
    private bool autoDj;
    private bool loadingNext;
    private bool updatingUi;
    private bool active;
    private CancellationTokenSource? pickCts;
    private DjAiSettings aiSettings = DjAiSettings.Load();

    /// <summary>The library to pick songs from (set by MainWindow).</summary>
    public Func<IReadOnlyList<MediaEntry>>? LibraryProvider { get; set; }
    /// <summary>Output device id (the one picked in Capsaicin's DAC list), or null for the Windows default.</summary>
    public Func<string?>? DeviceIdProvider { get; set; }
    public event Action? ExitRequested;

    private static readonly HashSet<string> DeckExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".flac", ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".wma", ".aiff", ".aif" };

    public DjPanel()
    {
        InitializeComponent();
        WaveA.Deck = engine.A;
        WaveB.Deck = engine.B;
        WaveA.SeekRequested += t => engine.Seek(engine.A, t);
        WaveB.SeekRequested += t => engine.Seek(engine.B, t);
        plannedFor[engine.A] = null;
        plannedFor[engine.B] = null;
        timer.Tick += (_, _) => Tick();
        SizeChanged += Layout_SizeChanged;
        HintBox.Visibility = aiSettings.HintDismissed ? Visibility.Collapsed : Visibility.Visible;
        SetTarget(engine.A);
        Loaded += (_, _) => ApplyThemeBrushes();
    }

    // ======================== Lifecycle ========================

    public void Activate()
    {
        if (active) return;
        active = true;
        try
        {
            engine.Start(DeviceIdProvider?.Invoke());
            DeviceText.Text = "Playing through " + engine.DeviceName + " · DJ mode changes tempo, so it's never bit-perfect";
        }
        catch (Exception ex)
        {
            DeviceText.Text = "Audio output failed: " + ex.Message;
        }
        ApplyThemeBrushes();
        timer.Start();
        if (engine.A.Track == null && engine.B.Track == null) SetTarget(engine.A);
        UpdateDeckUi(engine.A);
        UpdateDeckUi(engine.B);
    }

    public void Deactivate()
    {
        if (!active) return;
        active = false;
        timer.Stop();
        pickCts?.Cancel();
        autoDj = false;
        transition = null;
        aiQueue.Clear();
        engine.Dispose();
        live = null;
        AutoDjButton.Content = "🎲 Auto DJ: Off";
    }

    private void ApplyThemeBrushes()
    {
        if (TryFindResource("Accent") is Brush accent) { WaveA.WaveBrush = accent; WaveB.WaveBrush = accent; }
        if (TryFindResource("AccentWarm") is Brush warm) { WaveA.BassBrush = warm; WaveB.BassBrush = warm; }
    }

    private void Layout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double w = ActualWidth;
        bool wide = w >= 1500;   // ultrawide / big monitors: Deck A | mixer | Deck B, like real DJ gear
        bool narrow = w < 760;   // small laptops: everything stacked

        MixerCol.Width = new GridLength(wide ? 460 : 0);
        GapCol1.Width = new GridLength(narrow ? 0 : 10);
        GapCol2.Width = new GridLength(wide ? 10 : 0);

        if (wide)
        {
            Place(DeckCardA, row: 0, col: 0, span: 1);
            Place(MixerCard, row: 0, col: 2, span: 1);
            Place(DeckCardB, row: 0, col: 4, span: 1);
            MixerCard.Margin = new Thickness(0);
        }
        else if (narrow)
        {
            Place(DeckCardA, row: 0, col: 0, span: 5);
            Place(DeckCardB, row: 1, col: 0, span: 5);
            Place(MixerCard, row: 2, col: 0, span: 5);
            MixerCard.Margin = new Thickness(0, 8, 0, 0);
        }
        else
        {
            Place(DeckCardA, row: 0, col: 0, span: 1);
            Place(DeckCardB, row: 0, col: 4, span: 1);
            Place(MixerCard, row: 1, col: 0, span: 5);
            MixerCard.Margin = new Thickness(0, 8, 0, 0);
        }
        DeckCardB.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        VibeBox.Width = wide ? 400 : w > 1100 ? 360 : 240;
    }

    private static void Place(UIElement element, int row, int col, int span)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, col);
        Grid.SetColumnSpan(element, span);
    }

    // ======================== Which deck loads next ========================

    public const string DragFormat = "CapsaicinMediaEntry";
    private DjDeck? loadTarget;

    private void SetTarget(DjDeck deck)
    {
        loadTarget = deck;
        TargetBadgeA.Visibility = deck == engine.A ? Visibility.Visible : Visibility.Collapsed;
        TargetBadgeB.Visibility = deck == engine.B ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Click a deck card to make it the one double-clicked songs load onto.</summary>
    private void DeckCard_Click(object sender, MouseButtonEventArgs e)
    {
        var deck = DeckOf(sender);
        if (deck == live && deck.IsPlaying && engine.Other(deck).IsPlaying == false && transition == null)
        {
            SetStatus($"Deck {deck.Name} is on air, so new songs go to Deck {engine.Other(deck).Name}.");
            return;
        }
        SetTarget(deck);
        SetStatus($"Double-clicked songs now load onto Deck {deck.Name}.");
    }

    private void Deck_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Deck_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is not MediaEntry entry) return;
        e.Handled = true;
        LoadToDeck(entry, DeckOf(sender) == engine.B);
    }

    // ======================== Loading ========================

    /// <summary>Double-click in the library: load onto an empty deck, or the one that isn't on air.</summary>
    public void LoadSmart(MediaEntry entry)
    {
        DjDeck target;
        if (loadTarget != null && !(loadTarget.IsPlaying && loadTarget == live)) target = loadTarget;
        else if (engine.A.Track == null) target = engine.A;
        else if (engine.B.Track == null) target = engine.B;
        else if (live != null && !engine.Other(live).IsPlaying) target = engine.Other(live);
        else if (!engine.A.IsPlaying) target = engine.A;
        else if (!engine.B.IsPlaying) target = engine.B;
        else
        {
            SetStatus("Both decks are playing. Pause one (or let the mix finish) before loading another song.");
            return;
        }
        _ = LoadAsync(target, entry, null);
    }

    public void LoadToDeck(MediaEntry entry, bool deckB)
    {
        var deck = deckB ? engine.B : engine.A;
        if (deck.IsPlaying && deck == live && transition == null)
        {
            SetStatus($"Deck {deck.Name} is on air. Load onto Deck {engine.Other(deck).Name}, or pause it first.");
            return;
        }
        _ = LoadAsync(deck, entry, null);
    }

    public static bool CanLoad(MediaEntry entry) =>
        !entry.IsRemote && DeckExtensions.Contains(entry.Extension) && File.Exists(entry.Source);

    private async Task<bool> LoadAsync(DjDeck deck, MediaEntry entry, DjPlannedTrack? plan)
    {
        if (!CanLoad(entry))
        {
            SetStatus($"\"{entry.DisplayTitle}\" can't go on a deck: DJ mode plays local music files (not video, radio or streams).");
            return false;
        }
        if (transition != null && (transition.From == deck || transition.To == deck))
        {
            SetStatus("Wait for the current mix to finish.");
            return false;
        }

        SetDeckLoading(deck, entry);
        try
        {
            var track = await Task.Run(() => DjAnalyzer.Load(entry));
            if (!active) return false;
            engine.Load(deck, track);
            plannedFor[deck] = plan;
            var otherDeck = engine.Other(deck);
            SetTarget(otherDeck.IsPlaying ? deck : otherDeck); // next double-click fills the deck that isn't on air
            played.Add(entry.Source);
            ResetDeckControls(deck);
            UpdateDeckUi(deck);
            _ = LoadCoverAsync(deck, entry);
            var other = engine.Other(deck);
            if (other.Track != null && other.Info is { Bpm: > 0 } && track.Info.Bpm > 0)
                SetStatus(DescribePair(other, deck));
            else
                SetStatus($"Deck {deck.Name}: {track.Info.Bpm:0.0} BPM. Load a song on the other deck, or press ▶ Play.");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't load \"{entry.DisplayTitle}\": {ex.Message}");
            UpdateDeckUi(deck);
            return false;
        }
    }

    private async Task LoadCoverAsync(DjDeck deck, MediaEntry entry)
    {
        var image = deck == engine.A ? CoverA : CoverB;
        image.Source = null;
        try
        {
            var bytes = await Task.Run(() => AlbumArtwork.ReadRawBytes(entry.Source));
            if (bytes == null || deck.Track?.Entry != entry) return;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.DecodePixelWidth = 120;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            image.Source = bmp;
        }
        catch { }
    }

    // ======================== Deck buttons ========================

    private DjDeck DeckOf(object sender) => (sender as FrameworkElement)?.Tag as string == "B" ? engine.B : engine.A;

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        var deck = DeckOf(sender);
        if (deck.Track == null) { SetStatus($"Deck {deck.Name} is empty. Double-click a song in your library."); return; }
        if (deck.IsPlaying || deck.IsArmed)
        {
            engine.Pause(deck);
            if (transition != null && (transition.From == deck || transition.To == deck)) EndTransition(cancelled: true);
        }
        else
        {
            bool otherPlaying = engine.Other(deck).IsPlaying;
            if (!otherPlaying)
            {
                // Nothing else on air: make sure this deck is audible.
                engine.SetCrossfader(deck == engine.A ? 0 : 1);
                SetCrossfaderSlider();
            }
            engine.Play(deck);
            if (live == null || !live.IsPlaying || !otherPlaying) SetLive(deck);
        }
        UpdateDeckUi(deck);
    }

    private void Cue_Click(object sender, RoutedEventArgs e)
    {
        var deck = DeckOf(sender);
        engine.Cue(deck);
        if (transition != null && (transition.From == deck || transition.To == deck)) EndTransition(cancelled: true);
        UpdateDeckUi(deck);
    }

    private void SetCue_RightClick(object sender, MouseButtonEventArgs e)
    {
        var deck = DeckOf(sender);
        engine.SetCueHere(deck);
        SetStatus($"Deck {deck.Name}: cue point set at {Format(deck.PositionSec)}.");
        e.Handled = true;
    }

    private void Sync_Click(object sender, RoutedEventArgs e)
    {
        var deck = DeckOf(sender);
        var other = engine.Other(deck);
        if (deck.Info is not { Bpm: > 0 } || other.Info is not { Bpm: > 0 })
        {
            SetStatus("Load a song on both decks to sync them.");
            return;
        }
        engine.Sync(deck);
        SetTempoSlider(deck);
        SetStatus($"Deck {deck.Name} synced to {other.EffectiveBpm:0.0} BPM.");
    }

    private async void PickNext_Click(object sender, RoutedEventArgs e)
    {
        var deck = DeckOf(sender);
        if (deck.IsPlaying && deck == live) { SetStatus($"Deck {deck.Name} is on air; pick next for the other deck."); return; }
        var entry = await PickNextAsync(engine.Other(deck));
        if (entry != null) await LoadAsync(deck, entry, null);
    }

    private void Tempo_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingUi || !IsLoaded) return;
        var deck = DeckOf(sender);
        engine.SetSpeed(deck, 1 + e.NewValue / 100);
        UpdateSliderTexts(deck);
    }

    private void Eq_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingUi || !IsLoaded) return;
        var deck = DeckOf(sender);
        bool b = deck == engine.B;
        engine.SetEq(deck, (float)(b ? LowB : LowA).Value, (float)(b ? MidB : MidA).Value, (float)(b ? HiB : HiA).Value);
        UpdateSliderTexts(deck);
    }

    private void Fader_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingUi || !IsLoaded) return;
        var deck = DeckOf(sender);
        engine.SetFader(deck, (float)e.NewValue);
        UpdateSliderTexts(deck);
    }

    private void Crossfader_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingUi || !IsLoaded) return;
        engine.SetCrossfader((float)e.NewValue);
    }

    private void ResetSlider_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider s) s.Value = s == VolA || s == VolB ? 1 : 0;
    }

    private void CenterCrossfader_DoubleClick(object sender, MouseButtonEventArgs e) => Crossfader.Value = 0.5;

    // ======================== Auto Mix / Auto DJ / AI ========================

    private void AutoMix_Click(object sender, RoutedEventArgs e)
    {
        if (transition != null) { SetStatus("A mix is already in progress."); return; }
        var from = live is { IsPlaying: true } ? live : engine.A.IsPlaying ? engine.A : engine.B.IsPlaying ? engine.B : null;
        if (from == null)
        {
            var any = engine.A.Track != null ? engine.A : engine.B.Track != null ? engine.B : null;
            if (any == null) { SetStatus("Load a song first: double-click one in your library."); return; }
            StartFresh(any);
            SetStatus($"Deck {any.Name} is on air. Load a song on the other deck, then press ⚡ Auto Mix again.");
            return;
        }
        var to = engine.Other(from);
        if (to.Track == null) { SetStatus($"Load a song onto Deck {to.Name} first (double-click one, or 🎲 Pick next)."); return; }
        BeginTransition(from, to, plannedFor[to]);
    }

    private async void AutoDj_Click(object sender, RoutedEventArgs e)
    {
        autoDj = !autoDj;
        AutoDjButton.Content = autoDj ? "🎲 Auto DJ: On" : "🎲 Auto DJ: Off";
        if (!autoDj)
        {
            SetStatus("Auto DJ off. The current song keeps playing.");
            return;
        }
        SetStatus("Auto DJ on: Capsaicin will pick songs and mix them by itself.");
        await EnsureSomethingPlayingAsync();
    }

    private async void AiDj_Click(object sender, RoutedEventArgs e)
    {
        if (!aiSettings.IsConfigured)
        {
            if (!ShowAiSettings()) return;
        }

        var library = LocalTracks();
        if (library.Count < 4) { SetStatus("Add some music to your library first; the AI picks from your own songs."); return; }

        // Up to 150 songs: ones with a known BPM, liked songs, then a random mix of the rest.
        var known = new HashSet<string>(DjTrackCache.All().Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var candidates = library.Where(t => known.Contains(t.Source)).OrderBy(_ => rng.Next()).Take(70)
            .Concat(library.Where(t => t.IsLiked).OrderBy(_ => rng.Next()).Take(30))
            .Concat(library.OrderBy(_ => rng.Next()).Take(150))
            .Where(t => !played.Contains(t.Source))
            .Distinct()
            .Take(150)
            .ToList();

        AiDjButton.IsEnabled = false;
        SetStatus($"✨ Asking {DjAiSettings.ProviderName(aiSettings.Provider)} to plan a set from {candidates.Count} of your songs…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(100));
            var nowPlaying = live?.Track?.Entry;
            var (set, vibe) = await DjAiPlanner.PlanSetAsync(aiSettings, candidates, nowPlaying, VibeBox.Text, 10, cts.Token);
            if (!active) return;
            aiQueue.Clear();
            foreach (var t in set) aiQueue.Enqueue(t);
            SetStatus("✨ " + (string.IsNullOrWhiteSpace(vibe) ? "AI set ready." : vibe) + " Auto DJ is on.");
            autoDj = true;
            AutoDjButton.Content = "🎲 Auto DJ: On";
            UpdateQueueText();

            // If the free deck already holds a song, swap it for the AI's first pick.
            var free = live is { IsPlaying: true } ? engine.Other(live) : null;
            if (free != null && transition == null && !free.IsPlaying && aiQueue.Count > 0)
            {
                var first = aiQueue.Dequeue();
                await LoadAsync(free, first.Entry, first);
                UpdateQueueText();
            }
            await EnsureSomethingPlayingAsync();
        }
        catch (Exception ex)
        {
            SetStatus("AI DJ: " + ex.Message);
        }
        finally
        {
            AiDjButton.IsEnabled = true;
        }
    }

    private async Task EnsureSomethingPlayingAsync()
    {
        if (live is { IsPlaying: true } || engine.A.IsPlaying || engine.B.IsPlaying)
        {
            await PrepareNextAsync();
            return;
        }
        var deck = engine.A.Track != null ? engine.A : engine.B.Track != null ? engine.B : null;
        if (deck == null)
        {
            var next = NextFromQueue();
            var entry = next?.Entry ?? await PickNextAsync(null);
            if (entry == null) { SetStatus("No songs to play. Add music to your library first."); return; }
            if (!await LoadAsync(engine.A, entry, next)) return;
            deck = engine.A;
        }
        StartFresh(deck);
        await PrepareNextAsync();
    }

    private void StartFresh(DjDeck deck)
    {
        engine.SetCrossfader(deck == engine.A ? 0 : 1);
        SetCrossfaderSlider();
        engine.Play(deck);
        SetLive(deck);
        UpdateDeckUi(deck);
    }

    /// <summary>Auto DJ: make sure the deck that isn't on air holds the next song.</summary>
    private async Task PrepareNextAsync()
    {
        if (!autoDj || loadingNext || live == null) return;
        var free = engine.Other(live);
        if (free.IsPlaying || free.IsArmed || transition != null) return;
        if (free.Track != null && !IsUsed(free)) return; // already holds a fresh song

        loadingNext = true;
        try
        {
            var plan = NextFromQueue();
            var entry = plan?.Entry ?? await PickNextAsync(live);
            if (entry != null && active) await LoadAsync(free, entry, plan);
            UpdateQueueText();
        }
        finally
        {
            loadingNext = false;
        }
    }

    private DjPlannedTrack? NextFromQueue()
    {
        while (aiQueue.Count > 0)
        {
            var t = aiQueue.Dequeue();
            if (CanLoad(t.Entry)) return t;
        }
        return null;
    }

    /// <summary>
    /// A song that mixes well with <paramref name="reference"/>: close in tempo (half / double time counts).
    /// Uses BPMs already worked out, else analyses a few random songs from the library.
    /// </summary>
    private async Task<MediaEntry?> PickNextAsync(DjDeck? reference)
    {
        var library = LocalTracks().Where(t => !played.Contains(t.Source)).ToList();
        if (library.Count == 0) library = LocalTracks().ToList();
        if (library.Count == 0) return null;
        double target = reference?.EffectiveBpm ?? 0;
        if (target <= 0) return library[rng.Next(library.Count)];

        var bySource = library.GroupBy(t => t.Source, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var known = DjTrackCache.All()
            .Where(i => bySource.ContainsKey(i.Path) && i.Bpm > 0)
            .Select(i => (Entry: bySource[i.Path], Stretch: DjEngine.SyncSpeed(i, target).Stretch))
            .Where(x => x.Stretch <= 0.06)
            .OrderBy(x => x.Stretch)
            .Take(8)
            .ToList();
        if (known.Count >= 3) return known[rng.Next(known.Count)].Entry;

        pickCts?.Cancel();
        pickCts = new CancellationTokenSource();
        var token = pickCts.Token;
        SetStatus($"🎲 Looking for a song near {target:0} BPM…");
        var sample = library.OrderBy(_ => rng.Next()).Take(6).ToList();
        try
        {
            var scored = await Task.Run(() =>
            {
                var list = new List<(MediaEntry Entry, double Stretch)>();
                foreach (var e in sample)
                {
                    token.ThrowIfCancellationRequested();
                    var info = DjAnalyzer.AnalyzeOnly(e, token);
                    if (info is { Bpm: > 0 }) list.Add((e, DjEngine.SyncSpeed(info, target).Stretch));
                }
                return list;
            }, token);
            known.AddRange(scored);
            var best = known.OrderBy(x => x.Stretch).FirstOrDefault();
            return best.Entry ?? sample.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private List<MediaEntry> LocalTracks() =>
        (LibraryProvider?.Invoke() ?? Array.Empty<MediaEntry>())
            .Where(e => !e.IsRemote && DeckExtensions.Contains(e.Extension))
            .ToList();

    // ======================== Transitions ========================

    private void BeginTransition(DjDeck from, DjDeck to, DjPlannedTrack? plan)
    {
        if (from.Info is not { } fromInfo || to.Info is not { } toInfo) return;
        double stretch = fromInfo.Bpm > 0 && toInfo.Bpm > 0 ? DjEngine.SyncSpeed(toInfo, from.EffectiveBpm).Stretch : 1;

        MixStyle style = stretch <= 0.08 ? MixStyle.Blend : MixStyle.Echo;
        if (plan != null)
        {
            if (plan.Transition == "cut") style = MixStyle.Cut;
            else if (plan.Transition == "echo") style = MixStyle.Echo;
            else if (plan.Transition == "blend" && stretch <= 0.08) style = MixStyle.Blend; // AI asked for a blend; only if tempos allow
        }
        int bars = plan?.Bars ?? (style == MixStyle.Blend ? 16 : 2);
        if (style == MixStyle.Blend) bars = Math.Max(8, bars);

        var t = new Transition
        {
            From = from,
            To = to,
            Style = style,
            LengthBeats = bars * 4,
            CrossFrom = from == engine.A ? 0 : 1,
            CrossTo = to == engine.A ? 0 : 1
        };
        transition = t;

        engine.SetCrossfader(t.CrossFrom);
        SetCrossfaderSlider();
        engine.SetFader(to, 1);
        engine.SetEq(to, style == MixStyle.Blend ? -26 : 0, 0, 0); // blend: incoming bass cut until the swap
        ResetDeckControls(to, keepEq: true);

        double startSec = style == MixStyle.Blend ? to.CueSec : DropPoint(toInfo, to.CueSec);
        bool matchTempo = stretch <= 0.12;
        engine.StartInSync(to, from, startSec, onBar: style != MixStyle.Echo, matchTempo: matchTempo);
        SetTempoSlider(to);

        string name = to.Track?.Entry.DisplayTitle ?? "";
        SetStatus(style switch
        {
            MixStyle.Blend => $"⚡ Blending into \"{name}\" over {bars} bars: beats locked, bass swap halfway.",
            MixStyle.Echo => $"⚡ Big tempo gap ({fromInfo.Bpm * from.Speed:0} → {toInfo.Bpm:0} BPM): echoing out into \"{name}\".",
            _ => $"⚡ Cutting into \"{name}\" on the next bar."
        });
    }

    /// <summary>Where the energy kicks in (end of the intro), snapped to a bar, if it comes early enough.</summary>
    private static double DropPoint(DjTrackInfo info, double cue)
    {
        if (info.Bpm <= 0 || info.IntroEndSec <= cue || info.IntroEndSec > 45) return cue;
        double bar = info.BeatSec * 4;
        double bars = Math.Round((info.IntroEndSec - info.FirstBeatSec) / bar);
        return Math.Max(cue, info.FirstBeatSec + bars * bar);
    }

    private void RunTransition()
    {
        var t = transition;
        if (t == null) return;

        if (double.IsNaN(t.StartBeat))
        {
            if (t.To.IsArmed) return;          // waiting for the beat / bar
            if (!t.To.IsPlaying) { EndTransition(cancelled: true); return; }
            t.StartBeat = t.From.BeatPosition;
            t.StartTime = DateTime.UtcNow;
            SetLive(t.To);
            if (t.Style == MixStyle.Cut)
            {
                engine.SetCrossfader(t.CrossTo);
                engine.Pause(t.From);
                SetCrossfaderSlider();
                EndTransition(cancelled: false);
                return;
            }
            if (t.Style == MixStyle.Echo)
                engine.SetEcho(t.From, on: true, delayBeats: 0.75, feedback: 0.55f);
        }

        if (t.Style == MixStyle.Echo)
        {
            double beatSec = t.To.Info is { Bpm: > 0 } ti ? ti.BeatSec / t.To.Speed : 0.5;
            double beats = (DateTime.UtcNow - t.StartTime).TotalSeconds / beatSec;
            float x = (float)Math.Clamp(beats / 1.0, 0, 1); // swing the crossfader over one beat; the echo rings on
            engine.SetCrossfader(t.CrossFrom + (t.CrossTo - t.CrossFrom) * x);
            SetCrossfaderSlider();
            if (beats >= 1 && t.From.IsPlaying) engine.Pause(t.From);
            if (beats >= 8) EndTransition(cancelled: false);
            return;
        }

        // Blend
        double p = t.From.IsPlaying ? (t.From.BeatPosition - t.StartBeat) / t.LengthBeats : 1;
        p = Math.Clamp(p, 0, 1);
        double s = p * p * (3 - 2 * p); // smoothstep
        engine.SetCrossfader((float)(t.CrossFrom + (t.CrossTo - t.CrossFrom) * s));
        SetCrossfaderSlider();

        // Bass swap between 45% and 55%: outgoing bass down, incoming bass up.
        double swap = Math.Clamp((p - 0.45) / 0.10, 0, 1);
        engine.SetEq(t.To, (float)(-26 + 26 * swap), t.To.EqMidDb, t.To.EqHighDb);
        engine.SetEq(t.From, (float)(-26 * swap), t.From.EqMidDb, t.From.EqHighDb);
        SyncEqSliders(t.To);
        SyncEqSliders(t.From);

        if (p >= 1)
        {
            engine.Pause(t.From);
            EndTransition(cancelled: false);
        }
    }

    private void EndTransition(bool cancelled)
    {
        var t = transition;
        transition = null;
        if (t == null) return;
        engine.SetEcho(t.From, on: false);
        engine.SetEq(t.From, 0, 0, 0);
        if (!cancelled)
        {
            engine.SetEq(t.To, 0, t.To.EqMidDb, t.To.EqHighDb);
            engine.SetCrossfader(t.CrossTo);
            SetLive(t.To);
            SetStatus($"Now playing \"{t.To.Track?.Entry.DisplayTitle}\" on Deck {t.To.Name}." + (autoDj ? " Auto DJ is lining up the next song." : ""));
        }
        ResetDeckControls(t.From);
        SyncEqSliders(t.To);
        SetCrossfaderSlider();
        UpdateDeckUi(t.From);
        UpdateDeckUi(t.To);
        if (autoDj) _ = PrepareNextAsync();
    }

    /// <summary>When Auto DJ should start mixing out of the live song.</summary>
    private double MixOutSec(DjDeck from, DjDeck to)
    {
        var fi = from.Info!;
        var plan = plannedFor[to];
        double stretch = to.Info is { Bpm: > 0 } ti && fi.Bpm > 0 ? DjEngine.SyncSpeed(ti, from.EffectiveBpm).Stretch : 1;
        bool blend = stretch <= 0.08 && plan?.Transition is null or "blend";
        int bars = plan?.Bars ?? 16;
        if (!blend) return Math.Max(fi.IntroEndSec + 20, Math.Min(fi.OutroStartSec, from.DurationSec - 12));

        double lengthSec = Math.Max(8, bars) * 4 * fi.BeatSec / Math.Max(0.5, from.Speed);
        double latest = from.DurationSec - lengthSec - 3;
        return Math.Max(Math.Min(fi.OutroStartSec, latest), Math.Min(30, from.DurationSec * 0.5));
    }

    // ======================== Timer ========================

    private void Tick()
    {
        if (!active) return;
        WaveA.RefreshIfMoved();
        WaveB.RefreshIfMoved();

        RunTransition();

        // Ease the live deck back toward its own tempo after a mix (0.3% per second, too slow to notice).
        if (transition == null && live is { IsPlaying: true } && Math.Abs(live.Speed - 1) > 0.0005 && !engine.Other(live).IsPlaying)
        {
            double step = Math.Sign(1 - live.Speed) * Math.Min(0.0001, Math.Abs(1 - live.Speed));
            engine.SetSpeed(live, live.Speed + step);
            SetTempoSlider(live);
        }

        foreach (var deck in new[] { engine.A, engine.B })
        {
            if (deck.Ended && transition == null)
            {
                deck.Ended = false;
                if (deck == live && autoDj)
                {
                    var other = engine.Other(deck);
                    if (other.Track != null && !other.IsPlaying) StartFresh(other);
                }
                UpdateDeckUi(deck);
            }
            UpdateDeckInfo(deck);
        }

        if (autoDj && transition == null && live is { IsPlaying: true } && live.Info != null)
        {
            var next = engine.Other(live);
            if (next.Track != null && !next.IsPlaying && !next.IsArmed && !IsUsed(next))
            {
                if (live.PositionSec >= MixOutSec(live, next)) BeginTransition(live, next, plannedFor[next]);
            }
            else if (next.Track == null || IsUsed(next))
            {
                _ = PrepareNextAsync();
            }
        }
    }

    // ======================== UI helpers ========================

    /// <summary>True when the song on this deck has already been on air (so Auto DJ should load a new one).</summary>
    private bool IsUsed(DjDeck deck) => deck.Track != null && played.Contains("§used:" + deck.Track.Entry.Source);

    private void SetLive(DjDeck deck)
    {
        live = deck;
        if (deck.Track != null) played.Add("§used:" + deck.Track.Entry.Source);
        if (loadTarget == deck) SetTarget(engine.Other(deck));
        OnAirA.Text = deck == engine.A ? "DECK A · ON AIR" : "DECK A";
        OnAirB.Text = deck == engine.B ? "DECK B · ON AIR" : "DECK B";
        if (TryFindResource("AccentWarm") is Brush warm && TryFindResource("Stroke") is Brush stroke)
        {
            DeckCardA.BorderBrush = deck == engine.A ? warm : stroke;
            DeckCardB.BorderBrush = deck == engine.B ? warm : stroke;
        }
    }

    private void SetDeckLoading(DjDeck deck, MediaEntry entry)
    {
        (deck == engine.A ? TitleA : TitleB).Text = entry.DisplayTitle;
        (deck == engine.A ? ArtistA : ArtistB).Text = entry.DisplayArtist;
        (deck == engine.A ? InfoA : InfoB).Text = "Analysing beats…";
    }

    private void UpdateDeckUi(DjDeck deck)
    {
        bool b = deck == engine.B;
        var track = deck.Track;
        (b ? TitleB : TitleA).Text = track?.Entry.DisplayTitle ?? "Empty";
        (b ? ArtistB : ArtistA).Text = track?.Entry.DisplayArtist ?? "";
        if (track == null) (b ? CoverB : CoverA).Source = null;
        UpdateDeckInfo(deck);
    }

    private void UpdateDeckInfo(DjDeck deck)
    {
        bool b = deck == engine.B;
        (b ? PlayB : PlayA).Content = deck.IsArmed ? "⏳ Waiting for beat" : deck.IsPlaying ? "⏸ Pause" : "▶ Play";
        if (deck.Track == null) { (b ? InfoB : InfoA).Text = ""; return; }
        var info = deck.Track.Info;
        string bpm = info.Bpm > 0
            ? Math.Abs(deck.Speed - 1) > 0.0005 ? $"{info.Bpm:0.0}→{deck.EffectiveBpm:0.0} BPM" : $"{info.Bpm:0.0} BPM"
            : "BPM ?";
        double remaining = Math.Max(0, deck.DurationSec - deck.PositionSec) / Math.Max(0.1, deck.Speed);
        (b ? InfoB : InfoA).Text = $"{bpm} · {Format(deck.PositionSec)} · -{Format(remaining)}";
    }

    private void ResetDeckControls(DjDeck deck, bool keepEq = false)
    {
        if (!keepEq) engine.SetEq(deck, 0, 0, 0);
        SyncEqSliders(deck);
        SetTempoSlider(deck);
        updatingUi = true;
        (deck == engine.B ? VolB : VolA).Value = deck.Fader;
        updatingUi = false;
        UpdateSliderTexts(deck);
    }

    private void SyncEqSliders(DjDeck deck)
    {
        bool b = deck == engine.B;
        updatingUi = true;
        (b ? LowB : LowA).Value = deck.EqLowDb;
        (b ? MidB : MidA).Value = deck.EqMidDb;
        (b ? HiB : HiA).Value = deck.EqHighDb;
        updatingUi = false;
        UpdateSliderTexts(deck);
    }

    private void SetTempoSlider(DjDeck deck)
    {
        updatingUi = true;
        (deck == engine.B ? TempoB : TempoA).Value = Math.Clamp((deck.Speed - 1) * 100, -16, 16);
        updatingUi = false;
        UpdateSliderTexts(deck);
    }

    private void SetCrossfaderSlider()
    {
        updatingUi = true;
        Crossfader.Value = engine.Crossfader;
        updatingUi = false;
    }

    private void UpdateSliderTexts(DjDeck deck)
    {
        bool b = deck == engine.B;
        (b ? TempoTextB : TempoTextA).Text = $"{(deck.Speed - 1) * 100:+0.0;-0.0;0.0}%";
        (b ? LowTextB : LowTextA).Text = DbText(deck.EqLowDb);
        (b ? MidTextB : MidTextA).Text = DbText(deck.EqMidDb);
        (b ? HiTextB : HiTextA).Text = DbText(deck.EqHighDb);
        (b ? VolTextB : VolTextA).Text = $"{deck.Fader * 100:0}%";
    }

    private void UpdateQueueText()
    {
        if (aiQueue.Count == 0) { QueueText.Text = ""; return; }
        QueueText.Text = "✨ AI set, up next: " + string.Join("  ·  ", aiQueue.Take(5).Select(t => $"{t.Entry.DisplayArtist} - {t.Entry.DisplayTitle}"))
                         + (aiQueue.Count > 5 ? $"  (+{aiQueue.Count - 5} more)" : "");
    }

    private string DescribePair(DjDeck on, DjDeck incoming)
    {
        var a = on.Info!;
        var b = incoming.Info!;
        var (_, stretch, multiplier) = DjEngine.SyncSpeed(b, on.EffectiveBpm > 0 ? on.EffectiveBpm : a.Bpm);
        string half = multiplier switch { 2 => " (double time)", 0.5 => " (half time)", _ => "" };
        return stretch <= 0.08
            ? $"{a.Bpm:0} and {b.Bpm:0} BPM{half} are {stretch * 100:0.#}% apart: ⚡ Auto Mix will do a smooth beatmatched blend."
            : $"{a.Bpm:0} and {b.Bpm:0} BPM are {stretch * 100:0}% apart, too far to blend nicely: ⚡ Auto Mix will echo out instead.";
    }

    private void SetStatus(string text) => StatusText.Text = text;

    private static string DbText(float db) => db <= -25.5f ? "kill" : $"{db:+0;-0;0} dB";

    private static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ======================== Header ========================

    private void Exit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    private void DismissHint_Click(object sender, RoutedEventArgs e)
    {
        HintBox.Visibility = Visibility.Collapsed;
        aiSettings.HintDismissed = true;
        aiSettings.Save(null);
    }

    private void AiSettings_Click(object sender, RoutedEventArgs e) => ShowAiSettings();

    private bool ShowAiSettings()
    {
        var dialog = new DjAiSettingsWindow(aiSettings) { Owner = Window.GetWindow(this) };
        bool ok = dialog.ShowDialog() == true;
        aiSettings = DjAiSettings.Load();
        return ok && aiSettings.IsConfigured;
    }
}
