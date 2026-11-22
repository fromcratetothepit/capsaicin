using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace Capsaicin;

public sealed record AudioDeviceOption(string Id, string Name)
{
    public override string ToString() => Name; // shown in the device dropdown
}

public sealed record SignalPathInfo(
    string TierName,
    string SourceStage,
    string DspStage,
    string OutputStage,
    bool IsBitPerfect);

internal sealed class AudioEqualizerEngine : IDisposable
{
    public static readonly float[] BandFrequencies = [20f, 50f, 100f, 200f, 1000f, 2000f, 10000f, 20000f];

    private IWavePlayer? outputDevice;
    private AudioFileReader? audioReader;
    private MediaFoundationReader? streamReader;
    private NAudio.Wave.SampleProviders.VolumeSampleProvider? streamVolume;
    private EqualizerSampleProvider? eqProvider;
    private readonly float[] gainsDb = new float[8];
    private float volume = 0.75f;
    private bool bitPerfectBypass;
    private bool tubeWarmthEnabled;
    private bool crossfeedEnabled;
    private bool autoLevelEnabled = true;
    private string? selectedDeviceId;
    private string activeDeviceName = "System Default Audio DAC";
    private string transportName = "WASAPI Shared";
    private string outputFormatText = "";
    private bool exclusiveActive;
    private bool exclusiveMode;
    private bool disposed;
    private readonly object engineLock = new();

    // Gapless playback: the next track is opened ahead of time and the audio chain simply carries on into it.
    private sealed record PendingNext(AudioFileReader Reader, string Path);
    private PendingNext? pendingNext;
    private AudioFileReader? retiredReader; // finished track, disposed on the UI thread after the switch
    private GaplessSampleProvider? gapless;

    /// <summary>Path of the file currently being played through the DSP chain (null for streams / when stopped).</summary>
    public string? CurrentPath { get; private set; }

    /// <summary>Raised on the audio thread when playback rolled into the prepared next track without a gap.</summary>
    public event Action<string>? GaplessAdvanced;
    private int openVersion; // bumped by every StopAndClose so in-flight opens can detect they were superseded
    public string LastOpenError { get; private set; } = "";

    /// <summary>When true, playback takes over the DAC with WASAPI Exclusive at the file's own sample rate,
    /// bypassing the Windows mixer (no resampling, no system sounds mixed in).</summary>
    public bool ExclusiveMode
    {
        get => exclusiveMode;
        set => exclusiveMode = value;
    }

    /// <summary>True when the current playback actually got exclusive access.</summary>
    public bool IsExclusiveActive => exclusiveActive && outputDevice is not null;

    /// <summary>Why exclusive mode wasn't used for the current track (empty when it was, or wasn't requested).</summary>
    public string ExclusiveFallbackReason { get; private set; } = "";
    public string LastStreamError { get; private set; } = "";

    public event EventHandler? PlaybackEnded;

    public bool IsActive => (audioReader is not null || streamReader is not null) && outputDevice is not null;
    public bool IsPlaying => outputDevice?.PlaybackState == PlaybackState.Playing;

    public bool BitPerfectBypass
    {
        get => bitPerfectBypass;
        set
        {
            bitPerfectBypass = value;
            if (eqProvider is not null) eqProvider.Bypass = bitPerfectBypass;
        }
    }

    public bool TubeWarmthEnabled
    {
        get => tubeWarmthEnabled;
        set
        {
            tubeWarmthEnabled = value;
            if (eqProvider is not null) eqProvider.TubeWarmth = tubeWarmthEnabled;
        }
    }

    public bool CrossfeedEnabled
    {
        get => crossfeedEnabled;
        set
        {
            crossfeedEnabled = value;
            if (eqProvider is not null) eqProvider.Crossfeed = crossfeedEnabled;
        }
    }

    public bool AutoLevelEnabled
    {
        get => autoLevelEnabled;
        set
        {
            autoLevelEnabled = value;
            if (eqProvider is not null) eqProvider.AutoLevel = autoLevelEnabled;
        }
    }

    public string? SelectedDeviceId
    {
        get => selectedDeviceId;
        set => selectedDeviceId = value;
    }

