using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GameLauncher.Models;

public sealed partial class GameEntry : ObservableObject
{
    public required string Id { get; init; }

    private string _name = "";
    private string? _detectedTitle;

    /// <summary>The DISPLAY name: the scanner's detected title until a custom name is overlaid on it. Mutable, and
    /// the only name a user ever sees or edits.</summary>
    public required string Name
    {
        get => _name;
        // The FIRST assignment (every scanner creates the entry with the title it detected) is captured as
        // DetectedTitle and never changes again, so overlaying a custom name later cannot reach a provider.
        set { _name = value; _detectedTitle ??= value; }
    }

    /// <summary>What the scanner actually detected, immutable after construction and never a user's custom name
    /// (design I7). Every provider search is built from this - never from Name.</summary>
    public string DetectedTitle => _detectedTitle ?? _name;
    public required string ExecutablePath { get; init; }
    public required string InstallDir { get; init; }
    /// <summary>Which launcher the game belongs to. Set by the scan that found it; a game found by watching a folder can be handed to the
    /// launcher its folder shows (LauncherMarkers) once the scan has merged duplicates - which is why it can change after creation.</summary>
    public required GameSource Source { get; set; }

    public string? LaunchUri { get; init; }

    /// <summary>An id this SAME install was once found under, if a scanner's detection method changed in
    /// a way that changes Id going forward but shouldn't silently disconnect a game already in someone's
    /// library. Null for every ordinary entry. GameScannerService falls back to looking up an override by
    /// LegacyId when none exists under Id yet - a narrow, explicit reconciliation step, not a general
    /// migration framework: a scanner sets this only for the specific transition it's making, once.</summary>
    public string? LegacyId { get; init; }

    /// <summary>Verified real catalog title, for AUTOMATIC cover-art matching only - null unless a
    /// scanner has explicit, hand-verified evidence that Name (the raw detected name - still used for
    /// display, dedup, and session tracking, and never overwritten by this) is an abbreviation of a
    /// different real title. Never derived from a heuristic or guess; see EaScanner.ResolveCatalogName
    /// for the one place this is populated today (EA/Origin installs some titles - Apex Legends among
    /// them - under a folder literally named the abbreviation, not the real title). CoverArtService/
    /// SteamGridDbCoverArtProvider search and compare against this instead of Name when it's set - see
    /// SteamGridDbCoverArtProvider.IsConfidentMatch's own remarks for why loosening the MATCH comparison
    /// instead (rather than fixing the identity feeding it) would reopen exactly the false-positive
    /// matches that comparison exists to prevent.</summary>
    public string? CatalogName { get; init; }

    // Observable (not plain auto-properties) so Change Cover/Reset can update a single card's displayed
    // image in place - without change notification here, writing these directly would silently do
    // nothing visible until an unrelated full library refresh happened to replace this GameEntry.
    [ObservableProperty]
    private BitmapImage? _icon;

    /// <summary>Wide, high-resolution background art (Steam's library hero) for the console themes' home screens; null until it has been fetched, and for games
    /// that have none (the cover is used then). See BackdropArtService.</summary>
    [ObservableProperty]
    private BitmapImage? _backdrop;

    /// <summary>True when Icon is real portrait box art (fills the card edge-to-edge); false when
    /// it's a fallback exe icon (small, centered, on a plate) - the UI renders these differently.</summary>
    [ObservableProperty]
    private bool _isCoverArt;

    /// <summary>Icon of the launcher this game came from (Steam, Epic, ...), extracted from that
    /// launcher's own executable. Null when the source is unknown or its launcher isn't installed.</summary>
    public BitmapImage? PlatformIcon { get; set; }

    public bool Hidden { get; set; }
    public DateTime DateAdded { get; set; }

    [ObservableProperty]
    private bool _favorite;

    /// <summary>Run this game at High priority while it plays (its override's RaiseGamePriority, mirrored here so a menu can show the state).</summary>
    [ObservableProperty]
    private bool _highPriority;

    /// <summary>The collections this game is in, as saved on its override. Replaced wholesale, never mutated in place.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _collections = [];

    /// <summary>"Also installed through Epic Games" - set when the same title is installed through another launcher too (see
    /// DuplicateDetector); empty otherwise.</summary>
    [ObservableProperty]
    private string _duplicateNote = "";

    [ObservableProperty]
    private bool _hasDuplicate;

    /// <summary>True when automatic identification could not settle which game this is (no confident match, an ambiguous name,
    /// a contradiction, or unreadable identity data) - drives the small "?" badge that invites the user to identify it. A
    /// pinned or existing cover is unaffected: this is about IDENTITY, not about what image is shown.</summary>
    [ObservableProperty]
    private bool _needsIdentity;

