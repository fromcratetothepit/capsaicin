using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StrugglzMedia;

public sealed record SubtitleCue(TimeSpan Start, TimeSpan End, string Text);

internal static class VideoCinemaEngine
{
    private static readonly Regex SrtTimeLine = new(
        @"(?<sH>\d{1,2}):(?<sM>\d{2}):(?<sS>\d{2})[,.](?<sMs>\d{1,3})\s*-->\s*(?<eH>\d{1,2}):(?<eM>\d{2}):(?<eS>\d{2})[,.](?<eMs>\d{1,3})",
        RegexOptions.Compiled);

    private static readonly Regex HtmlTags = new(@"<[^>]+>", RegexOptions.Compiled);

    public static string? FindCompanionSubtitleFile(string mediaFilePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(mediaFilePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

            string stem = Path.GetFileNameWithoutExtension(mediaFilePath);
            string[] candidates =
            [
                Path.Combine(dir, stem + ".srt"),
                Path.Combine(dir, stem + ".en.srt"),
                Path.Combine(dir, stem + ".eng.srt"),
                Path.Combine(dir, stem + ".vtt"),
                Path.Combine(dir, stem + ".en.vtt")
            ];

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
        }
        catch { }
        return null;
    }

    public static List<SubtitleCue> ParseSubtitleFile(string subtitlePath)
    {
        var cues = new List<SubtitleCue>();
        try
        {
            if (!File.Exists(subtitlePath)) return cues;
            string raw = File.ReadAllText(subtitlePath);
            string[] blocks = Regex.Split(raw.Replace("\r\n", "\n"), @"\n\s*\n");

            foreach (var block in blocks)
            {
                var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) continue;

                int timeIdx = -1;
                Match? timeMatch = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    var m = SrtTimeLine.Match(lines[i]);
                    if (m.Success)
                    {
                        timeIdx = i;
                        timeMatch = m;
                        break;
                    }
                }

                if (timeIdx < 0 || timeMatch is null || timeIdx + 1 >= lines.Length) continue;

                TimeSpan start = ParseTime(
                    timeMatch.Groups["sH"].Value,
                    timeMatch.Groups["sM"].Value,
                    timeMatch.Groups["sS"].Value,
                    timeMatch.Groups["sMs"].Value);

                TimeSpan end = ParseTime(
                    timeMatch.Groups["eH"].Value,
                    timeMatch.Groups["eM"].Value,
                    timeMatch.Groups["eS"].Value,
                    timeMatch.Groups["eMs"].Value);

                var textLines = lines[(timeIdx + 1)..]
                    .Select(l => HtmlTags.Replace(l, "").Trim())
                    .Where(l => l.Length > 0);
                string text = string.Join(Environment.NewLine, textLines);
                if (!string.IsNullOrEmpty(text))
                {
                    cues.Add(new SubtitleCue(start, end, text));
                }
            }
        }
        catch { }
        return cues.OrderBy(c => c.Start).ToList();
    }

    private static TimeSpan ParseTime(string h, string m, string s, string ms)
    {
        int hours = int.Parse(h, CultureInfo.InvariantCulture);
        int mins = int.Parse(m, CultureInfo.InvariantCulture);
        int secs = int.Parse(s, CultureInfo.InvariantCulture);
        int millis = int.Parse(ms.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);
        return new TimeSpan(0, hours, mins, secs, millis);
    }

    public static string GetActiveSubtitle(IReadOnlyList<SubtitleCue> cues, TimeSpan currentPosition, double offsetSeconds)
    {
        if (cues.Count == 0) return "";
        TimeSpan shifted = currentPosition - TimeSpan.FromSeconds(offsetSeconds);
        for (int i = 0; i < cues.Count; i++)
        {
            var c = cues[i];
            if (shifted >= c.Start && shifted <= c.End)
                return c.Text;
            if (c.Start > shifted)
                break;
        }
        return "";
    }

    public static string? SaveVisualSnapshot(FrameworkElement element, string titleHint)
    {
        try
        {
            int width = Math.Max(320, (int)Math.Round(element.ActualWidth));
            int height = Math.Max(200, (int)Math.Round(element.ActualHeight));

            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(element);

            string picturesDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "Capsaicin Snapshots");
            Directory.CreateDirectory(picturesDir);

            string safeHint = CdRipperEngine.SanitizeFileName(titleHint);
            if (safeHint.Length > 36) safeHint = safeHint[..36];
            string fileName = $"Capsaicin_{safeHint}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            string fullPath = Path.Combine(picturesDir, fileName);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(fullPath);
            encoder.Save(fs);
            return fullPath;
        }
        catch
        {
            return null;
        }
    }
}
