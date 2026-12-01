namespace GameLauncher.Services.SessionTracking;

/// <summary>
/// What a finished session watch learned about HOW it ended, beyond "it is over". The watcher fills one in (when given one) just before it
/// returns, so the caller can tell a real "I'm done playing" exit from a short-lived launcher stub that died before the game was up.
/// </summary>
public sealed class SessionOutcome
{
    /// <summary>True when the watched chain had clearly been the real game (it ran long enough, on its own or added up across handoffs).
    /// False when the only things seen were short-lived: a stub, a helper, an anti-cheat starter that exited before anything replaced it.</summary>
    public bool ConfirmedRealSession { get; set; }

    /// <summary>True when no process for the game was ever seen at all (the watch gave up waiting for it to start).</summary>
    public bool NeverStarted { get; set; }
}
