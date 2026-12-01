namespace GameLauncher.Services.SessionTracking;

/// <summary>What <see cref="GameWindowPresence.Observe"/> found.</summary>
public enum WindowPresenceChange
{
    None,

    /// <summary>The game's window, which had been up for a real stretch of time, has been gone for the whole debounce: the game was closed.</summary>
    Closed,

    /// <summary>After <see cref="Closed"/>, a window of the game is on screen again (the game was only changing screens).</summary>
    Reopened,
}

/// <summary>
/// Notices that a game's window is gone, which is what a player means by "I closed the game". The processes can take many more seconds to end
/// (anti-cheat teardown, a launcher stub, a crash uploader): measured on a real Fortnite run, the window vanished 8.8 s before the last process did.
///
/// A window only counts as having been CLOSED when it had been up for at least <paramref name="minimumUp"/> - a splash screen or a launcher
/// dialog that closes while the game is still starting is not the game - and it must stay gone for <paramref name="debounce"/>, so a game that
/// recreates its window (changing screen mode, resolution) is not mistaken for closing. A window that comes back after that reports
/// <see cref="WindowPresenceChange.Reopened"/>, which undoes the early restore. A game that never shows a window is never touched by this.
/// </summary>
public sealed class GameWindowPresence(TimeSpan minimumUp, TimeSpan debounce)
{
    private DateTimeOffset? _upSince;
    private DateTimeOffset? _goneSince;
    private bool _lastUpLongEnough;
    private bool _closedReported;

    /// <summary>Feed one sample: whether any window of the game is on screen now (a minimized one counts as on screen).</summary>
    public WindowPresenceChange Observe(bool anyWindow, DateTimeOffset now)
    {
        if (anyWindow)
        {
            _upSince ??= now;
            _goneSince = null;

            if (_closedReported)
            {
                _closedReported = false;
                return WindowPresenceChange.Reopened;
            }

            return WindowPresenceChange.None;
        }

        if (_upSince is { } up)
        {
            _lastUpLongEnough = now - up >= minimumUp;
            _goneSince = now;
            _upSince = null;
        }

        if (_goneSince is { } gone && _lastUpLongEnough && !_closedReported && now - gone >= debounce)
        {
            _closedReported = true;
            return WindowPresenceChange.Closed;
        }

        return WindowPresenceChange.None;
    }
}