    [ObservableProperty]
    private string _identityBadgeText = "";

    /// <summary>True from the moment this game is launched until GameSessionWatcher confirms it has
    /// exited (or gives up ever finding it running). Drives the "Running" badge on its card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlayingNow))]
    private bool _isRunning;

    /// <summary>True from the press of Play until a process of the game is actually seen running. A game that updates first (or whose launcher is slow to
    /// sign in) is Starting, not Running: no play time is counted for it yet and its card says so. Only meaningful while <see cref="IsRunning"/> is true.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlayingNow))]
    private bool _isStarting;

    /// <summary>When the game was first seen running this time (UTC); null while it is only starting or not running. Drives the "Running · 12 min" line.</summary>
    public DateTime? PlayingSinceUtc { get; set; }

    /// <summary>What the Now playing bar says about this game: "Starting...", "Running · 12 min" or "Closing...".</summary>
    [ObservableProperty]
    private string _playingStatus = string.Empty;

    /// <summary>The game is on screen to play: running, and past starting. What the Close button and the Playing view are about.</summary>
    public bool IsPlayingNow => IsRunning && !IsStarting;

    /// <summary>Force close was pressed and the game has not gone yet: the bar says "Closing...".</summary>
    [ObservableProperty]
    private bool _isClosing;

    /// <summary>Null until LibraryViewModel's background size estimation walks this game's folder.
    /// Used for sorting library-wide, displayed only in the drive-filtered view.
    /// Reset to null on every rescan (a fresh GameEntry
    /// is always a new instance) since files on disk may have changed since the last estimate.</summary>
    [ObservableProperty]
    private long? _installSizeBytes;

    [ObservableProperty]
    private bool _hasInstallSize;

    /// <summary>The measured install size as plain text ("2 GB"), empty until measured.</summary>
    [ObservableProperty]
    private string _installSizeDisplay = "";

    partial void OnInstallSizeBytesChanged(long? value)
    {
        HasInstallSize = value is not null;
        InstallSizeDisplay = FormatSize(value);
    }

    private static string FormatSize(long? value) => value is { } bytes ? ByteFormat.Size(bytes) : "";

    /// <summary>Play time this app has actually tracked, in seconds - see GameOverride.TotalPlaySeconds
    /// for why this is explicitly not a lifetime total.</summary>
    [ObservableProperty]
    private long _totalPlaySeconds;

    [ObservableProperty]
    private DateTime? _lastPlayedUtc;

    /// <summary>"38.2 h tracked" / "45 min tracked" - empty until there's something to show.</summary>
    [ObservableProperty]
    private string _playTimeDisplay = "";

    /// <summary>"Yesterday", "2 days ago", ... - empty until this game has been played once.</summary>
    [ObservableProperty]
    private string _lastPlayedDisplay = "";

    /// <summary>True once a session has been tracked, so the UI can hide the whole play-time line
    /// rather than showing a meaningless "0 h" for a game that was never launched from here.</summary>
    [ObservableProperty]
    private bool _hasPlayTime;

    partial void OnTotalPlaySecondsChanged(long value) => RefreshPlayTimeDisplay();

    partial void OnLastPlayedUtcChanged(DateTime? value) => RefreshPlayTimeDisplay();

    private void RefreshPlayTimeDisplay()
    {
        HasPlayTime = TotalPlaySeconds > 0;
        PlayTimeDisplay = FormatTracked(TotalPlaySeconds);
        LastPlayedDisplay = LastPlayedUtc is { } last ? FormatRelative(last, DateTime.Now) : "";
    }

    private static string FormatTracked(long seconds) =>
        seconds <= 0 ? "" : $"{PlayTimeFormat.Duration(seconds)} tracked";

    /// <summary>How long ago, in days of the PERSON'S calendar: both ends are local dates. (It used to take today's date in UTC and the last session's in local time, so in the
    /// evening anywhere west of Greenwich a game played that day was "Yesterday" - while the Play time page, which converts both the same way, said "Today".)</summary>
    internal static string FormatRelative(DateTime utc, DateTime nowLocal)
    {
        var days = (int)(nowLocal.Date - utc.ToLocalTime().Date).TotalDays;
        return days switch
        {
            <= 0 => "Today",
            1 => "Yesterday",
            < 7 => $"{days} days ago",
            < 14 => "Last week",
            < 31 => $"{days / 7} weeks ago",
            < 62 => "A month ago",
            < 365 => $"{days / 30} months ago",
            _ => "Over a year ago",
        };
    }
}
