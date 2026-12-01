using System.Text.Json;
using System.Text.Json.Serialization;
using GameLauncher.Serialization;

namespace GameLauncher.Models;

/// <summary>Per-game user customization, keyed by GameEntry.Id in AppSettings.Overrides. Id is
/// stable across exe-repick fixes (every scanner derives it from an install dir, registry id, or
/// app id - never from ExecutablePath), unlike ExecutablePath itself, which can change whenever a
/// scanner's "which .exe is the real game" heuristic is corrected. Keying by Id used to be keyed by
/// ExecutablePath, which silently orphaned a game's Favorite/Hidden/DateAdded the moment its picked
/// exe changed - the EA trial-exe fix was a real, confirmed instance of this.</summary>
public sealed class GameOverride
{
    public string? CustomName { get; set; }
    public bool Hidden { get; set; }
    public bool Favorite { get; set; }

    /// <summary>The user's own groups this game is in ("Co-op", "Backlog"). Names only: a collection exists exactly as long as
    /// some game is in it, so there is no second list to drift out of step (see LibraryViewModel.Collections).</summary>
    public List<string> Collections { get; set; } = new();

    /// <summary>The user's own free-text notes about this game (shown on its details page). Null when there are none.</summary>
    public string? Notes { get; set; }

    public DateTime? DateAdded { get; set; }

    /// <summary>Legacy: a list of game tweaks an earlier build let a game have of its own. It is no longer used (the one list in Settings > Performance applies to every game) but is kept so nothing saved is lost.</summary>
    public List<string>? GameTweaks { get; set; }

    /// <summary>Part of Focus play: run this game's processes at High priority. Off unless chosen; never Realtime.</summary>
    public bool RaiseGamePriority { get; set; }

    /// <summary>This game's own programs refused High priority from the launcher (Windows said "access denied": an anti-cheat service starts them with rights a normal
    /// program does not have). When set, the next launch from here asks Windows for administrator permission once, so a helper with the rights can raise them.</summary>
    public bool PriorityNeedsHelper { get; set; }

    /// <summary>The file names of this game's programs that refused High priority from the launcher (anti-cheat protects them), as seen running on this PC. The launcher
    /// asks Windows once to start exactly these at High priority itself (see PriorityRegistry), so no permission prompt is needed at any launch.</summary>
    public List<string> PriorityImageNames { get; set; } = new();

    /// <summary>Total tracked running time, accumulated for launched sessions and observed external
    /// sessions while this app is running. Deliberately NOT a
    /// "lifetime played" figure: this app cannot know what someone played before the game was added
    /// here, so the UI labels it "tracked by Axis Game Launcher" rather than implying it's complete.</summary>
    public long TotalPlaySeconds { get; set; }

    /// <summary>The tracked play time as it happened, so "today" and "this week" can be told apart (see PlayHistory). Only covers play from the version that
    /// started keeping it; earlier play is only in <see cref="TotalPlaySeconds"/>.</summary>
    public List<PlaySessionRecord> Sessions { get; set; } = new();

    /// <summary>Most recent tracked session end or external-session checkpoint, UTC.</summary>
    public DateTime? LastPlayedUtc { get; set; }

    public ArtworkSelection? Artwork { get; set; }

    /// <summary>Deliberately independent of Artwork being null - living ON Artwork would mean Reset
    /// (which sets Artwork = null) destroys the very counter needed to reject a scan result computed
    /// before the reset happened. Bumped by every Change Cover / Reset / dedup-merge mutation of this
    /// override's artwork state; a scan's own automatic result only gets applied if the live value here
    /// still equals what the scan captured when it started (see LibraryViewModel.ApplyScanResult). long,
    /// not int: this is a monotonic counter with no natural upper bound across a game's whole history of
    /// merges/changes, however unlikely overflow is in practice.</summary>
    public long ArtworkRevision { get; set; }

    /// <summary>WHICH GAME this entry is - decided separately from which image it shows (Artwork above). See
    /// GameIdentityRecord and docs/design/identity-artwork-pipeline.md. Never holds a display name.</summary>
    [JsonConverter(typeof(TolerantIdentityRecordConverter))]
    public GameIdentityRecord? Identity { get; set; }

    /// <summary>Advances whenever the ACTIVE identity set changes, from any origin (user, merge or automatic).
    /// Guards the premise an identity dialog displayed ("current identity: X").</summary>
    [JsonConverter(typeof(TolerantLongConverter))]
    public long IdentityRevision { get; set; }

    /// <summary>Advances on every meaningful change to the USER's own identity decisions (Confirm/Reject/Clear),
    /// whether or not the active identity changed - never on an automatic write. Guards the user's decisions
    /// against a stale dialog (design 6.1).</summary>
    [JsonConverter(typeof(TolerantLongConverter))]
    public long DecisionRevision { get; set; }

    /// <summary>Forward compatibility: fields a later version adds survive an intermediate version's save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
