using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Capsaicin;

/// <summary>One DJ deck: a decoded track, its play head, tempo, channel fader, 3-band EQ and echo.</summary>
public sealed class DjDeck
{
    private const int Rate = DjAnalyzer.SampleRate;

    public DjDeck(string name) => Name = name;

    public string Name { get; }
    public DjLoadedTrack? Track { get; internal set; }
    public DjTrackInfo? Info => Track?.Info;

    // ---- Read freely from the UI thread; changed only under DjEngine's lock. ----
    /// <summary>Play head in source frames (fractional).</summary>
    public double Position { get; internal set; }
    public bool IsPlaying { get; internal set; }
    /// <summary>Playback rate: 1.0 = original tempo. Pitch moves with it, like a turntable.</summary>
    public double Speed { get; internal set; } = 1.0;
    public double CueSec { get; internal set; }
    public float Fader { get; internal set; } = 1f;
    public float EqLowDb { get; internal set; }
    public float EqMidDb { get; internal set; }
    public float EqHighDb { get; internal set; }
    public bool EchoOn { get; internal set; }
    /// <summary>Set when the track plays to its end; the UI clears it.</summary>
    public bool Ended { get; internal set; }

    public double PositionSec => Position / Rate;
    public double DurationSec => Track == null ? 0 : Track.Frames / (double)Rate;
    public double EffectiveBpm => (Info?.Bpm ?? 0) * Speed;

    /// <summary>Beat number at the play head (beats from the analysed reference beat).</summary>
    public double BeatPosition => Info is { Bpm: > 0 } i ? (PositionSec - i.FirstBeatSec) / i.BeatSec : 0;

    // ---- Audio-thread state ----
    internal double Envelope;             // 0..1 click-free start/stop ramp
    internal bool BeatCrossed;            // a new beat started on this frame
    internal long BeatIndex = long.MinValue;
    internal bool EqDirty = true;
    internal readonly DjBiquad[,] Filters = { { new(), new(), new() }, { new(), new(), new() } };
    internal bool EqActive;
    internal float[] EchoBuffer = new float[Rate * 4 * 2];
    internal int EchoWrite;
    internal int EchoDelayFrames = Rate / 2;
    internal float EchoFeedback = 0.55f;

    // Pending synced start: begin when the reference deck reaches its next beat (or bar).
    internal DjDeck? PendingReference;
    internal double PendingStartSec;
    internal bool PendingOnBar;
    public bool IsArmed => PendingReference != null;
}

/// <summary>
/// The DJ mixer: two decks into one 44.1 kHz stereo float stream, played through WASAPI Shared on the chosen device.
/// DJ mode changes tempo and EQ, so it is never bit-perfect; it uses its own output, separate from the hi-fi engine.
/// </summary>
public sealed class DjEngine : ISampleProvider, IDisposable
{
    private const int Rate = DjAnalyzer.SampleRate;
    private const double RampPerFrame = 1.0 / 220; // ~5 ms fade in/out
    private readonly object gate = new();
    private IWavePlayer? output;

    public DjDeck A { get; } = new("A");
    public DjDeck B { get; } = new("B");
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

    /// <summary>0 = all Deck A, 1 = all Deck B.</summary>
    public float Crossfader { get; private set; }
    public float MasterVolume { get; set; } = 0.9f;
    public string DeviceName { get; private set; } = "";

    public DjDeck Other(DjDeck deck) => deck == A ? B : A;

    // ======================== Output ========================

