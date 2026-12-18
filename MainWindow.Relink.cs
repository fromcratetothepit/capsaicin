using System.IO;

namespace Capsaicin;

// Renamed files: when a song's file is gone (renamed by a tag editor, tidied up in Explorer...),
// re-check that one folder, swap the old entries for the files that are there now, and keep
// likes, play counts, resume points and artist tags with the matching new file.
public partial class MainWindow
{
    /// <summary>
    /// Re-syncs the folder of <paramref name="missing"/> with what's on disk.
    /// Returns the new entry for the same song (matched by track number, then title), or null.
    /// </summary>
    private MediaEntry? RelinkRenamedFiles(MediaEntry missing)
    {
        try
        {
            string? dir = Path.GetDirectoryName(missing.Source);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

            bool InDir(MediaEntry e) =>
                !e.IsRemote && string.Equals(Path.GetDirectoryName(e.Source), dir, StringComparison.OrdinalIgnoreCase);

            var known = allEntries.Where(InDir).ToList();
            var knownPaths = new HashSet<string>(known.Select(k => k.Source), StringComparer.OrdinalIgnoreCase);
            var gone = known.Where(k => !File.Exists(k.Source)).ToList();
            var added = Directory.EnumerateFiles(dir)
                .Where(p => MediaEntry.IsValidMediaFile(p, extensions) && !knownPaths.Contains(p))
                .Select(p => new MediaEntry(Path.GetFileName(p), p))
                .ToList();
            if (gone.Count == 0 && added.Count == 0) return null;

            MediaEntry? replacementForMissing = null;
            var unmatched = new List<MediaEntry>(added);

            foreach (var old in gone)
            {
                var match =
                    (old.TrackNumber.Length > 0 ? unmatched.FirstOrDefault(a => a.TrackNumber == old.TrackNumber) : null) ??
                    unmatched.FirstOrDefault(a => string.Equals(a.DisplayTitle, old.DisplayTitle, StringComparison.OrdinalIgnoreCase));

                int index = IndexOfEntry(old);
                if (match is not null)
                {
                    unmatched.Remove(match);
                    CarryOverSongData(old, match);
                    if (index >= 0) allEntries[index] = match;
                    if (ReferenceEquals(old, missing)) replacementForMissing = match;
                }
                else if (index >= 0)
                {
                    allEntries.RemoveAt(index);
                }
                partyQueue.Remove(old);
            }

            // Brand-new files in that folder go next to their album.
            if (unmatched.Count > 0)
            {
                int at = allEntries.FindLastIndex(InDir);
                allEntries.InsertRange(at >= 0 ? at + 1 : allEntries.Count, unmatched);
            }

            RebuildGroups();
            RefreshLibrary();
            SaveLibraryStateInBackground();
            SetScanStatus($"Updated renamed files in \"{Path.GetFileName(dir)}\": {gone.Count} old, {added.Count} found.");
            return replacementForMissing;
        }
        catch
        {
            return null;
        }
    }

    private void CarryOverSongData(MediaEntry from, MediaEntry to)
    {
        string a = from.Source, b = to.Source;

        if (likedPaths.Remove(a)) { likedPaths.Add(b); to.IsLiked = true; }
        if (playCounts.Remove(a, out int plays)) playCounts[b] = plays;
        if (resumePositions.Remove(a, out double sec)) resumePositions[b] = sec;
        if (tagArtists.Remove(a, out var artist)) { tagArtists[b] = artist; to.TagArtist = artist; }

        int r = recentPaths.FindIndex(p => string.Equals(p, a, StringComparison.OrdinalIgnoreCase));
        if (r >= 0) recentPaths[r] = b;
    }
}
