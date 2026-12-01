namespace GameLauncher.Services.SessionTracking;

/// <summary>
/// Decides when a game launch is really over. One watch pass ends when the processes it was following are gone - but for a game that starts
/// through a launcher stub, an anti-cheat starter or a slow launcher, that can be BEFORE the game is even up: the stub exits, nothing replaces
/// it inside the handoff window, and the game appears later. Treating that as "the game ended" brought the launcher window back while the game
/// was still starting, and ended its tweaks and Running badge early.
///
/// So an exit that was never confirmed as a real play session is not the end: the window is given back at once (a tool that really did just
/// close must not keep the launcher hidden) and the watch starts again, for as long as the watcher's own discovery limit allows. If the game
/// shows up, <paramref name="onGameFoundAgain"/> runs (the window goes away again) and it is followed to its real end. Nothing here is a fixed
/// delay: a game that takes 3 seconds or 3 minutes to appear is treated the same.
/// </summary>
public static class LaunchWatch
{
    /// <summary>Runs watch passes until the launch is really over. Returns false when cancelled or when there was nothing to watch (the caller
    /// leaves the window alone, as before); true when the game has ended or never started.</summary>
    /// <param name="watchOnce">One watch pass; returns what <see cref="GameSessionWatcher"/> returns and fills the outcome in.</param>
    /// <param name="onUnconfirmedExit">The chain ended without ever being confirmed: give the window back now.</param>
    /// <param name="onGameFoundAgain">After such an exit, a process for the game was seen again.</param>
    public static async Task<bool> RunAsync(
        Func<SessionOutcome, Action<IReadOnlySet<int>>, Task<bool>> watchOnce,
        Action onUnconfirmedExit,
        Action onGameFoundAgain,
        Action<IReadOnlySet<int>>? onProcesses,
        CancellationToken ct)
    {
        var afterUnconfirmedExit = false;

        while (true)
        {
            var outcome = new SessionOutcome();
            var announcedAgain = false;

            var exited = await watchOnce(outcome, ids =>
            {
                onProcesses?.Invoke(ids);
                if (afterUnconfirmedExit && !announcedAgain && ids.Count > 0)
                {
                    announcedAgain = true;
                    onGameFoundAgain();
                }
            });

            if (!exited || ct.IsCancellationRequested)
                return false;

            // Really over: the real game ran and closed, or nothing for it ever started (a launch that failed).
            if (outcome.ConfirmedRealSession || outcome.NeverStarted)
                return true;

            onUnconfirmedExit();
            afterUnconfirmedExit = true;
        }
    }
}
