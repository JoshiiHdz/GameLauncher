using System.Text.Json;
using System.Text.Json.Serialization;
using GameLauncher.Serialization;

namespace GameLauncher.Models;

public sealed class AppSettings
{
    public List<WatchedFolder> WatchedFolders { get; set; } = new();
    public Dictionary<string, GameOverride> Overrides { get; set; } = new();

    /// <summary>See ArtworkConflict's own remarks - a dedup merge where both sides had their own
    /// explicit cover selection records the losing side here instead of silently discarding it.</summary>
    public List<ArtworkConflict> ArtworkConflicts { get; set; } = new();

    /// <summary>A dedup merge where two user identity decisions could not both stand - preserved, never dropped
    /// (design 8.2). Each element is read tolerantly; one we cannot understand is kept verbatim.</summary>
    [JsonConverter(typeof(TolerantIdentityConflictListConverter))]
    public List<IdentityConflict> IdentityConflicts { get; set; } = new();

    /// <summary>Raw identity subtrees the user explicitly replaced ("Clear identity" on a quarantined record).
    /// Written back verbatim and never deleted (design 5.2 item 5).</summary>
    public List<JsonElement> QuarantineArchive { get; set; } = new();

    /// <summary>Forward compatibility: top-level fields a later version adds survive this version's save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
    public bool DetectSteam { get; set; } = true;
    public bool DetectEpic { get; set; } = true;
    public bool DetectGog { get; set; } = true;
    public bool DetectXbox { get; set; } = true;
    public bool DetectEa { get; set; } = true;
    public bool DetectUbisoft { get; set; } = true;
    public bool DetectBattleNet { get; set; } = true;
    public bool DetectRockstar { get; set; } = true;
    public bool DetectAmazonGames { get; set; } = true;

    /// <summary>Show games that were added from a watched folder and belong to no launcher (the sidebar's "No launcher" row).</summary>
    public bool DetectManual { get; set; } = true;

    /// <summary>Drives the user switched off: not searched, and their games are left out of the library until the drive is switched back on.</summary>
    public List<IgnoredDrive> IgnoredDrives { get; set; } = new();

    /// <summary>Also look for games that no launcher installed (repacks, pre-installed or copied folders) on every drive that is switched on.</summary>
    public bool FindGamesWithoutLauncher { get; set; } = true;

    /// <summary>The game folders the last full disk search found, so most scans only re-check them. See DiskGameFinder.</summary>
    public List<string> DiscoveredFolders { get; set; } = new();
    public DateTime? LastDiskSweepUtc { get; set; }

    /// <summary>Which drives that search covered; when this differs from the drives now switched on, the search is due again.</summary>
    public string? DiskSweepSignature { get; set; }

    /// <summary>Left sidebar expanded (labels + launcher switches) vs. collapsed to an icon rail.</summary>
    public bool SidebarExpanded { get; set; } = true;

    /// <summary>Frosted acrylic window backdrop. Costs some GPU while the window is visible
    /// (nothing while minimized), so it's switchable for anyone who wants it truly idle.</summary>
    public bool VibrantBackground { get; set; } = true;

    /// <summary>Get the launcher out of the way when a game starts (hidden to the tray or minimized, see <see cref="MinimizeToTrayWhileGaming"/>) and bring it back
    /// when the game closes. When off, the launcher stays where it is and nothing is put away or restored. On by default - it is what the launcher always did.</summary>
    public bool MinimizeOnGameStart { get; set; } = true;

    /// <summary>Hide to the system tray while a game is running, and come back when it exits.
    /// When off, the launcher just minimizes to the taskbar as before.</summary>
    public bool MinimizeToTrayWhileGaming { get; set; } = true;

    /// <summary>Hide to the system tray when the window's minimize button is pressed, instead of minimizing to the taskbar. Off by default.</summary>
    public bool MinimizeToTrayOnMinimize { get; set; }

    /// <summary>Controller button changes (button name to job name; see ControllerMap). Only what the user changed is stored, so a default can move later without
    /// overriding anyone. Empty means every button is on its default.</summary>
    public Dictionary<string, string> ControllerButtons { get; set; } = new();

    /// <summary>Trim other apps' idle memory just before a game is launched from here (see MemoryOptimizer). Off by default.</summary>
    public bool OptimizeBeforeLaunch { get; set; }

    /// <summary>Keep the screen and PC awake while a game runs, so a game played with a controller (which does not count as activity) is not cut off by the screen sleeping.
    /// On by default: it asks Windows for nothing it will not give back the moment the game ends.</summary>
    public bool KeepAwakeWhilePlaying { get; set; } = true;

    /// <summary>The ids of the game tweaks (see GameTweakCatalog) to apply every time a game is launched from here. Empty by default: nothing is applied unasked.</summary>
    public List<string> GameTweaksOnLaunch { get; set; } = new();

