using GameLauncher.Services.SessionTracking;

namespace GameLauncher.Tests.Services;

public class WindowAwayRuleTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(45);

    private static bool Rule(bool away = false, bool givenBack = false, bool window = false, double? runningSeconds = null) =>
        WindowAwayRule.ShouldPutAway(away, givenBack, window, runningSeconds is { } s ? TimeSpan.FromSeconds(s) : null, Settled);

    [Fact]
    public void ABootstrapperThatLivesAFractionOfASecond_NeverPutsTheLauncherAway() =>
        Assert.False(Rule(window: false, runningSeconds: 0.1)); // Apex: r5apex_dx12.exe, 0.1 s, then the EA app's update

    [Fact]
    public void AnythingRunning_WithNoWindowYet_KeepsTheLauncherWhereItIs() =>
        Assert.False(Rule(window: false, runningSeconds: 20));

    [Fact]
    public void TheGamesWindowOnScreen_PutsTheLauncherAway() =>
        Assert.True(Rule(window: true, runningSeconds: 3));

    [Fact]
    public void AGameWhoseWindowCannotBeSeen_IsPutAwayOnceItHasPlainlyBeenRunningAWhile()
    {
        Assert.False(Rule(window: false, runningSeconds: 44));
        Assert.True(Rule(window: false, runningSeconds: 45));
    }

    [Fact]
    public void NothingRunning_AndNoWindow_DoesNothing() =>
        Assert.False(Rule(window: false, runningSeconds: null));

    [Fact]
    public void AlreadyAway_IsNotDoneTwice() =>
        Assert.False(Rule(away: true, window: true, runningSeconds: 100));

    [Fact]
    public void AfterTheWindowWasClosed_ProcessesStillShuttingDown_DoNotPutTheLauncherAwayAgain()
    {
        Assert.False(Rule(givenBack: true, window: false, runningSeconds: 300)); // the anti-cheat teardown after the game's window closed
        Assert.True(Rule(givenBack: false, window: true, runningSeconds: 300));  // (a window that comes back clears it: see MainWindow)
    }
}
