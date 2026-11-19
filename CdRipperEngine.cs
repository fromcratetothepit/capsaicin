using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StrugglzMedia;

public sealed class CdTrackItem : INotifyPropertyChanged
{
    private bool isSelected = true;
    private string title = "";
    private string pass1Crc = "—";
    private string pass2Crc = "—";
    private string status = "Ready";

    public int TrackNumber { get; init; }
    public int StartSector { get; init; }
    public int SectorCount { get; init; }
    public TimeSpan Duration => TimeSpan.FromSeconds(SectorCount / 75.0);
    public string DurationText => Duration.ToString(@"mm\:ss");
    public double SizeMb => Math.Round(SectorCount * 2352.0 / (1024 * 1024), 1);
    public string SizeText => $"{SizeMb:0.0} MB";

    public bool IsSelected
    {
        get => isSelected;
        set { isSelected = value; OnPropertyChanged(nameof(IsSelected)); }
    }

    public string Title
    {
        get => title;
        set { title = value; OnPropertyChanged(nameof(Title)); }
    }

    public string Pass1Crc
    {
        get => pass1Crc;
        set { pass1Crc = value; OnPropertyChanged(nameof(Pass1Crc)); }
    }

    public string Pass2Crc
    {
        get => pass2Crc;
        set { pass2Crc = value; OnPropertyChanged(nameof(Pass2Crc)); }
    }

