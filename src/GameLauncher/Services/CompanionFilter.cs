using System.IO;
using GameLauncher.Models;

namespace GameLauncher.Services;

/// <summary>
/// Drops the extras that ship beside a game and look like games to a folder scan - a digital artbook, a soundtrack player, an
/// adventure guide, a benchmark - without knowing any of their names. They are recognised only by how the user's OWN folders are laid out:
///  1. several folders found for one title sit in the same parent folder (the title folder, e.g. "ELDEN RING\Game", "ELDEN RING\Extras");
///  2. one of them has an exe named exactly like that title folder - the game itself;
///  3. the other's exe is the title plus more words ("ELDEN RING Adventure Guide") - it belongs to the title, it is not the title;
///  4. and it is a small fraction of the game's size on disk.
/// All four must hold, so a franchise folder holding several real games of similar size ("Resident Evil\RE2", "Resident Evil\RE Village")
/// and a library folder holding unrelated games are never touched. Only entries without a launcher (<see cref="GameSource.Manual"/>) are
/// considered; a launcher's own list is never second-guessed.
/// </summary>
public static class CompanionFilter
{
    /// <summary>The game must be at least this many times larger than the extra for the extra to be dropped.</summary>
    internal const int MinSizeRatio = 10;

    /// <summary>Removes the extras from <paramref name="games"/> (in place) and returns them, so the caller can log what was dropped.</summary>
    public static List<(GameEntry Extra, GameEntry Game)> Remove(List<GameEntry> games, CancellationToken ct = default)
    {
        var removed = new List<(GameEntry, GameEntry)>();

        var groups = games
            .Where(g => g.Source == GameSource.Manual && !string.IsNullOrWhiteSpace(g.InstallDir))
            .GroupBy(g => Path.GetDirectoryName(g.InstallDir.TrimEnd('\\', '/')) ?? "", StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Key.Length > 0 && group.Count() > 1);

        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var title = Collapse(Path.GetFileName(group.Key.TrimEnd('\\', '/')));
            if (title.Length < 3)
                continue; // a drive root or a one-letter folder says nothing about a title

            var main = group.FirstOrDefault(g => Collapse(Path.GetFileNameWithoutExtension(g.ExecutablePath)) == title);
            if (main is null)
                continue;

            foreach (var other in group)
            {
                if (ReferenceEquals(other, main) || !IsTitlePlusMoreWords(Path.GetFileNameWithoutExtension(other.ExecutablePath), title))
                    continue;

                if (IsMuchSmaller(other.InstallDir, main.InstallDir, ct))
                    removed.Add((other, main));
            }
        }

        foreach (var (extra, _) in removed)
            games.Remove(extra);

        return removed;
    }

    /// <summary>True when the exe name, ignoring case, spacing and symbols, starts with or contains the title and says more than it.</summary>
    internal static bool IsTitlePlusMoreWords(string exeName, string collapsedTitle)
    {
        var name = Collapse(exeName);
        return name.Length > collapsedTitle.Length && name.Contains(collapsedTitle, StringComparison.Ordinal);
    }

    /// <summary>Lowercase letters and digits only, so "ELDEN RING™" and "eldenring" compare equal.</summary>
    internal static string Collapse(string? text) =>
        new((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static bool IsMuchSmaller(string smallDir, string bigDir, CancellationToken ct)
    {
        var small = SizeOf(smallDir, long.MaxValue, ct);
        if (small <= 0)
            return false;

        // Stops counting as soon as the big folder passes the bar, so a 70 GB game is not walked to the end.
        return SizeOf(bigDir, small * MinSizeRatio, ct) >= small * MinSizeRatio;
    }

    /// <summary>Total file size under the folder, counting stops once it reaches <paramref name="stopAt"/>. Unreadable parts count as zero.</summary>
    internal static long SizeOf(string folder, long stopAt, CancellationToken ct)
    {
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         IgnoreInaccessible = true,
                         AttributesToSkip = FileAttributes.ReparsePoint,
                     }))
            {
                ct.ThrowIfCancellationRequested();
                total += file.Length;
                if (total >= stopAt)
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return total;
    }
}