    public void Start(string? deviceId)
    {
        if (output != null) return;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? device = null;
            if (!string.IsNullOrEmpty(deviceId))
                device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).FirstOrDefault(d => d.ID == deviceId);
            device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            DeviceName = device.FriendlyName;
            output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 60);
        }
        catch
        {
            DeviceName = "Windows WaveOut";
            output = new WaveOutEvent { DesiredLatency = 120 };
        }
        output.Init(this);
        output.Play();
    }

    public void Dispose()
    {
        try { output?.Stop(); } catch { }
        try { output?.Dispose(); } catch { }
        output = null;
        lock (gate)
        {
            A.Track = null;
            B.Track = null;
        }
    }

    // ======================== Deck control (UI thread) ========================

    public void Load(DjDeck deck, DjLoadedTrack track)
    {
        lock (gate)
        {
            deck.Track = track;
            deck.IsPlaying = false;
            deck.Envelope = 0;
            deck.Speed = 1.0;
            deck.Ended = false;
            deck.PendingReference = null;
            deck.EchoOn = false;
            Array.Clear(deck.EchoBuffer);
            // Cue on the first beat of the song.
            var info = track.Info;
            double first = info.Bpm > 0 ? info.FirstBeatSec % info.BeatSec : 0;
            deck.CueSec = first;
            deck.Position = first * Rate;
            deck.BeatIndex = long.MinValue;
        }
    }

    public void Play(DjDeck deck)
    {
        lock (gate)
        {
            if (deck.Track == null) return;
            if (deck.Position >= deck.Track.Frames - 2) deck.Position = deck.CueSec * Rate;
            deck.IsPlaying = true;
            deck.Ended = false;
            deck.PendingReference = null;
        }
    }

    public void Pause(DjDeck deck)
    {
        lock (gate)
        {
            deck.IsPlaying = false;
            deck.PendingReference = null;
        }
    }

    /// <summary>Stop and jump back to the cue point.</summary>
    public void Cue(DjDeck deck)
    {
        lock (gate)
        {
            deck.IsPlaying = false;
            deck.Envelope = 0;
            deck.PendingReference = null;
            deck.Position = deck.CueSec * Rate;
        }
    }

    /// <summary>Paused: set the cue point to the play head. Playing: jump back to the cue point and keep playing.</summary>
    public void SetCueHere(DjDeck deck)
    {
        lock (gate) deck.CueSec = deck.PositionSec;
    }

    public void Seek(DjDeck deck, double seconds)
    {
        lock (gate)
        {
            if (deck.Track == null) return;
            deck.Position = Math.Clamp(seconds, 0, deck.DurationSec - 0.05) * Rate;
            deck.BeatIndex = long.MinValue;
        }
    }

    public void SetSpeed(DjDeck deck, double speed)
    {
        lock (gate) deck.Speed = Math.Clamp(speed, 0.5, 2.0);
    }

    public void SetFader(DjDeck deck, float value)
    {
        lock (gate) deck.Fader = Math.Clamp(value, 0f, 1f);
    }

    public void SetCrossfader(float value)
    {
        lock (gate) Crossfader = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>EQ in dB: -26 (kill) to +6.</summary>
    public void SetEq(DjDeck deck, float lowDb, float midDb, float highDb)
    {
        lock (gate)
        {
            deck.EqLowDb = Math.Clamp(lowDb, -26f, 6f);
            deck.EqMidDb = Math.Clamp(midDb, -26f, 6f);
            deck.EqHighDb = Math.Clamp(highDb, -26f, 6f);
            deck.EqDirty = true;
        }
    }

    /// <summary>Echo on the deck's output (keeps ringing after its fader closes): used for echo-out transitions.</summary>
    public void SetEcho(DjDeck deck, bool on, double delayBeats = 0.75, float feedback = 0.55f)
    {
        lock (gate)
        {
            if (on && !deck.EchoOn) Array.Clear(deck.EchoBuffer);
            deck.EchoOn = on;
            double beatSec = deck.Info is { Bpm: > 0 } i ? i.BeatSec / deck.Speed : 0.5;
            deck.EchoDelayFrames = Math.Clamp((int)(beatSec * delayBeats * Rate), 200, deck.EchoBuffer.Length / 2 - 1);
            deck.EchoFeedback = Math.Clamp(feedback, 0f, 0.85f);
        }
    }

    /// <summary>
    /// Best playback speed for <paramref name="deck"/> to match <paramref name="targetBpm"/>, allowing half / double time.
    /// Returns the speed and how far off it is (0.05 = 5% faster or slower than the original).
    /// </summary>
    public static (double Speed, double Stretch, double Multiplier) SyncSpeed(DjTrackInfo info, double targetBpm)
    {
        if (info.Bpm <= 0 || targetBpm <= 0) return (1, 0, 1);
        double best = 1, bestStretch = double.MaxValue;
        foreach (double m in new[] { 1.0, 2.0, 0.5 })
        {
            double stretch = Math.Abs(Math.Log(targetBpm / (info.Bpm * m)));
            if (stretch < bestStretch - 1e-9) { bestStretch = stretch; best = m; }
        }
        double speed = targetBpm / (info.Bpm * best);
        return (speed, Math.Abs(speed - 1), best);
    }

    /// <summary>Match this deck's tempo to the other deck, and if both are playing, line up the beats.</summary>
    public void Sync(DjDeck deck)
    {
        lock (gate)
        {
            var other = Other(deck);
            if (deck.Info is not { Bpm: > 0 } info || other.Info is not { Bpm: > 0 } oInfo) return;
            var (speed, _, multiplier) = SyncSpeed(info, other.EffectiveBpm > 0 ? other.EffectiveBpm : oInfo.Bpm);
            deck.Speed = speed;

            if (deck.IsPlaying && other.IsPlaying)
            {
                // Same phase within the beat: nudge this deck's play head (by less than half a beat).
                double otherPhase = Frac(other.BeatPosition);
                double beatSec = info.BeatSec / multiplier;
                double myBeats = (deck.PositionSec - info.FirstBeatSec) / beatSec;
                double diff = otherPhase - Frac(myBeats);
                if (diff > 0.5) diff -= 1;
                if (diff < -0.5) diff += 1;
                deck.Position = Math.Max(0, deck.PositionSec + diff * beatSec) * Rate;
            }
        }
    }

    /// <summary>
    /// Arm <paramref name="deck"/> to start at <paramref name="startSec"/> exactly when <paramref name="reference"/>
    /// reaches its next beat (or the next bar of 4 beats), tempo-matched to it. Starts right away if the reference isn't playing.
    /// </summary>
    public void StartInSync(DjDeck deck, DjDeck reference, double startSec, bool onBar, bool matchTempo = true)
    {
        lock (gate)
        {
            if (deck.Track == null) return;
            if (matchTempo && deck.Info is { Bpm: > 0 } info && reference.EffectiveBpm > 0)
                deck.Speed = SyncSpeed(info, reference.EffectiveBpm).Speed;
            deck.Position = Math.Clamp(startSec, 0, deck.DurationSec - 0.05) * Rate;
            deck.BeatIndex = long.MinValue;
            deck.Ended = false;
            if (!reference.IsPlaying)
            {
                deck.IsPlaying = true;
                deck.PendingReference = null;
                return;
            }
            deck.IsPlaying = false;
            deck.PendingReference = reference;
            deck.PendingStartSec = startSec;
            deck.PendingOnBar = onBar;
        }
    }

    // ======================== Audio thread ========================

    public int Read(float[] buffer, int offset, int count)
    {
        lock (gate)
        {
            int frames = count / 2;
            float xf = Crossfader;
            float gainA = (float)Math.Cos(xf * Math.PI / 2);
            float gainB = (float)Math.Sin(xf * Math.PI / 2);
            PrepareEq(A);
            PrepareEq(B);

            for (int f = 0; f < frames; f++)
            {
                Step(A, out float al, out float ar);
                Step(B, out float bl, out float br);
                CheckPending(B, A);
                CheckPending(A, B);

                Post(A, gainA, ref al, ref ar);
                Post(B, gainB, ref bl, ref br);

                float l = (al + bl) * MasterVolume;
                float r = (ar + br) * MasterVolume;
                buffer[offset + 2 * f] = SoftClip(l);
                buffer[offset + 2 * f + 1] = SoftClip(r);
            }
            return frames * 2;
        }
    }

    private static void Step(DjDeck deck, out float l, out float r)
    {
        l = r = 0;
        deck.BeatCrossed = false;
        var track = deck.Track;
        if (track == null) { deck.Envelope = 0; return; }

        double target = deck.IsPlaying ? 1 : 0;
        if (deck.Envelope < target) deck.Envelope = Math.Min(target, deck.Envelope + RampPerFrame);
        else if (deck.Envelope > target) deck.Envelope = Math.Max(target, deck.Envelope - RampPerFrame);
        if (deck.Envelope <= 0) return;

        int i = (int)deck.Position;
        if (i >= track.Frames - 1)
        {
            deck.IsPlaying = false;
            deck.Envelope = 0;
            deck.Ended = true;
            return;
        }
        double frac = deck.Position - i;
        short[] s = track.Samples;
        float env = (float)deck.Envelope;
        l = (float)((s[2 * i] * (1 - frac) + s[2 * i + 2] * frac) / 32768.0) * env;
        r = (float)((s[2 * i + 1] * (1 - frac) + s[2 * i + 3] * frac) / 32768.0) * env;
        deck.Position += deck.Speed;

        if (track.Info.Bpm > 0)
        {
            long beat = (long)Math.Floor((deck.Position / Rate - track.Info.FirstBeatSec) / track.Info.BeatSec);
            if (beat != deck.BeatIndex)
            {
                deck.BeatCrossed = deck.BeatIndex != long.MinValue && beat == deck.BeatIndex + 1;
                deck.BeatIndex = beat;
            }
        }
    }

    private static void CheckPending(DjDeck deck, DjDeck reference)
    {
        if (deck.PendingReference != reference) return;
        if (!reference.IsPlaying)
        {
            deck.PendingReference = null;
            deck.IsPlaying = true;
            return;
        }
        if (!reference.BeatCrossed) return;
        if (deck.PendingOnBar && ((reference.BeatIndex % 4) + 4) % 4 != 0) return;
        deck.PendingReference = null;
        deck.Position = deck.PendingStartSec * Rate;
        deck.BeatIndex = long.MinValue;
        deck.Envelope = 1; // start exactly on the beat, no fade-in smear
        deck.IsPlaying = true;
    }

    private static void Post(DjDeck deck, float crossGain, ref float l, ref float r)
    {
        // 3-band EQ
        if (deck.EqActive)
        {
            for (int band = 0; band < 3; band++)
            {
                l = deck.Filters[0, band].Process(l);
                r = deck.Filters[1, band].Process(r);
            }
        }

        float g = deck.Fader * crossGain;
        l *= g;
        r *= g;

        if (deck.EchoOn)
        {
            float[] buf = deck.EchoBuffer;
            int size = buf.Length / 2;
            int read = (deck.EchoWrite - deck.EchoDelayFrames + size) % size;
            float dl = buf[2 * read], dr = buf[2 * read + 1];
            buf[2 * deck.EchoWrite] = l + dl * deck.EchoFeedback;
            buf[2 * deck.EchoWrite + 1] = r + dr * deck.EchoFeedback;
            deck.EchoWrite = (deck.EchoWrite + 1) % size;
            l += dl;
            r += dr;
        }
    }

    private static void PrepareEq(DjDeck deck)
    {
        if (!deck.EqDirty) return;
        deck.EqDirty = false;
        bool active = deck.EqLowDb != 0 || deck.EqMidDb != 0 || deck.EqHighDb != 0;
        if (active && !deck.EqActive)
            foreach (var f in deck.Filters) f.Reset();
        deck.EqActive = active;
        if (!active) return;
        // Coefficients change in place, filter memory is kept, so EQ moves during a mix don't click.
        for (int c = 0; c < 2; c++)
        {
            deck.Filters[c, 0].SetLowShelf(Rate, 220, deck.EqLowDb);
            deck.Filters[c, 1].SetPeaking(Rate, 1000, 0.7, deck.EqMidDb);
            deck.Filters[c, 2].SetHighShelf(Rate, 3800, deck.EqHighDb);
        }
    }

    private static float SoftClip(float x)
    {
        if (x > 0.95f) return 0.95f + (float)Math.Tanh((x - 0.95f) * 4) * 0.05f;
        if (x < -0.95f) return -0.95f + (float)Math.Tanh((x + 0.95f) * 4) * 0.05f;
        return x;
    }

    private static double Frac(double v) => v - Math.Floor(v);
}

