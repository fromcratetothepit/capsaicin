using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Capsaicin;

/// <summary>
/// Downloads and keeps poster images for the Jellyfin poster grid (MediaEntry.Poster).
/// Images are decoded small (DecodePixelWidth) so a few hundred posters stay light on memory.
/// Kept outside MediaEntry because MediaEntry is a record: a cached field there would change its equality.
/// Must be used from the UI thread (WPF bindings call it there).
/// </summary>
internal static class PosterCache
{
    private const int DecodeWidth = 220;
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.Ordinal);

    public static ImageSource? Get(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (Cache.TryGetValue(url, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(url, UriKind.Absolute);
            bitmap.DecodePixelWidth = DecodeWidth;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.EndInit(); // http(s) images download in the background; the card shows the placeholder until then
            image = bitmap;
        }
        catch
        {
            image = null; // bad link or no image: the card keeps its placeholder
        }

        Cache[url] = image;
        return image;
    }

    public static void Clear() => Cache.Clear();
}
