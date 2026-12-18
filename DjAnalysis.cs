using System.IO;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Capsaicin;

/// <summary>What DJ mode knows about a track: tempo, where the beats fall, and where it builds up and winds down.</summary>
public sealed class DjTrackInfo
{
    public string Path { get; set; } = "";
    public double Bpm { get; set; }
    /// <summary>Time of a reference beat, in seconds. Beats fall at FirstBeatSec + k * 60 / Bpm.</summary>
    public double FirstBeatSec { get; set; }
    public double DurationSec { get; set; }
    /// <summary>Where the intro ends (the track reaches its normal loudness).</summary>
    public double IntroEndSec { get; set; }
    /// <summary>Where the outro starts (the track winds down). The usual place to start mixing out.</summary>
    public double OutroStartSec { get; set; }
    public DateTime FileTimeUtc { get; set; }

    public double BeatSec => Bpm > 0 ? 60.0 / Bpm : 0.5;
}

/// <summary>A decoded track ready for a deck: 44.1 kHz stereo 16-bit samples, a waveform overview and its analysis.</summary>
public sealed class DjLoadedTrack
{
    public required MediaEntry Entry { get; init; }
    public required short[] Samples { get; init; } // interleaved L R
    /// <summary>Waveform peaks, 100 per second (0..255).</summary>
    public required byte[] Peaks { get; init; }
    /// <summary>Bass level per waveform bin (0..255), used to tint the waveform.</summary>
    public required byte[] BassPeaks { get; init; }
    public required DjTrackInfo Info { get; init; }

    public int Frames => Samples.Length / 2;
}

/// <summary>
/// Decodes a track and works out its BPM, beat grid, intro and outro. Pure C#, no extra packages.
/// Beat tracking: a bass-weighted onset curve at 100 Hz, autocorrelation for a first BPM guess (70–180),
/// then a fine search of BPM and phase that best lines a beat grid up with the onsets over the whole track.
/// </summary>
public static class DjAnalyzer
{
    public const int SampleRate = 44100;
    public const int PeaksPerSecond = 100;
    private const int Hop = SampleRate / PeaksPerSecond; // 441 frames = 10 ms
    public const double MaxTrackMinutes = 20;