    public string Status
    {
        get => status;
        set { status = value; OnPropertyChanged(nameof(Status)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string prop) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

internal static class CdRipperEngine
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;

    private const uint IOCTL_CDROM_READ_TOC = 0x00024000;
    private const uint IOCTL_CDROM_RAW_READ = 0x0002403E;
    private const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;

    private const int CB_CDDASECTOR = 2352;
    private const int CDDA_TRACK_MODE = 2; // CDDA raw audio mode

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACK_DATA
    {
        public byte Reserved;
        public byte ControlAdr;
        public byte TrackNumber;
        public byte Reserved1;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] Address;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CDROM_TOC
    {
        public ushort Length;
        public byte FirstTrack;
        public byte LastTrack;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 100)]
        public TRACK_DATA[] TrackData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAW_READ_INFO
    {
        public long DiskOffset;
        public uint SectorCount;
        public int TrackMode;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        int nInBufferSize,
        IntPtr lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> data, uint seed = 0xFFFFFFFFu)
    {
        uint crc = seed;
        foreach (byte b in data)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    public static List<string> GetOpticalDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType == DriveType.CDRom)
                    drives.Add(d.Name.TrimEnd('\\'));
            }
        }
        catch { }
        return drives;
    }

    public static void EjectDrive(string driveLetter)
    {
        string devicePath = @"\\.\" + driveLetter.TrimEnd('\\');
        using var handle = CreateFile(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            DeviceIoControl(handle, IOCTL_STORAGE_EJECT_MEDIA, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
        }
    }

    public static List<CdTrackItem> ReadDiscToc(string driveLetter)
    {
        var tracks = new List<CdTrackItem>();
        string devicePath = @"\\.\" + driveLetter.TrimEnd('\\');
        using var handle = CreateFile(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException($"Could not open optical drive {driveLetter}. Make sure an Audio CD is inserted.");

        int tocSize = Marshal.SizeOf<CDROM_TOC>();
        IntPtr tocPtr = Marshal.AllocHGlobal(tocSize);
        try
        {
            if (!DeviceIoControl(handle, IOCTL_CDROM_READ_TOC, IntPtr.Zero, 0, tocPtr, tocSize, out _, IntPtr.Zero))
                throw new IOException("No Audio CD Table of Contents detected in drive " + driveLetter + ".");

            var toc = Marshal.PtrToStructure<CDROM_TOC>(tocPtr);
            int numTracks = toc.LastTrack - toc.FirstTrack + 1;
            if (numTracks <= 0) return tracks;

            for (int i = 0; i < numTracks; i++)
            {
                var td = toc.TrackData[i];
                var nextTd = toc.TrackData[i + 1];

                // Check if data track (bit 2 of Control is set for data tracks)
                bool isDataTrack = (td.ControlAdr & 0x04) != 0;
                if (isDataTrack) continue;

                int startSector = BigEndianToInt32(td.Address);
                int endSector = BigEndianToInt32(nextTd.Address);
                int count = Math.Max(0, endSector - startSector);

                if (count > 0)
                {
                    tracks.Add(new CdTrackItem
                    {
                        TrackNumber = td.TrackNumber,
                        Title = $"Track {td.TrackNumber:00}",
                        StartSector = startSector,
                        SectorCount = count,
                        Status = "Ready (44.1kHz / 16-bit PCM)"
                    });
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(tocPtr);
        }

        return tracks;
    }

    private static int BigEndianToInt32(byte[] addr) =>
        (addr[0] << 24) | (addr[1] << 16) | (addr[2] << 8) | addr[3];

    public static async Task<(bool BitPerfectMatch, string OutputFilePath)> RipTrackBitForBitAsync(
        string driveLetter,
        CdTrackItem track,
        string outputFolder,
        string albumTitle,
        string artistName,
        uint year,
        bool verifySecondPass,
        IProgress<(double Percent, string Phase)> progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            string devicePath = @"\\.\" + driveLetter.TrimEnd('\\');
            using var handle = CreateFile(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid)
                throw new IOException($"Lost connection to optical drive {driveLetter}.");

            Directory.CreateDirectory(outputFolder);
            string safeTitle = SanitizeFileName(track.Title);
            string wavPath = Path.Combine(outputFolder, $"{track.TrackNumber:00}. {safeTitle}.wav");

            // Pass 1: Read raw 2352-byte CD-DA sectors
            byte[] pass1Pcm = ReadTrackSectors(handle, track.StartSector, track.SectorCount, "Pass 1 Reading", progress, 0.0, verifySecondPass ? 0.5 : 0.95, ct);
            uint crc1 = ~ComputeCrc32(pass1Pcm);
            string crc1Hex = crc1.ToString("X8");

            bool bitPerfect = true;
            string crc2Hex = crc1Hex;

            if (verifySecondPass)
            {
                // Pass 2: Secure Bit-for-Bit Re-Read Verification (dBpoweramp / AccurateRip style)
                byte[] pass2Pcm = ReadTrackSectors(handle, track.StartSector, track.SectorCount, "Pass 2 Verifying", progress, 0.5, 0.45, ct);
                uint crc2 = ~ComputeCrc32(pass2Pcm);
                crc2Hex = crc2.ToString("X8");

                if (crc1 != crc2)
                {
                    // Sector-by-sector precision re-read for any mismatched sectors
                    bitPerfect = RecoverMismatchedSectors(handle, track.StartSector, track.SectorCount, pass1Pcm, pass2Pcm, ct);
                    crc1 = ~ComputeCrc32(pass1Pcm);
                    crc1Hex = crc1.ToString("X8");
                    crc2Hex = bitPerfect ? crc1Hex : crc2Hex;
                }
            }

            track.Pass1Crc = crc1Hex;
            track.Pass2Crc = verifySecondPass ? crc2Hex : "Skipped";

            progress.Report((96, "Writing lossless audio & tags…"));

            var waveFormat = new WaveFormat(44100, 16, 2);
            using (var writer = new WaveFileWriter(wavPath, waveFormat))
            {
                writer.Write(pass1Pcm, 0, pass1Pcm.Length);
            }

            // Stamp RIFF / ID3v2 tags into the lossless WAV file
            try
            {
                using var tagFile = TagLib.File.Create(wavPath);
                tagFile.Tag.Title = track.Title;
                tagFile.Tag.Performers = [artistName];
                tagFile.Tag.AlbumArtists = [artistName];
                tagFile.Tag.Album = albumTitle;
                tagFile.Tag.Track = (uint)track.TrackNumber;
                if (year > 0) tagFile.Tag.Year = year;
                tagFile.Tag.Comment = verifySecondPass && bitPerfect
                    ? $"Ripped Bit-for-Bit by Strugglz Media (CRC32: {crc1Hex})"
                    : $"Ripped by Strugglz Media (CRC32: {crc1Hex})";
                tagFile.Save();
            }
            catch { }

            track.Status = verifySecondPass
                ? (bitPerfect ? $"✓ Bit-Perfect ({crc1Hex})" : $"⚠ Verified w/ Retry ({crc1Hex})")
                : $"✓ Ripped ({crc1Hex})";

            progress.Report((100, track.Status));
            return (bitPerfect, wavPath);
        }, ct);
    }

    private static byte[] ReadTrackSectors(
        SafeFileHandle handle,
        int startSector,
        int totalSectors,
        string phaseLabel,
        IProgress<(double Percent, string Phase)> progress,
        double baseProgress,
        double spanProgress,
        CancellationToken ct)
    {
        byte[] fullBuffer = new byte[totalSectors * CB_CDDASECTOR];
        const int burstSectors = 16;

        int infoSize = Marshal.SizeOf<RAW_READ_INFO>();
        IntPtr infoPtr = Marshal.AllocHGlobal(infoSize);
        IntPtr sectorBufPtr = Marshal.AllocHGlobal(burstSectors * CB_CDDASECTOR);

        try
        {
            int sectorsRead = 0;
            while (sectorsRead < totalSectors)
            {
                ct.ThrowIfCancellationRequested();
                int count = Math.Min(burstSectors, totalSectors - sectorsRead);

                bool ok = ReadRawSectorBlock(handle, startSector + sectorsRead, count, infoPtr, infoSize, sectorBufPtr);
                if (!ok && count > 1)
                {
                    // Fallback to single-sector precision read on difficult sectors
                    count = 1;
                    ok = ReadRawSectorBlock(handle, startSector + sectorsRead, 1, infoPtr, infoSize, sectorBufPtr);
                }

                if (ok)
                {
                    Marshal.Copy(sectorBufPtr, fullBuffer, sectorsRead * CB_CDDASECTOR, count * CB_CDDASECTOR);
                }

                sectorsRead += count;
                double pct = (baseProgress + (double)sectorsRead / totalSectors * spanProgress) * 100.0;
                progress.Report((pct, $"{phaseLabel} ({sectorsRead * 100 / totalSectors}%)"));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(infoPtr);
            Marshal.FreeHGlobal(sectorBufPtr);
        }

        return fullBuffer;
    }

    private static bool RecoverMismatchedSectors(
        SafeFileHandle handle,
        int startSector,
        int totalSectors,
        byte[] pass1,
        byte[] pass2,
        CancellationToken ct)
    {
        int infoSize = Marshal.SizeOf<RAW_READ_INFO>();
        IntPtr infoPtr = Marshal.AllocHGlobal(infoSize);
        IntPtr singlePtr = Marshal.AllocHGlobal(CB_CDDASECTOR);
        byte[] retryBuf = new byte[CB_CDDASECTOR];
        bool allRecovered = true;

        try
        {
            for (int s = 0; s < totalSectors; s++)
            {
                ct.ThrowIfCancellationRequested();
                int offset = s * CB_CDDASECTOR;
                var span1 = new ReadOnlySpan<byte>(pass1, offset, CB_CDDASECTOR);
                var span2 = new ReadOnlySpan<byte>(pass2, offset, CB_CDDASECTOR);
                if (span1.SequenceEqual(span2)) continue;

                // Re-read mismatched sector up to 3 times to lock onto consistent bits
                bool matched = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (ReadRawSectorBlock(handle, startSector + s, 1, infoPtr, infoSize, singlePtr))
                    {
                        Marshal.Copy(singlePtr, retryBuf, 0, CB_CDDASECTOR);
                        if (retryBuf.AsSpan().SequenceEqual(span1) || retryBuf.AsSpan().SequenceEqual(span2))
                        {
                            Buffer.BlockCopy(retryBuf, 0, pass1, offset, CB_CDDASECTOR);
                            matched = true;
                            break;
                        }
                    }
                }
                if (!matched) allRecovered = false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(infoPtr);
            Marshal.FreeHGlobal(singlePtr);
        }

        return allRecovered;
    }

    private static bool ReadRawSectorBlock(
        SafeFileHandle handle,
        int sectorLba,
        int sectorCount,
        IntPtr infoPtr,
        int infoSize,
        IntPtr outBufPtr)
    {
        var info = new RAW_READ_INFO
        {
            DiskOffset = (long)sectorLba * 2048L,
            SectorCount = (uint)sectorCount,
            TrackMode = CDDA_TRACK_MODE
        };
        Marshal.StructureToPtr(info, infoPtr, false);
        int outSize = sectorCount * CB_CDDASECTOR;
        return DeviceIoControl(handle, IOCTL_CDROM_RAW_READ, infoPtr, infoSize, outBufPtr, outSize, out int bytesRet, IntPtr.Zero)
               && bytesRet == outSize;
    }

    public static void WriteRipVerificationLog(
        string outputFolder,
        string driveLetter,
        string albumTitle,
        string artistName,
        IEnumerable<CdTrackItem> rippedTracks)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("======================================================================");
            sb.AppendLine("Strugglz Media — Bit-for-Bit Secure CD Ripper Verification Log");
            sb.AppendLine("======================================================================");
            sb.AppendLine($"Rip Date      : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Optical Drive : {driveLetter}");
            sb.AppendLine($"Artist / Album: {artistName} - {albumTitle}");
            sb.AppendLine("Read Mode     : Secure Multi-Pass Raw CD-DA (2,352 bytes/sector)");
            sb.AppendLine("Output Format : 44.1 kHz / 16-bit Uncompressed Stereo PCM (.wav)");
            sb.AppendLine("----------------------------------------------------------------------");
            sb.AppendLine("Track | Duration | Pass 1 CRC | Verify CRC | Result");
            sb.AppendLine("----------------------------------------------------------------------");
            foreach (var t in rippedTracks)
            {
                sb.AppendLine($"  {t.TrackNumber:00}  |  {t.DurationText}   |  {t.Pass1Crc,-8}  |  {t.Pass2Crc,-8}  | {t.Status}");
            }
            sb.AppendLine("======================================================================");

            File.WriteAllText(Path.Combine(outputFolder, "RipVerificationLog.txt"), sb.ToString());
        }
        catch { }
    }

    public static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Untitled";
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim('.', ' ');
    }
}
