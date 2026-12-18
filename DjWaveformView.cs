using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Capsaicin;

/// <summary>
/// Scrolling DJ waveform: the deck's audio around the play head (centre line), with beat ticks and brighter bar lines,
/// tinted by bass. A thin overview of the whole track sits underneath; click it to jump there.
/// Time runs in output seconds, so two synced decks show their beats at the same spacing.
/// </summary>
public sealed class DjWaveformView : FrameworkElement
{
    private const double SecondsVisible = 12;
    private const double OverviewHeight = 14;

    public DjDeck? Deck { get; set; }
    public Brush WaveBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0x5C, 0xE1, 0xC6));
    public Brush BassBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x35));
    public string EmptyText { get; set; } = "Load a song";

    private double lastPos = double.NaN, lastSpeed, lastWidth;
    private DjLoadedTrack? lastTrack;
    private StreamGeometry? overviewCache;
    private DjLoadedTrack? overviewTrack;
    private double overviewWidth, overviewHeightKey;

    /// <summary>Redraw only when something changed (paused decks cost nothing).</summary>
    public void RefreshIfMoved()
    {
        var deck = Deck;
        double pos = deck?.PositionSec ?? -1;
        double speed = deck?.Speed ?? 1;
        if (pos == lastPos && speed == lastSpeed && ActualWidth == lastWidth && deck?.Track == lastTrack) return;
        // (Height changes trigger a normal WPF re-render by themselves.)
        lastPos = pos;
        lastSpeed = speed;
        lastWidth = ActualWidth;
        lastTrack = deck?.Track;
        InvalidateVisual();
    }

    /// <summary>Raised with a time in seconds when the overview strip is clicked.</summary>
    public event Action<double>? SeekRequested;

    private static readonly Brush Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x0B, 0x11, 0x17));
    private static readonly Pen BeatPen = new(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly Pen BarPen = new(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 1.2);
    private static readonly Pen PlayheadPen = new(Brushes.White, 2);
    private static readonly Brush OutroBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x6B, 0x35));
    private static readonly Brush OverviewBack = new SolidColorBrush(Color.FromArgb(0xFF, 0x14, 0x1E, 0x27));

    static DjWaveformView()
    {
        Background.Freeze(); BeatPen.Freeze(); BarPen.Freeze(); PlayheadPen.Freeze(); OutroBrush.Freeze(); OverviewBack.Freeze();
    }

    public DjWaveformView()
    {
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var track = Deck?.Track;
        if (track == null || ActualWidth <= 0) return;
        var p = e.GetPosition(this);
        if (p.Y < ActualHeight - OverviewHeight - 4) return; // only the overview strip seeks
        SeekRequested?.Invoke(Math.Clamp(p.X / ActualWidth, 0, 1) * Deck!.DurationSec);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;
        dc.DrawRoundedRectangle(Background, null, new Rect(0, 0, w, h), 6, 6);

        var deck = Deck;
        var track = deck?.Track;
        double waveH = h - OverviewHeight - 4;
        double mid = waveH / 2;

        if (deck == null || track == null)
        {
            var ft = new FormattedText(EmptyText, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 12, Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
            return;
        }

        var info = track.Info;
        double pos = deck.PositionSec;
        double speed = Math.Max(0.1, deck.Speed);
        double pxPerSec = w / SecondsVisible; // output seconds
        double srcPerPx = speed / pxPerSec;

        // Waveform: bass part in the warm colour, the rest in the accent colour.
        var full = new StreamGeometry();
        var low = new StreamGeometry();
        using (var g = full.Open())
        using (var gl = low.Open())
        {
            int stepPx = w > 1800 ? 3 : 2; // fewer lines on very wide screens
            for (int x = 0; x < (int)w; x += stepPx)
            {
                double t = pos + (x - w / 2) * srcPerPx;
                if (t < 0 || t >= deck.DurationSec) continue;
                int bin = (int)(t * DjAnalyzer.PeaksPerSecond);
                if (bin < 0 || bin >= track.Peaks.Length) continue;
                double a = track.Peaks[bin] / 255.0 * mid * 0.95;
                double b = Math.Min(a, track.BassPeaks[bin] / 255.0 * mid * 0.95);
                g.BeginFigure(new Point(x, mid - a), false, false);
                g.LineTo(new Point(x, mid + a), true, false);
                gl.BeginFigure(new Point(x, mid - b), false, false);
                gl.LineTo(new Point(x, mid + b), true, false);
            }
        }
        full.Freeze();
        low.Freeze();
        dc.DrawGeometry(null, new Pen(WaveBrush, 1.6), full);
        dc.DrawGeometry(null, new Pen(BassBrush, 1.6), low);

        // Beat grid
        if (info.Bpm > 0)
        {
            double beat = info.BeatSec;
            double tLeft = pos - w / 2 * srcPerPx;
            long k0 = (long)Math.Floor((tLeft - info.FirstBeatSec) / beat);
            for (long k = k0; ; k++)
            {
                double t = info.FirstBeatSec + k * beat;
                double x = w / 2 + (t - pos) / srcPerPx;
                if (x > w) break;
                if (x < 0) continue;
                bool bar = ((k % 4) + 4) % 4 == 0;
                dc.DrawLine(bar ? BarPen : BeatPen, new Point(x, bar ? 0 : waveH * 0.15), new Point(x, bar ? waveH : waveH * 0.85));
            }
        }

        dc.DrawLine(PlayheadPen, new Point(w / 2, 0), new Point(w / 2, waveH));

        // Overview of the whole track, with the outro (mix-out zone) shaded.
        double oy = h - OverviewHeight;
        dc.DrawRoundedRectangle(OverviewBack, null, new Rect(0, oy, w, OverviewHeight), 3, 3);
        if (deck.DurationSec > 0)
        {
            double outroX = info.OutroStartSec / deck.DurationSec * w;
            dc.DrawRectangle(OutroBrush, null, new Rect(outroX, oy, Math.Max(0, w - outroX), OverviewHeight));
            if (overviewCache == null || overviewTrack != track || overviewWidth != w || overviewHeightKey != h)
            {
                // The whole-track overview only changes with the track or the width: build it once.
                int step = Math.Max(1, track.Peaks.Length / Math.Max(1, (int)w));
                var built = new StreamGeometry();
                using (var g = built.Open())
                {
                    for (int x = 0; x < (int)w; x += 2)
                    {
                        int start = (int)((double)x / w * track.Peaks.Length);
                        int max = 0;
                        for (int i = start; i < Math.Min(track.Peaks.Length, start + step); i++) max = Math.Max(max, track.Peaks[i]);
                        double a = max / 255.0 * (OverviewHeight / 2 - 1);
                        g.BeginFigure(new Point(x, oy + OverviewHeight / 2 - a), false, false);
                        g.LineTo(new Point(x, oy + OverviewHeight / 2 + a), true, false);
                    }
                }
                built.Freeze();
                overviewCache = built;
                overviewTrack = track;
                overviewWidth = w;
                overviewHeightKey = h;
            }
            var ov = overviewCache;
            dc.DrawGeometry(null, new Pen(WaveBrush, 1), ov);
            double px = pos / deck.DurationSec * w;
            dc.DrawLine(PlayheadPen, new Point(px, oy), new Point(px, h));
        }
    }
}