    public static DjLoadedTrack Load(MediaEntry entry, CancellationToken token = default)
    {
        string path = entry.Source;
        using var reader = new AudioFileReader(path);
        if (reader.TotalTime.TotalMinutes > MaxTrackMinutes)
            throw new InvalidOperationException($"\"{entry.DisplayTitle}\" is over {MaxTrackMinutes:0} minutes long. DJ decks take songs, not long mixes.");

        ISampleProvider source = reader;
        if (source.WaveFormat.Channels == 1)
            source = new MonoToStereoSampleProvider(source);
        else if (source.WaveFormat.Channels > 2)
            source = new MultiplexingSampleProvider(new[] { source }, 2); // keeps front left / right
        if (source.WaveFormat.SampleRate != SampleRate)
            source = new WdlResamplingSampleProvider(source, SampleRate);

        // Decode straight into one array (grown if the length estimate was short): much faster than a List.
        long estimate = (long)(reader.TotalTime.TotalSeconds * SampleRate * 2) + SampleRate * 2;
        short[] data = new short[Math.Min(estimate, int.MaxValue - 64)];
        int count = 0;
        var buffer = new float[SampleRate * 2];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (count + read > data.Length) Array.Resize(ref data, Math.Max(count + read, data.Length + SampleRate * 20));
            for (int i = 0; i < read; i++)
            {
                float v = buffer[i];
                data[count + i] = v >= 1f ? short.MaxValue : v <= -1f ? (short)-32767 : (short)(v * 32767f);
            }
            count += read;
        }
        if (count % 2 == 1) data[count++] = 0;
        if (count != data.Length) Array.Resize(ref data, count);
        var (info, peaks, bass) = Analyze(data, path);
        DjTrackCache.Put(info);
        return new DjLoadedTrack { Entry = entry, Samples = data, Peaks = peaks, BassPeaks = bass, Info = info };
    }

    /// <summary>Analysis only (no samples kept), for picking a good next song. Uses the cache when it can.</summary>
    public static DjTrackInfo? AnalyzeOnly(MediaEntry entry, CancellationToken token = default)
    {
        var cached = DjTrackCache.Get(entry.Source);
        if (cached != null) return cached;
        try
        {
            return Load(entry, token).Info;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static (DjTrackInfo Info, byte[] Peaks, byte[] Bass) Analyze(short[] data, string path)
    {
        int frames = data.Length / 2;
        int bins = Math.Max(1, frames / Hop);
        var peaks = new byte[bins];
        var bass = new byte[bins];
        var rmsLow = new double[bins];
        var rmsFull = new double[bins];

        // One-pole low-pass at ~150 Hz for the kick / bass line.
        double a = 1 - Math.Exp(-2 * Math.PI * 150 / SampleRate);
        double low = 0;
        for (int b = 0; b < bins; b++)
        {
            double sumLow = 0, sumFull = 0, peak = 0;
            int start = b * Hop;
            for (int f = start; f < start + Hop; f++)
            {
                double x = (data[2 * f] + data[2 * f + 1]) / 65536.0;
                low += a * (x - low);
                sumLow += low * low;
                sumFull += x * x;
                double ax = Math.Abs(x);
                if (ax > peak) peak = ax;
            }
            rmsLow[b] = Math.Sqrt(sumLow / Hop);
            rmsFull[b] = Math.Sqrt(sumFull / Hop);
            peaks[b] = (byte)Math.Clamp(peak * 255, 0, 255);
            bass[b] = (byte)Math.Clamp(rmsLow[b] * 4 * 255, 0, 255);
        }

        // Onset strength: rises in bass and overall energy, minus a local average.
        var onset = new double[bins];
        for (int i = 1; i < bins; i++)
            onset[i] = Math.Max(0, rmsLow[i] - rmsLow[i - 1]) * 2 + Math.Max(0, rmsFull[i] - rmsFull[i - 1]);
        var smooth = MovingAverage(onset, 25);
        for (int i = 0; i < bins; i++)
            onset[i] = Math.Max(0, onset[i] - smooth[i]);

        double durationSec = frames / (double)SampleRate;
        var (bpm, firstBeat) = TrackBeats(onset);

        // Intro / outro from loudness over 4-second windows compared with the track's typical loudness.
        var perSecond = new List<double>();
        for (int s = 0; s * PeaksPerSecond < bins; s++)
        {
            double sum = 0;
            int n = 0;
            for (int i = s * PeaksPerSecond; i < Math.Min(bins, (s + 1) * PeaksPerSecond); i++) { sum += rmsFull[i]; n++; }
            perSecond.Add(n > 0 ? sum / n : 0);
        }
        var window = MovingAverage(perSecond.ToArray(), 4);
        double median = window.Length > 0 ? window.OrderBy(v => v).ElementAt(window.Length / 2) : 0;
        double threshold = median * 0.7;
        int introEnd = 0;
        while (introEnd < window.Length && window[introEnd] < threshold) introEnd++;
        int outroStart = window.Length - 1;
        while (outroStart > 0 && window[outroStart] < threshold) outroStart--;

        double intro = Math.Clamp(introEnd, 0, durationSec * 0.4);
        double outro = Math.Clamp(outroStart + 1, durationSec * 0.5, durationSec);
        // Leave room for a mix: start mixing out at least ~20 s before the end.
        outro = Math.Min(outro, Math.Max(durationSec * 0.5, durationSec - 20));

        var info = new DjTrackInfo
        {
            Path = path,
            Bpm = Math.Round(bpm, 2),
            FirstBeatSec = firstBeat,
            DurationSec = durationSec,
            IntroEndSec = intro,
            OutroStartSec = outro,
            FileTimeUtc = SafeFileTime(path)
        };
        return (info, peaks, bass);
    }

    private static (double Bpm, double FirstBeatSec) TrackBeats(double[] onset)
    {
        int n = onset.Length;
        if (n < PeaksPerSecond * 8) return (120, 0);

        // 1) Autocorrelation over the middle of the track for a first guess.
        int from = Math.Min(n / 4, PeaksPerSecond * 10);
        int to = Math.Min(n, from + PeaksPerSecond * 120);
        int minLag = (int)(PeaksPerSecond * 60.0 / 180); // 180 BPM
        int maxLag = (int)(PeaksPerSecond * 60.0 / 70);  // 70 BPM
        double bestScore = double.MinValue;
        int bestLag = 50;
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            double sum = 0;
            for (int i = from; i + 2 * lag < to; i++)
                sum += onset[i] * (onset[i + lag] + 0.5 * onset[i + 2 * lag]);
            // Gentle preference for the 90–140 BPM range where most music sits.
            double bpmAtLag = 6000.0 / lag;
            double weight = bpmAtLag is >= 88 and <= 142 ? 1.0 : 0.92;
            sum *= weight;
            if (sum > bestScore) { bestScore = sum; bestLag = lag; }
        }
        double guess = 6000.0 / bestLag;

        // 2) Fine search of BPM and phase across the whole track.
        double bestBpm = guess, bestPhase = 0;
        bestScore = double.MinValue;
        for (double bpm = guess - 2.5; bpm <= guess + 2.5; bpm += 0.02)
        {
            double period = 6000.0 / bpm; // in onset bins
            for (double phase = 0; phase < period; phase += 0.5)
            {
                double sum = 0;
                for (double t = phase; t < n - 1; t += period)
                {
                    int i = (int)t;
                    double f = t - i;
                    sum += onset[i] * (1 - f) + onset[i + 1] * f;
                }
                if (sum > bestScore) { bestScore = sum; bestBpm = bpm; bestPhase = phase; }
            }
        }
        return (bestBpm, bestPhase / PeaksPerSecond);
    }

    private static double[] MovingAverage(double[] values, int radius)
    {
        var prefix = new double[values.Length + 1];
        for (int i = 0; i < values.Length; i++) prefix[i + 1] = prefix[i] + values[i];
        var result = new double[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int lo = Math.Max(0, i - radius);
            int hi = Math.Min(values.Length - 1, i + radius);
            result[i] = (prefix[hi + 1] - prefix[lo]) / (hi - lo + 1);
        }
        return result;
    }

    private static DateTime SafeFileTime(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch { return DateTime.MinValue; }
    }
}

