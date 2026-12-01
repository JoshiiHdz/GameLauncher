using GameLauncher.Services.SessionTracking;

namespace GameLauncher.Tests.Services;

public class GameWindowPresenceTests
{
    private static readonly TimeSpan MinimumUp = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 19, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Feeds one sample per second: a window from <paramref name="upFrom"/> to <paramref name="upTo"/> (exclusive), none otherwise.</summary>
    private static List<(double Second, WindowPresenceChange Change)> Run(GameWindowPresence presence, double upFrom, double upTo, double until)
    {
        var changes = new List<(double, WindowPresenceChange)>();
        for (double s = 0; s <= until; s++)
        {
            var change = presence.Observe(s >= upFrom && s < upTo, At(s));
            if (change != WindowPresenceChange.None)
                changes.Add((s, change));
        }

        return changes;
    }

    [Fact]
    public void AWindowThatWasUpForARealSession_AndStaysGone_IsClosedAfterTheDebounce()
    {
        // The real Fortnite run: window up about 27 s there - here a longer session, gone from second 100.
        var changes = Run(new GameWindowPresence(MinimumUp, Debounce), upFrom: 5, upTo: 100, until: 120);

        Assert.Equal([(102.0, WindowPresenceChange.Closed)], changes);
    }

    [Fact]
    public void ASplashOrLauncherWindow_ThatClosesEarly_IsNotTheGameClosing()
    {
        var changes = Run(new GameWindowPresence(MinimumUp, Debounce), upFrom: 5, upTo: 20, until: 200);

        Assert.Empty(changes);
    }

    [Fact]
    public void AWindowRecreatedQuickly_ForExampleChangingScreenMode_IsNotClosed()
    {
        var presence = new GameWindowPresence(MinimumUp, Debounce);
        var changes = new List<WindowPresenceChange>();
        for (double s = 0; s <= 150; s++)
        {
            var hasWindow = !(s >= 100 && s < 101); // gone for one second only
            changes.Add(presence.Observe(hasWindow, At(s)));
        }

        Assert.All(changes, c => Assert.Equal(WindowPresenceChange.None, c));
    }

    [Fact]
    public void AWindowThatComesBackAfterTheClose_IsReportedOnce_SoTheEarlyRestoreCanBeUndone()
    {
        var presence = new GameWindowPresence(MinimumUp, Debounce);
        var changes = new List<(double, WindowPresenceChange)>();
        for (double s = 0; s <= 200; s++)
        {
            var hasWindow = s < 100 || s >= 150; // closed 100-149, back from 150
            var change = presence.Observe(hasWindow, At(s));
            if (change != WindowPresenceChange.None)
                changes.Add((s, change));
        }

        Assert.Equal([(102.0, WindowPresenceChange.Closed), (150.0, WindowPresenceChange.Reopened)], changes);
    }

    [Fact]
    public void AGameThatNeverShowsAWindow_IsNeverReportedClosed()
    {
        var changes = Run(new GameWindowPresence(MinimumUp, Debounce), upFrom: 1000, upTo: 2000, until: 300);

        Assert.Empty(changes);
    }

    [Fact]
    public void ASecondClose_AfterReopening_IsReportedAgain()
    {
        var presence = new GameWindowPresence(MinimumUp, Debounce);
        var closed = 0;
        for (double s = 0; s <= 400; s++)
        {
            // up 0-100, gone 100-150, up 150-300 (longer than the minimum), gone from 300
            var hasWindow = s < 100 || (s >= 150 && s < 300);
            if (presence.Observe(hasWindow, At(s)) == WindowPresenceChange.Closed)
                closed++;
        }

        Assert.Equal(2, closed);
    }
}
