namespace GameLauncher.Services.SessionTracking;

/// <summary>
/// When the launcher's window should go away because a game started. Not when something was merely started - what starts first is often a bootstrapper that
/// lives a fraction of a second and hands over to a launcher's update (Apex's exe lived 0.1 s and left the EA app to update) - but when the game is really up:
/// a window of the game is on screen, or, for a game whose window cannot be seen, it has plainly been running as long as a real session takes to be confirmed.
/// </summary>
public static class WindowAwayRule
{
    /// <param name="alreadyAway">The launcher has already been put away for this launch.</param>
    /// <param name="givenBackForClose">The game's window was closed and the launcher given back: processes still shutting down must not put it away again.</param>
    /// <param name="anyGameWindow">A window of one of the game's processes is on screen now.</param>
    /// <param name="processesRunningFor">How long something of the game has been running without a break; null when nothing is.</param>
    /// <param name="settledAfter">How long that must be before the game counts as running even with no window seen.</param>
    public static bool ShouldPutAway(bool alreadyAway, bool givenBackForClose, bool anyGameWindow, TimeSpan? processesRunningFor, TimeSpan settledAfter)
    {
        if (alreadyAway || givenBackForClose)
            return false;

        return anyGameWindow || (processesRunningFor is { } running && running >= settledAfter);
    }
}