/// <summary>Remembers analysed tracks in %LocalAppData%\Capsaicin\dj-analysis.json so BPMs only get worked out once.</summary>
public static class DjTrackCache
{
    private static readonly string FilePath = System.IO.Path.Combine(AppPaths.DataDirectory, "dj-analysis.json");
    private static readonly object Gate = new();
    private static Dictionary<string, DjTrackInfo>? cache;

    private static Dictionary<string, DjTrackInfo> Data
    {
        get
        {
            if (cache != null) return cache;
            try
            {
                if (File.Exists(FilePath))
                {
                    var list = JsonSerializer.Deserialize<List<DjTrackInfo>>(File.ReadAllText(FilePath)) ?? new();
                    cache = list.Where(i => !string.IsNullOrEmpty(i.Path))
                        .GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
            cache ??= new Dictionary<string, DjTrackInfo>(StringComparer.OrdinalIgnoreCase);
            return cache;
        }
    }

    public static DjTrackInfo? Get(string path)
    {
        lock (Gate)
        {
            if (!Data.TryGetValue(path, out var info)) return null;
            try
            {
                if (File.Exists(path) && File.GetLastWriteTimeUtc(path) != info.FileTimeUtc) return null; // file changed
            }
            catch { }
            return info;
        }
    }

    public static IReadOnlyList<DjTrackInfo> All()
    {
        lock (Gate) return Data.Values.ToList();
    }

    public static void Put(DjTrackInfo info)
    {
        lock (Gate)
        {
            Data[info.Path] = info;
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Data.Values.ToList()));
                File.Move(temp, FilePath, overwrite: true);
            }
            catch { }
        }
    }
}