/// <summary>RBJ "Audio EQ Cookbook" biquad whose coefficients can change without resetting its memory.</summary>
internal sealed class DjBiquad
{
    private double b0 = 1, b1, b2, a1, a2;
    private double x1, x2, y1, y2;

    public void Reset() => x1 = x2 = y1 = y2 = 0;

    public float Process(float x)
    {
        double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
        x2 = x1; x1 = x;
        y2 = y1; y1 = y;
        return (float)y;
    }

    public void SetPeaking(double rate, double freq, double q, double db)
    {
        double A = Math.Pow(10, db / 40), w = 2 * Math.PI * freq / rate, alpha = Math.Sin(w) / (2 * q), cos = Math.Cos(w);
        Set(1 + alpha * A, -2 * cos, 1 - alpha * A, 1 + alpha / A, -2 * cos, 1 - alpha / A);
    }

    public void SetLowShelf(double rate, double freq, double db)
    {
        double A = Math.Pow(10, db / 40), w = 2 * Math.PI * freq / rate, cos = Math.Cos(w);
        double alpha = Math.Sin(w) / 2 * Math.Sqrt(2); // shelf slope 1
        double sq = 2 * Math.Sqrt(A) * alpha;
        Set(A * ((A + 1) - (A - 1) * cos + sq), 2 * A * ((A - 1) - (A + 1) * cos), A * ((A + 1) - (A - 1) * cos - sq),
            (A + 1) + (A - 1) * cos + sq, -2 * ((A - 1) + (A + 1) * cos), (A + 1) + (A - 1) * cos - sq);
    }

    public void SetHighShelf(double rate, double freq, double db)
    {
        double A = Math.Pow(10, db / 40), w = 2 * Math.PI * freq / rate, cos = Math.Cos(w);
        double alpha = Math.Sin(w) / 2 * Math.Sqrt(2);
        double sq = 2 * Math.Sqrt(A) * alpha;
        Set(A * ((A + 1) + (A - 1) * cos + sq), -2 * A * ((A - 1) + (A + 1) * cos), A * ((A + 1) + (A - 1) * cos - sq),
            (A + 1) - (A - 1) * cos + sq, 2 * ((A - 1) - (A + 1) * cos), (A + 1) - (A - 1) * cos - sq);
    }

    private void Set(double nb0, double nb1, double nb2, double na0, double na1, double na2)
    {
        b0 = nb0 / na0; b1 = nb1 / na0; b2 = nb2 / na0; a1 = na1 / na0; a2 = na2 / na0;
    }
}
