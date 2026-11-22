using NAudio.Dsp;
using NAudio.Wave;

namespace Capsaicin;

/// <summary>
/// Listens to a slice of a track and suggests a small per-band EQ correction for the 8 equalizer bands
/// (20, 50, 100, 200, 1k, 2k, 10k, 20k Hz). It compares the track's long-term spectrum against a typical
/// well-balanced music spectrum, so boomy tracks lose some bass and dull or thin ones gain a little.
/// Corrections are deliberately gentle: scaled, clamped and never boosting hard.
/// </summary>
internal static class AutoEqAnalyzer
{
    private const int FftSize = 8192;
    private const int FftLog2 = 13;
    private const double AnalysisSeconds = 24;

    // Band edges in Hz (geometric midpoints between the 8 EQ centre frequencies).
    private static readonly double[] LowEdges = [12, 35, 70, 141, 447, 1414, 4472, 14142];
    private static readonly double[] HighEdges = [35, 70, 141, 447, 1414, 4472, 14142, 22000];

    // Typical long-term music spectrum: power per Hz in each band, in dB relative to the 1 kHz band.
    private static readonly double[] TargetPsdDb = [-1, 9, 11, 7, 0, -4.5, -15, -24];

    private const int AnchorBand = 4; // 1 kHz stays untouched, everything else is compared to it
    private const double Strength = 0.6;
    private const double MaxCorrectionDb = 6;
    private const double MaxBoostDb = 4;

    /// <summary>Returns 8 dB offsets to add to the user's EQ curve, or null if the file couldn't be analysed.</summary>
    public static double[]? Analyze(string path, CancellationToken cancel = default)
    {
        try
        {
            using var reader = new AudioFileReader(path);
            int channels = reader.WaveFormat.Channels;
            int sampleRate = reader.WaveFormat.SampleRate;
            if (channels < 1 || sampleRate < 8000) return null;

            // Sample from the body of the song (skips quiet intros and outros).
            var total = reader.TotalTime;
            if (total > TimeSpan.FromSeconds(AnalysisSeconds * 2))
                reader.CurrentTime = TimeSpan.FromSeconds(total.TotalSeconds * 0.3);

            double binHz = (double)sampleRate / FftSize;
            double nyquist = sampleRate / 2.0;
            var power = new double[8];
            var binCount = new int[8];
            var ranges = new (int Lo, int Hi)[8];
            for (int b = 0; b < 8; b++)
            {
                int lo = Math.Max(1, (int)Math.Ceiling(LowEdges[b] / binHz));
                int hi = (int)Math.Floor(Math.Min(HighEdges[b], nyquist * 0.98) / binHz);
                hi = Math.Min(hi, FftSize / 2 - 1);
                ranges[b] = (lo, hi);
            }

            var window = new double[FftSize];
            for (int i = 0; i < FftSize; i++)
                window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));

            var buffer = new float[FftSize * channels];
            var fft = new Complex[FftSize];
            int frames = 0;
            int maxFrames = (int)(AnalysisSeconds * sampleRate / FftSize);

            while (frames < maxFrames)
            {
                cancel.ThrowIfCancellationRequested();
                int read = reader.Read(buffer, 0, buffer.Length);
                if (read < buffer.Length) break;

                double energy = 0;
                for (int i = 0; i < FftSize; i++)
                {
                    double mono = 0;
                    for (int c = 0; c < channels; c++) mono += buffer[i * channels + c];
                    mono /= channels;
                    energy += mono * mono;
                    fft[i].X = (float)(mono * window[i]);
                    fft[i].Y = 0;
                }

                if (Math.Sqrt(energy / FftSize) < 1e-4) continue; // silence says nothing about tone

                FastFourierTransform.FFT(true, FftLog2, fft);

                for (int b = 0; b < 8; b++)
                {
                    var (lo, hi) = ranges[b];
                    if (hi < lo) continue;
                    double sum = 0;
                    for (int k = lo; k <= hi; k++)
                        sum += fft[k].X * fft[k].X + fft[k].Y * fft[k].Y;
                    power[b] += sum;
                    binCount[b] += hi - lo + 1;
                }
                frames++;
            }

            if (frames < 8 || binCount[AnchorBand] == 0 || power[AnchorBand] <= 0) return null;

            var psdDb = new double[8];
            var valid = new bool[8];
            for (int b = 0; b < 8; b++)
            {
                if (binCount[b] == 0 || power[b] <= 0) continue;
                psdDb[b] = 10 * Math.Log10(power[b] / binCount[b]);
                valid[b] = true;
            }

            var offsets = new double[8];
            for (int b = 0; b < 8; b++)
            {
                if (b == AnchorBand || !valid[b]) continue;
                double measured = psdDb[b] - psdDb[AnchorBand];
                double correction = TargetPsdDb[b] - measured;
                offsets[b] = Math.Clamp(correction, -MaxCorrectionDb, MaxCorrectionDb) * Strength;
            }

            // Band-limited sources (MP3 low-pass, thin mastering) must not get big boosts at the extremes.
            offsets[0] = Math.Clamp(offsets[0], -3, 2);
            offsets[7] = Math.Clamp(offsets[7], -3, 1.5);

            // Keep the whole correction gentle: pull everything down if any boost would exceed the limit.
            double maxBoost = offsets.Max();
            if (maxBoost > MaxBoostDb)
            {
                double shift = maxBoost - MaxBoostDb;
                for (int b = 0; b < 8; b++) offsets[b] -= shift;
            }

            for (int b = 0; b < 8; b++) offsets[b] = Math.Round(offsets[b], 1);
            return offsets;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Capsaicin Auto-EQ analysis failed: " + ex.Message);
            return null;
        }
    }
}