    /// <summary>Game tweak values to put back, written to disk BEFORE each value is changed ("tweak|key|name" to the original, or "&lt;missing&gt;"), so a crash or power
    /// cut cannot leave a setting changed: the next start restores it. PC-specific, never exported in a backup.</summary>
    public Dictionary<string, string> GameTweakUndo { get; set; } = new();

    /// <summary>What each tweak wrote ("tweak|key|name" to the value), so a value the person changed since is not overwritten by the restore.</summary>
    public Dictionary<string, string> GameTweakApplied { get; set; } = new();

    /// <summary>Focus play: while a game launched from here runs, use a high performance power plan, then put the old one back. Off by default.</summary>
    public bool FocusPlay { get; set; }

    /// <summary>Focus play leaves the power plan alone while the PC runs on battery. On by default.</summary>
    public bool FocusPlayOnlyWhenPluggedIn { get; set; } = true;

    /// <summary>The plan to put back, written to disk BEFORE Focus play switches, so a crash or power cut cannot strand the PC on the fast plan
    /// (the next start restores it). Null when no switch is in force. PC-specific, never exported in a backup.</summary>
    public string? FocusPlayRestorePlan { get; set; }

    /// <summary>The plan Focus play switched to; the restore only happens if the PC is still on it.</summary>
    public string? FocusPlayAppliedPlan { get; set; }

    /// <summary>A "Axis Focus play" plan made here on a PC that had no high performance plan, kept so it is reused rather than made again.</summary>
    public string? FocusPlayOwnPlan { get; set; }

    /// <summary>Ctrl+Alt+Space from anywhere brings the launcher forward with the command palette open. On by default.</summary>
    public bool GlobalHotkeyEnabled { get; set; } = true;

    /// <summary>Writes to the log when Windows shows its busy pointer over the launcher, with what the launcher did just before (BusyCursorWatch). On by default; it
    /// only reads, a few times a second, and only while the window is in view.</summary>
    public bool BusyCursorLog { get; set; } = true;

    public bool TrackExternalGames { get; set; } = true;
    public bool StartWithWindows { get; set; }

    /// <summary>True only for the load that found no settings file at all - the very first run on this PC. Never saved. It is what
    /// lets a first run switch "Start with Windows" on by default without ever overriding a choice someone already made.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsFreshInstall { get; set; }

    /// <summary>Open the launcher maximized. On by default; Settings > General can turn it off.</summary>
    public bool StartMaximized { get; set; } = true;

    /// <summary>The look of the launcher: "Axis" (the default), "ConsoleTile" or "ConsoleRibbon". Unknown values mean Axis.</summary>
    public string AppearanceTheme { get; set; } = "Axis";

    /// <summary>Which sidebar sections are open (an accordion): Tools, Launchers and Drives. Remembered between runs.</summary>
    public bool SidebarToolsExpanded { get; set; } = true;
    public bool SidebarLaunchersExpanded { get; set; } = true;
    public bool SidebarDrivesExpanded { get; set; } = true;

    /// <summary>
    /// Optional SteamGridDB API key (steamgriddb.com/profile/preferences/api). When set, cover art
    /// for non-Steam games is fetched from SteamGridDB instead of falling back to the exe icon.
    /// </summary>
    public string? SteamGridDbApiKey { get; set; }

    /// <summary>
    /// Optional IGDB Client ID (a Twitch Developer application - dev.twitch.tv/console/apps): the user's OWN
    /// application, used instead of the project's IGDB relay. It counts only together with the secret in
    /// IgdbCredentialStore - see IgdbAccess.Resolve: a lone id is ignored, never combined with anything.
    ///
    /// With no complete pair of their own, users reach IGDB through the project's relay (DefaultIgdbRelay), which keeps the shared
    /// Twitch credentials on its own server - no secret ships in the launcher, and nobody has to sign up for anything.
    ///
    /// The matching Client SECRET is deliberately NOT a field here - see IgdbCredentialStore's own
    /// remarks for why a plain settings field was a real, confirmed plaintext-storage gap (settings.json,
    /// its temp file, and its backup all inherit whatever this class serializes). It lives OS-protected,
    /// outside this file, in IgdbCredentialStore instead. With no complete user pair and no relay in the build,
    /// IGDB is skipped entirely and resolution falls straight to SteamGridDB.
    /// </summary>
    public string? IgdbClientId { get; set; }

    /// <summary>Check GitHub for a newer release on startup. Off just skips the check entirely -
    /// UpdateService.CheckForUpdateAsync is never called, not merely ignored.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Logging-only trial of GameWindowTracker (see its own remarks) as a PREFERRED exit signal
    /// alongside GameSessionWatcher's real, authoritative process-exit tracking - off by default, no UI
    /// toggle yet (hand-edit settings.json to enable for a validation session). NEVER changes what
    /// actually restores the window, cancels process monitoring, or clears running state, regardless of
    /// this setting - see GameSessionOrchestrator/GameWindowObserver.
    /// </summary>
    public bool EnableWindowExitDiagnostics { get; set; }
}
