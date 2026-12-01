using System.IO;
using System.Text.RegularExpressions;
using GameLauncher.Models;

namespace GameLauncher.Services;

/// <summary>
/// Tells whether a game's own launcher is busy updating it, read from the launcher's own record of the game - never guessed from time. A game that updates
/// before it starts has no process to follow, so the launch watch waits for as long as this says the update is going on instead of giving up on a fixed clock.
/// Only Steam records this in a file we can read; every other launcher has no signal here and keeps the plain waiting limit.
/// </summary>
public static partial class LauncherUpdateSignal
{
    // Steam's app-state bits (the "StateFlags" in appmanifest_N.acf). "Update required" alone (2) is not counted: the game is only waiting for the
    // update to begin, and Steam starts it as part of Play. These are the bits that mean work is happening on the game's files right now.
    private const long UpdateRunning = 256;
    private const long UpdateStarted = 1024;
    private const long Uninstalling = 2048;
    private const long BackupRunning = 4096;
    private const long Reconfiguring = 65536;
    private const long Validating = 131072;
    private const long AddingFiles = 262144;
    private const long Preallocating = 524288;
    private const long Downloading = 1048576;
    private const long Staging = 2097152;
    private const long Committing = 4194304;

    private const long WorkingMask = UpdateRunning | UpdateStarted | BackupRunning | Reconfiguring | Validating | AddingFiles | Preallocating
        | Downloading | Staging | Committing;

    /// <summary>True when the state flags say Steam is working on the game's files (downloading, staging, validating, ...).</summary>
    internal static bool IsSteamWorking(long stateFlags) => (stateFlags & WorkingMask) != 0 && (stateFlags & Uninstalling) == 0;

    /// <summary>The state flags in an appmanifest file's text, or null when there are none.</summary>
    internal static long? ReadStateFlags(string manifestText) =>
        StateFlagsRegex().Match(manifestText) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var flags) ? flags : null;

    /// <summary>A function that says whether the game's launcher is updating it right now, or null when this game's launcher gives no such signal.
    /// Cheap enough to call every couple of seconds; never throws.</summary>
    public static Func<bool>? For(GameEntry game)
    {
        if (game.Source != GameSource.Steam || !game.Id.StartsWith("steam-", StringComparison.Ordinal))
            return null;

        var appId = game.Id["steam-".Length..];
        var steamApps = Path.GetDirectoryName(Path.GetDirectoryName(game.InstallDir.TrimEnd('\\', '/')));
        if (string.IsNullOrEmpty(steamApps))
            return null;

        var manifest = Path.Combine(steamApps, $"appmanifest_{appId}.acf");
        return () =>
        {
            try
            {
                return File.Exists(manifest) && ReadStateFlags(File.ReadAllText(manifest)) is { } flags && IsSteamWorking(flags);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false; // Steam has the file open for a moment: not an answer either way
            }
        };
    }

    [GeneratedRegex("\"StateFlags\"\\s*\"(\\d+)\"")]
    private static partial Regex StateFlagsRegex();
}