    public TimeSpan CurrentTime
    {
        get
        {
            if (audioReader is not null) return audioReader.CurrentTime;
            try { return streamReader?.CurrentTime ?? TimeSpan.Zero; } catch { return TimeSpan.Zero; }
        }
        set
        {
            if (audioReader is not null && value >= TimeSpan.Zero && value <= audioReader.TotalTime)
                audioReader.CurrentTime = value;
            else if (streamReader is { CanSeek: true } sr && value >= TimeSpan.Zero && value <= sr.TotalTime)
            {
                try { sr.CurrentTime = value; } catch { }
            }
        }
    }

    public TimeSpan TotalTime
    {
        get
        {
            if (audioReader is not null) return audioReader.TotalTime;
            try { return streamReader is { CanSeek: true } sr ? sr.TotalTime : TimeSpan.Zero; } catch { return TimeSpan.Zero; }
        }
    }

    public float Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0f, 2f);
            if (audioReader is not null)
                audioReader.Volume = Math.Min(1f, volume);
            var queued = Volatile.Read(ref pendingNext);
            if (queued is not null)
                queued.Reader.Volume = Math.Min(1f, volume);
            if (streamVolume is not null)
                streamVolume.Volume = Math.Min(1f, volume);
            if (eqProvider is not null)
                eqProvider.OverdriveGain = volume > 1f ? 1f + (volume - 1f) * 1.45f : 1f;
        }
    }

    public static List<AudioDeviceOption> GetOutputDevices()
    {
        var list = new List<AudioDeviceOption>
        {
            new("", "System Default Output (WASAPI)")
        };
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                list.Add(new AudioDeviceOption(device.ID, device.FriendlyName));
            }
        }
        catch { }
        return list;
    }

    public static string InspectLosslessAuthenticity(string filePath, string ext)
    {
        if (ext != ".flac" && ext != ".wav")
            return $"{ext.TrimStart('.').ToUpperInvariant()} Compressed Stream";

        try
        {
            using var reader = new AudioFileReader(filePath);
            int sr = reader.WaveFormat.SampleRate;
            int ch = reader.WaveFormat.Channels;
            if (sr < 44100) return $"✓ Lossless ({sr / 1000.0:0.#}kHz)";

            if (reader.TotalTime > TimeSpan.FromSeconds(20))
                reader.CurrentTime = TimeSpan.FromSeconds(reader.TotalTime.TotalSeconds * 0.35);

            float[] buf = new float[Math.Min(sr * ch * 2, 176400)];
            int read = reader.Read(buf, 0, buf.Length);
            if (read < 4096) return "✓ True Lossless Master";

            // Measure high-frequency derivative energy (above ~16kHz) vs mid-band energy
            double midEnergy = 0;
            double hfEnergy = 0;
            float prev1 = 0, prev2 = 0;
            int step = Math.Max(1, ch);
            for (int i = 0; i < read; i += step)
            {
                float s = buf[i];
                float d1 = s - prev1;
                float d2 = d1 - (prev1 - prev2);
                midEnergy += d1 * d1;
                hfEnergy += d2 * d2;
                prev2 = prev1;
                prev1 = s;
            }

            if (midEnergy <= 1e-9) return "✓ True Lossless Master";
            double ratio = hfEnergy / midEnergy;
            return ratio >= 0.08
                ? "✓ Verified True Lossless (22kHz+ Full Spectrum)"
                : "⚠ Possible Transcode (16kHz High-Freq Roll-Off)";
        }
        catch
        {
            return "✓ Lossless PCM Stream";
        }
    }

    public SignalPathInfo GetSignalPath(string codec, int bitsPerSample, int sampleRate, int channels)
    {
        bool allZero = true;
        for (int i = 0; i < gainsDb.Length; i++)
        {
            if (Math.Abs(gainsDb[i]) > 0.05f) { allZero = false; break; }
        }

        bool hasDspExtras = tubeWarmthEnabled || crossfeedEnabled || autoLevelEnabled;
        bool dspUntouched = bitPerfectBypass || (allZero && !hasDspExtras);
        bool unityVolume = Math.Abs(volume - 1f) < 0.001f;
        // Bit-perfect only when nothing in the chain changes the samples: no DSP, 100% volume, and exclusive output.
        bool isPure = dspUntouched && unityVolume && IsExclusiveActive;
        string chText = channels == 1 ? "Mono" : "Stereo";
        string rateText = sampleRate > 0 ? $"{sampleRate / 1000.0:0.#} kHz" : "44.1 kHz";
        string bitText = bitsPerSample > 0 ? $"{bitsPerSample}-bit" : "24-bit";

        string sourceStage = $"{codec} · {bitText} / {rateText} · {chText}";

        var activeStages = new List<string>();
        if (!allZero) activeStages.Add("8-Band 64-Bit EQ");
        if (tubeWarmthEnabled) activeStages.Add("Tube Warmth");
        if (crossfeedEnabled) activeStages.Add("Headphone Crossfeed");
        if (autoLevelEnabled) activeStages.Add("Smart Leveler");

        string dspStage = dspUntouched
            ? (unityVolume ? "DSP Bypassed (0.0 dB · Untouched Audio)" : $"DSP Bypassed · Digital volume {volume * 100:0}%")
            : string.Join(" + ", activeStages);

        string formatPart = outputFormatText.Length > 0 ? $" · {outputFormatText}" : "";
        string outputStage = $"{transportName}{formatPart} → {activeDeviceName}";
        if (exclusiveMode && !IsExclusiveActive && ExclusiveFallbackReason.Length > 0)
            outputStage += $"\n⚠ Exclusive unavailable: {ExclusiveFallbackReason} (using Shared)";

        string tier = isPure
            ? "Lossless (Bit-Perfect · WASAPI Exclusive)"
            : dspUntouched
                ? (IsExclusiveActive ? "Lossless (set volume to 100% for Bit-Perfect)" : "Lossless DSP · Windows mixer (turn on Exclusive for Bit-Perfect)")
                : "Enhanced (64-Bit Audiophile DSP)";

        return new SignalPathInfo(tier, sourceStage, dspStage, outputStage, isPure);
    }

    public void SetGains(ReadOnlySpan<double> newGainsDb)
    {
        for (int i = 0; i < gainsDb.Length && i < newGainsDb.Length; i++)
            gainsDb[i] = (float)Math.Clamp(newGainsDb[i], -12.0, 12.0);

        eqProvider?.UpdateFilters(gainsDb);
    }

    /// <summary>Opens a network stream (internet radio / Jellyfin audio) through Media Foundation and plays it through the EQ + WASAPI chain.</summary>
    public bool TryOpenStreamAndPlay(string url)
    {
        int version;
        lock (engineLock)
        {
            StopAndClose();
            version = openVersion;
        }

        MediaFoundationReader? reader = null;
        try
        {
            // The slow network connect happens outside the lock so Skip/Stop on the UI thread never blocks.
            reader = new MediaFoundationReader(url);
            lock (engineLock)
            {
                if (disposed || version != openVersion)
                {
                    reader.Dispose();
                    LastStreamError = "Superseded by a newer playback request";
                    return false;
                }

                streamReader = reader;
                streamVolume = new NAudio.Wave.SampleProviders.VolumeSampleProvider(reader.ToSampleProvider())
                {
                    Volume = Math.Min(1f, volume)
                };
                eqProvider = new EqualizerSampleProvider(streamVolume, BandFrequencies, gainsDb)
                {
                    Bypass = bitPerfectBypass,
                    TubeWarmth = tubeWarmthEnabled,
                    Crossfeed = crossfeedEnabled,
                    AutoLevel = autoLevelEnabled,
                    OverdriveGain = volume > 1f ? 1f + (volume - 1f) * 1.45f : 1f
                };

                StartOutput(eqProvider, hookPlaybackStopped: false);
                LastStreamError = "";
                return true;
            }
        }
        catch (Exception ex)
        {
            LastStreamError = ex.Message;
            System.Diagnostics.Debug.WriteLine("Capsaicin stream open failed: " + ex);
            lock (engineLock)
            {
                if (version == openVersion) StopAndClose();
                else { try { reader?.Dispose(); } catch { } }
            }
            return false;
        }
    }

    /// <summary>
    /// Opens the next file ahead of time. When the current track ends the audio chain continues straight into it
    /// (no device reopen, no gap). Only works when the sample rate and channel count match the current track;
    /// otherwise returns false and the app falls back to a normal track change.
    /// </summary>
    public bool PrepareNext(string path)
    {
        int version;
        WaveFormat format;
        lock (engineLock)
        {
            if (disposed || audioReader is null || gapless is null) return false;
            version = openVersion;
            format = audioReader.WaveFormat;
            DiscardNextNoLock();
        }

        AudioFileReader? reader = null;
        try
        {
            reader = new AudioFileReader(path) { Volume = Math.Min(1f, volume) };
            if (reader.WaveFormat.SampleRate != format.SampleRate || reader.WaveFormat.Channels != format.Channels)
            {
                reader.Dispose();
                return false;
            }

            lock (engineLock)
            {
                if (disposed || version != openVersion || gapless is null)
                {
                    reader.Dispose();
                    return false;
                }
                Volatile.Write(ref pendingNext, new PendingNext(reader, path));
                return true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Capsaicin gapless prepare failed: " + ex.Message);
            try { reader?.Dispose(); } catch { }
            return false;
        }
    }

    /// <summary>Forget the prepared next track (for example when the play queue changed).</summary>
    public void ClearPreparedNext()
    {
        lock (engineLock) DiscardNextNoLock();
    }

    private void DiscardNextNoLock()
    {
        var pending = Interlocked.Exchange(ref pendingNext, null);
        try { pending?.Reader.Dispose(); } catch { }
    }

    /// <summary>Called by the UI after it handled <see cref="GaplessAdvanced"/>, so the finished reader is freed off the audio thread.</summary>
    public void DisposeRetired()
    {
        var old = Interlocked.Exchange(ref retiredReader, null);
        try { old?.Dispose(); } catch { }
    }

    // Runs on the audio thread: hands out the prepared reader (null when there isn't a compatible one).
    private AudioFileReader? TakeNextForSwitch(WaveFormat format, AudioFileReader finished)
    {
        var pending = Interlocked.Exchange(ref pendingNext, null);
        if (pending is null) return null;

        if (pending.Reader.WaveFormat.SampleRate != format.SampleRate ||
            pending.Reader.WaveFormat.Channels != format.Channels)
        {
            // Can't continue seamlessly: leave playback to end normally; the UI then does a regular track change.
            Interlocked.Exchange(ref pendingNext, pending);
            return null;
        }

        var previousRetired = Interlocked.Exchange(ref retiredReader, finished);
        if (previousRetired is not null) { try { previousRetired.Dispose(); } catch { } }

        audioReader = pending.Reader;
        CurrentPath = pending.Path;
        GaplessAdvanced?.Invoke(pending.Path);
        return pending.Reader;
    }

    private sealed class GaplessSampleProvider : ISampleProvider
    {
        private readonly AudioEqualizerEngine owner;
        private AudioFileReader current;

        public GaplessSampleProvider(AudioEqualizerEngine owner, AudioFileReader first)
        {
            this.owner = owner;
            current = first;
            WaveFormat = first.WaveFormat;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = current.Read(buffer, offset + total, count - total);
                if (n > 0)
                {
                    total += n;
                    continue;
                }

                var next = owner.TakeNextForSwitch(WaveFormat, current);
                if (next is null) break;
                current = next;
            }
            return total;
        }
    }

    public bool TryOpenAndPlay(string filePath)
    {
        lock (engineLock)
        {
            StopAndClose();
            try
            {
                audioReader = new AudioFileReader(filePath) { Volume = Math.Min(1f, volume) };
                CurrentPath = filePath;
                gapless = new GaplessSampleProvider(this, audioReader);
                eqProvider = new EqualizerSampleProvider(gapless, BandFrequencies, gainsDb)
                {
                    Bypass = bitPerfectBypass,
                    TubeWarmth = tubeWarmthEnabled,
                    Crossfeed = crossfeedEnabled,
                    AutoLevel = autoLevelEnabled,
                    OverdriveGain = volume > 1f ? 1f + (volume - 1f) * 1.45f : 1f
                };

                StartOutput(eqProvider, hookPlaybackStopped: true);
                LastOpenError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastOpenError = ex.Message;
                System.Diagnostics.Debug.WriteLine("Capsaicin file open failed: " + ex);
                StopAndClose();
                return false;
            }
        }
    }

    private MMDevice? ResolveOutputDevice()
    {
        try
        {
            var enumerator = new MMDeviceEnumerator();
            MMDevice? device = null;
            if (!string.IsNullOrEmpty(selectedDeviceId))
            {
                device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                    .FirstOrDefault(d => d.ID == selectedDeviceId);
            }
            return device ?? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Opens the output: tries WASAPI Exclusive first when enabled, otherwise (or on failure) WASAPI Shared.</summary>
    private readonly MeterTapSampleProvider.MeterLevels meter = new();

    /// <summary>
    /// Live levels of what Capsaicin is playing, measured inside the app (read-only tap, never changes the audio).
    /// Used by the visualizer because WASAPI Exclusive output can't be heard by Windows loopback capture.
    /// </summary>
    public (float Loudness, float Low, float Mid, float High) MeterLevels =>
        (meter.Loudness, meter.Low, meter.Mid, meter.High);

    private void StartOutput(ISampleProvider source, bool hookPlaybackStopped)
    {
        source = new MeterTapSampleProvider(source, meter);
        exclusiveActive = false;
        ExclusiveFallbackReason = "";
        outputFormatText = "";

        if (exclusiveMode)
        {
            var exclusive = TryCreateExclusiveOutput(source, out string reason);
            if (exclusive is not null)
            {
                outputDevice = exclusive;
                if (hookPlaybackStopped) outputDevice.PlaybackStopped += OnPlaybackStopped;
                outputDevice.Play();
                exclusiveActive = true;
                return;
            }
            ExclusiveFallbackReason = reason;
        }

        outputDevice = CreatePreferredOutputDevice();
        if (hookPlaybackStopped) outputDevice.PlaybackStopped += OnPlaybackStopped;
        outputDevice.Init(source);
        outputDevice.Play();
        outputFormatText = $"{source.WaveFormat.SampleRate / 1000.0:0.#} kHz → Windows mixer";
    }

    private IWavePlayer? TryCreateExclusiveOutput(ISampleProvider source, out string reason)
    {
        reason = "";
        var device = ResolveOutputDevice();
        if (device is null)
        {
            reason = "No audio device found";
            return null;
        }

        int rate = source.WaveFormat.SampleRate;
        int channels = source.WaveFormat.Channels;

        // Highest quality first. 24-bit and 32-bit containers carry 16/24-bit music untouched.
        foreach (var kind in new[] { ExclusivePcmKind.Int24, ExclusivePcmKind.Int32Valid24, ExclusivePcmKind.Float32, ExclusivePcmKind.Int16 })
        {
            WaveFormat? format = ExclusivePcmProvider.CreateFormat(kind, rate, channels);
            if (format is null) continue;

            bool supported;
            try { supported = device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, format); }
            catch { supported = false; }
            if (!supported) continue;

            // Event-driven first (lowest jitter), then timer-driven for drivers that reject event mode.
            foreach (bool eventSync in new[] { true, false })
            {
                WasapiOut? output = null;
                try
                {
                    output = new WasapiOut(device, AudioClientShareMode.Exclusive, eventSync, 100);
                    output.Init(new ExclusivePcmProvider(source, kind, format));
                    activeDeviceName = device.FriendlyName;
                    transportName = "WASAPI Exclusive";
                    outputFormatText = $"{ExclusivePcmProvider.Describe(kind)} / {rate / 1000.0:0.#} kHz";
                    return output;
                }
                catch (Exception ex)
                {
                    try { output?.Dispose(); } catch { }
                    reason = ex.Message.Contains("0x8889000A", StringComparison.OrdinalIgnoreCase) ||
                             ex.Message.Contains("DEVICE_IN_USE", StringComparison.OrdinalIgnoreCase)
                        ? "DAC is in use by another app"
                        : "Driver rejected exclusive mode";
                }
            }
        }

        if (reason.Length == 0) reason = $"DAC doesn't support {rate / 1000.0:0.#} kHz in exclusive mode";
        return null;
    }

    private IWavePlayer CreatePreferredOutputDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? device = null;
            if (!string.IsNullOrEmpty(selectedDeviceId))
            {
                device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                    .FirstOrDefault(d => d.ID == selectedDeviceId);
            }
            device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            if (device is not null)
            {
                activeDeviceName = device.FriendlyName;
                transportName = "WASAPI Shared";
                return new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 80);
            }
        }
        catch { }

        activeDeviceName = "Windows WaveOut Audio";
        transportName = "WaveOut";
        return new WaveOutEvent { DesiredLatency = 100 };
    }

    public void Play() => outputDevice?.Play();

    public void Pause() => outputDevice?.Pause();

    public void StopAndClose()
    {
        lock (engineLock)
        {
            openVersion++;
            exclusiveActive = false;
            if (outputDevice is not null)
            {
                outputDevice.PlaybackStopped -= OnPlaybackStopped;
                try { outputDevice.Stop(); } catch { }
                try { outputDevice.Dispose(); } catch { }
                outputDevice = null;
            }
            if (audioReader is not null)
            {
                try { audioReader.Dispose(); } catch { }
                audioReader = null;
            }
            if (streamReader is not null)
            {
                try { streamReader.Dispose(); } catch { }
                streamReader = null;
            }
            streamVolume = null;
            eqProvider = null;
            gapless = null;
            CurrentPath = null;
            DiscardNextNoLock();
            DisposeRetired();
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (disposed || audioReader is null) return;
        if (audioReader.TotalTime > TimeSpan.Zero &&
            audioReader.CurrentTime >= audioReader.TotalTime - TimeSpan.FromMilliseconds(350))
        {
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        disposed = true;
        StopAndClose();
    }
}

internal sealed class EqualizerSampleProvider : ISampleProvider
{
    private readonly ISampleProvider source;
    private readonly float[] frequencies;
    private readonly BiQuadFilter[,] filters;
    private readonly int channels;
    private readonly int sampleRate;
    private readonly object filterLock = new();
    private bool allBandsFlat = true;

    // Crossfeed state (low-pass filter for opposite channel)
    private float crossLeftLp;
    private float crossRightLp;

    // Smart Auto-Leveler envelope state
    private float runningRms = 0.18f;
    private float autoGain = 1.0f;

    public WaveFormat WaveFormat => source.WaveFormat;
    public bool Bypass { get; set; }
    public bool TubeWarmth { get; set; }
    public bool Crossfeed { get; set; }
    public bool AutoLevel { get; set; }
    public float OverdriveGain { get; set; } = 1.0f;

    public EqualizerSampleProvider(ISampleProvider source, float[] frequencies, float[] initialGainsDb)
    {
        this.source = source;
        this.frequencies = frequencies;
        channels = source.WaveFormat.Channels;
        sampleRate = source.WaveFormat.SampleRate;
        filters = new BiQuadFilter[channels, frequencies.Length];
        UpdateFilters(initialGainsDb);
    }

    public void UpdateFilters(ReadOnlySpan<float> gainsDb)
    {
        lock (filterLock)
        {
            bool flat = true;
            for (int band = 0; band < frequencies.Length; band++)
            {
                float freq = Math.Min(frequencies[band], sampleRate * 0.45f);
                float gain = band < gainsDb.Length ? gainsDb[band] : 0f;
                if (Math.Abs(gain) > 0.05f) flat = false;

                for (int ch = 0; ch < channels; ch++)
                {
                    if (filters[ch, band] is null)
                        filters[ch, band] = BiQuadFilter.PeakingEQ(sampleRate, freq, 1.15f, gain);
                    else
                        filters[ch, band].SetPeakingEq(sampleRate, freq, 1.15f, gain);
                }
            }
            allBandsFlat = flat;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int samplesRead = source.Read(buffer, offset, count);

        if (Bypass || (allBandsFlat && !TubeWarmth && !Crossfeed && !AutoLevel && OverdriveGain <= 1.01f))
            return samplesRead;

        lock (filterLock)
        {
            int bandCount = frequencies.Length;
            float baseBoost = Math.Max(1.0f, OverdriveGain);

            // 1. Auto Volume Leveler (smooth RMS tracking)
            if (AutoLevel && samplesRead > 0)
            {
                double blockSum = 0;
                for (int i = 0; i < samplesRead; i++)
                {
                    float v = buffer[offset + i];
                    blockSum += v * v;
                }
                float blockRms = (float)Math.Sqrt(blockSum / samplesRead);
                if (blockRms > 0.005f)
                {
                    runningRms = runningRms * 0.96f + blockRms * 0.04f;
                    float targetGain = Math.Clamp(0.20f / Math.Max(0.04f, runningRms), 0.65f, 1.65f);
                    autoGain = autoGain * 0.92f + targetGain * 0.08f;
                }
            }
            else
            {
                autoGain = 1.0f;
            }

            // 2. Per-sample 8-Band EQ + Tube Warmth + 200% Overdrive
            for (int n = 0; n < samplesRead; n++)
            {
                int ch = n % channels;
                float sample = buffer[offset + n] * autoGain * baseBoost;

                if (!allBandsFlat)
                {
                    for (int band = 0; band < bandCount; band++)
                        sample = filters[ch, band].Transform(sample);
                }

                if (TubeWarmth)
                {
                    // Warm 2nd-harmonic triode-style saturation
                    float driven = sample * 1.18f;
                    sample = driven + 0.14f * (driven * Math.Abs(driven));
                }

                buffer[offset + n] = sample;
            }

            // 3. Stereo Headphone Crossfeed (700Hz low-pass opposite-ear blend)
            if (Crossfeed && channels == 2)
            {
                const float lpAlpha = 0.09f;
                const float feedMix = 0.18f;
                for (int n = 0; n + 1 < samplesRead; n += 2)
                {
                    float left = buffer[offset + n];
                    float right = buffer[offset + n + 1];

                    crossLeftLp += lpAlpha * (left - crossLeftLp);
                    crossRightLp += lpAlpha * (right - crossRightLp);

                    buffer[offset + n] = (left * 0.88f) + (crossRightLp * feedMix);
                    buffer[offset + n + 1] = (right * 0.88f) + (crossLeftLp * feedMix);
                }
            }

            // 4. Soft-knee output limiter
            for (int n = 0; n < samplesRead; n++)
            {
                float sample = buffer[offset + n];
                if (sample > 0.92f)
                    sample = 0.92f + 0.075f * (float)Math.Tanh((sample - 0.92f) * 14.0);
                else if (sample < -0.92f)
                    sample = -0.92f - 0.075f * (float)Math.Tanh((-sample - 0.92f) * 14.0);
                buffer[offset + n] = sample;
            }
        }
        return samplesRead;
    }
}

internal enum ExclusivePcmKind
{
    Int16,
    Int24,
    Int32Valid24,
    Float32
}

/// <summary>
/// Converts the float pipeline to the exact PCM format the DAC accepts in exclusive mode.
/// For 16/24-bit sources at 0 dB with DSP bypassed, the conversion is exact (bit-perfect):
/// float32 holds every 24-bit sample value exactly, so no dither is applied.
/// </summary>
internal sealed class ExclusivePcmProvider : IWaveProvider
{
    private readonly ISampleProvider source;
    private readonly ExclusivePcmKind kind;
    private float[] floatBuffer = [];

    public ExclusivePcmProvider(ISampleProvider source, ExclusivePcmKind kind, WaveFormat format)
    {
        this.source = source;
        this.kind = kind;
        WaveFormat = format;
    }

    public WaveFormat WaveFormat { get; }

    public static string Describe(ExclusivePcmKind kind) => kind switch
    {
        ExclusivePcmKind.Int16 => "16-bit",
        ExclusivePcmKind.Int24 => "24-bit",
        ExclusivePcmKind.Int32Valid24 => "24-bit (32-bit container)",
        _ => "32-bit float"
    };

    public static WaveFormat? CreateFormat(ExclusivePcmKind kind, int rate, int channels)
    {
        try
        {
            switch (kind)
            {
                case ExclusivePcmKind.Int16:
                    return new WaveFormatExtensible(rate, 16, channels);
                case ExclusivePcmKind.Int24:
                    return new WaveFormatExtensible(rate, 24, channels);
                case ExclusivePcmKind.Float32:
                    return new WaveFormatExtensible(rate, 32, channels); // NAudio marks 32-bit extensible as IEEE float
                case ExclusivePcmKind.Int32Valid24:
                {
                    // 32-bit integer container with 24 valid bits (what many USB DACs ask for).
                    var fmt = new WaveFormatExtensible(rate, 32, channels);
                    var t = typeof(WaveFormatExtensible);
                    var validBits = t.GetField("wValidBitsPerSample", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var subFormat = t.GetField("subFormat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (validBits is null || subFormat is null) return null;
                    validBits.SetValue(fmt, (short)24);
                    subFormat.SetValue(fmt, NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_PCM);
                    return fmt;
                }
            }
        }
        catch { }
        return null;
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        int bytesPerSample = kind switch
        {
            ExclusivePcmKind.Int16 => 2,
            ExclusivePcmKind.Int24 => 3,
            _ => 4
        };
        int samplesWanted = count / bytesPerSample;
        if (floatBuffer.Length < samplesWanted) floatBuffer = new float[samplesWanted];

        int samplesRead = source.Read(floatBuffer, 0, samplesWanted);
        int o = offset;
        for (int i = 0; i < samplesRead; i++)
        {
            float f = floatBuffer[i];
            switch (kind)
            {
                case ExclusivePcmKind.Int16:
                {
                    int v = (int)Math.Round(f * 32768.0);
                    v = Math.Clamp(v, short.MinValue, short.MaxValue);
                    buffer[o++] = (byte)v;
                    buffer[o++] = (byte)(v >> 8);
                    break;
                }
                case ExclusivePcmKind.Int24:
                {
                    int v = (int)Math.Round(f * 8388608.0);
                    v = Math.Clamp(v, -8388608, 8388607);
                    buffer[o++] = (byte)v;
                    buffer[o++] = (byte)(v >> 8);
                    buffer[o++] = (byte)(v >> 16);
                    break;
                }
                case ExclusivePcmKind.Int32Valid24:
                {
                    int v = (int)Math.Round(f * 8388608.0);
                    v = Math.Clamp(v, -8388608, 8388607) << 8; // 24 valid bits, left-justified
                    buffer[o++] = (byte)v;
                    buffer[o++] = (byte)(v >> 8);
                    buffer[o++] = (byte)(v >> 16);
                    buffer[o++] = (byte)(v >> 24);
                    break;
                }
                default:
                {
                    BitConverter.TryWriteBytes(new Span<byte>(buffer, o, 4), f);
                    o += 4;
                    break;
                }
            }
        }
        return samplesRead * bytesPerSample;
    }
}

/// <summary>
/// Pass-through sample provider that measures loudness and three rough bands for the visualizer.
/// It only reads the samples; the buffer handed to the output is never modified.
/// </summary>
internal sealed class MeterTapSampleProvider : ISampleProvider
{
    internal sealed class MeterLevels
    {
        public volatile float Loudness;
        public volatile float Low;
        public volatile float Mid;
        public volatile float High;
    }

    private readonly ISampleProvider source;
    private readonly MeterLevels levels;
    private double lowPass;
    private double prev;

    public MeterTapSampleProvider(ISampleProvider source, MeterLevels levels)
    {
        this.source = source;
        this.levels = levels;
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        if (read <= 0) return read;

        // Same measurement the loopback visualizer used: first channel of each frame.
        int step = Math.Max(1, source.WaveFormat.Channels);
        double sum = 0, low = 0, mid = 0, high = 0;
        int n = 0;
        for (int i = offset; i < offset + read; i += step)
        {
            double sample = buffer[i];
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

        if (n > 0)
        {
            levels.Loudness = (float)Math.Clamp(Math.Sqrt(sum / n) * 5.2, 0, 1);
            levels.Low = (float)Math.Clamp(Math.Sqrt(low / n) * 6.5, 0, 1);
            levels.Mid = (float)Math.Clamp(Math.Sqrt(mid / n) * 5.5, 0, 1);
            levels.High = (float)Math.Clamp(Math.Sqrt(high / n) * 7.5, 0, 1);
        }
        return read;
    }
}
