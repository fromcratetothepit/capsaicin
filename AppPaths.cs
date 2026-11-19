using System.IO;

namespace Capsaicin;

/// <summary>Where Capsaicin keeps its library, settings and artwork caches.</summary>
internal static class AppPaths
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>%LocalAppData%\Capsaicin (library.json, CoverCache, ArtistArt).</summary>
    public static readonly string DataDirectory = Path.Combine(LocalAppData, "Capsaicin");

    /// <summary>Folder used by versions released under the old "Strugglz Media" name.</summary>
    private static readonly string LegacyDataDirectory = Path.Combine(LocalAppData, "StrugglzMedia");

    /// <summary>
    /// One-time move of %LocalAppData%\StrugglzMedia to %LocalAppData%\Capsaicin so the library,
    /// liked songs, play counts and cached artwork carry over after the rename.
    /// </summary>
    public static void MigrateLegacyDataFolder()
    {
        try
        {
            if (!Directory.Exists(LegacyDataDirectory)) return;

            if (!Directory.Exists(DataDirectory))
            {
                Directory.Move(LegacyDataDirectory, DataDirectory);
                return;
            }

            // Both exist (e.g. a cache was created first): copy over anything the new folder is missing.
            foreach (string file in Directory.GetFiles(LegacyDataDirectory, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(LegacyDataDirectory, file);
                string target = Path.Combine(DataDirectory, relative);
                if (File.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
        catch
        {
            // Never block startup over a migration problem; the old folder is left untouched.
        }
    }
}
