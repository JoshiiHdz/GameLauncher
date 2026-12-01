using System.IO;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Services.SessionTracking;
using GameLauncher.Tests.Services.SessionTracking;
using Microsoft.Extensions.Time.Testing;

namespace GameLauncher.Tests.Services;

public class LaunchWatchTests
{
    private static IReadOnlySet<int> Ids(params int[] ids) => new HashSet<int>(ids);

    [Fact]
    public async Task ARealSessionThatEnds_IsOverAtOnce_WithNoEarlyRestore()
    {
        var restored = 0;
        var passes = 0;

        var over = await LaunchWatch.RunAsync(
            (outcome, _) => { passes++; outcome.ConfirmedRealSession = true; return Task.FromResult(true); },
            () => restored++, () => { }, null, CancellationToken.None);

        Assert.True(over);
        Assert.Equal(1, passes);
        Assert.Equal(0, restored);
    }

    [Fact]
    public async Task AStubThatExitsBeforeTheGameIsUp_RestoresTheWindow_ThenFollowsTheLateGame()
    {
        var events = new List<string>();
        var passes = 0;

        var over = await LaunchWatch.RunAsync(
            (outcome, onProcesses) =>
            {
                passes++;
                if (passes == 1)
                {
                    onProcesses(Ids(1));               // the stub
                    outcome.ConfirmedRealSession = false; // ...exits unconfirmed
                    return Task.FromResult(true);
                }

                onProcesses(Ids(2));                   // the real game, a good while later
                outcome.ConfirmedRealSession = true;
                return Task.FromResult(true);
            },
            () => events.Add("restore"), () => events.Add("hide again"), ids => events.Add("seen " + string.Join(',', ids)), CancellationToken.None);

        Assert.True(over);
        Assert.Equal(2, passes);
        Assert.Equal(["seen 1", "restore", "seen 2", "hide again"], events);
    }

    [Fact]
    public async Task AnUnconfirmedExitWhereNothingElseEverStarts_EndsAfterTheSecondLook()
    {
        var restored = 0;
        var passes = 0;

        var over = await LaunchWatch.RunAsync(
            (outcome, _) =>
            {
                passes++;
                if (passes == 1)
                    outcome.ConfirmedRealSession = false;
                else
                    outcome.NeverStarted = true;
                return Task.FromResult(true);
            },
            () => restored++, () => Assert.Fail("nothing started again"), null, CancellationToken.None);

        Assert.True(over);
        Assert.Equal(2, passes);
        Assert.Equal(1, restored);
    }

    [Fact]
    public async Task ALaunchThatNeverStarted_IsOver_WithoutALookAgain()
    {
        var passes = 0;

        var over = await LaunchWatch.RunAsync(
            (outcome, _) => { passes++; outcome.NeverStarted = true; return Task.FromResult(true); },
            () => Assert.Fail("window was never put away by an unconfirmed exit"), () => { }, null, CancellationToken.None);

        Assert.True(over);
        Assert.Equal(1, passes);
    }

    [Fact]
    public async Task ACancelledWatch_LeavesTheWindowAlone()
    {
        using var cts = new CancellationTokenSource();

        var over = await LaunchWatch.RunAsync(
            (_, _) => { cts.Cancel(); return Task.FromResult(false); },
            () => Assert.Fail("must not restore"), () => { }, null, cts.Token);

        Assert.False(over);
    }

    // ---- the real watcher fills the outcome in the way the loop relies on ---------------------------------------------------

    private const string InstallDir = @"C:\Games\SlowGame";

    private static GameEntry Game() => new()
    {
        Id = "slow-1", Name = "Slow Game", ExecutablePath = Path.Combine(InstallDir, "game.exe"), InstallDir = InstallDir, Source = GameSource.Ubisoft,
    };

    [Fact]
    public async Task Watcher_StubThatDiesAndNothingFollowsInTheHandoffWindow_ReportsAnUnconfirmedExit()
    {
        var time = new FakeTimeProvider();
        var provider = new FakeProcessProvider();
        var watcher = new GameSessionWatcher(time, new FakeExecutableNameDiscovery("stub", "game"), provider, GameSessionWatcherOptions.Default);
        var stub = provider.AddRunning(1, "stub", Path.Combine(InstallDir, "stub.exe"), time.GetUtcNow());
        var outcome = new SessionOutcome();

        var task = watcher.WaitForExitAsync(Game(), (IGameProcess?)null, CancellationToken.None, null, outcome);
        await Task.Delay(50);
        provider.Exit(stub);
        await Task.Delay(50);
        time.Advance(GameSessionWatcherOptions.Default.HandoffGracePeriod);

        Assert.True(await task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(outcome.ConfirmedRealSession); // the game is not up yet: the caller keeps looking instead of ending the launch
        Assert.False(outcome.NeverStarted);
    }

    [Fact]
    public async Task Watcher_NothingEverStarts_ReportsNeverStarted()
    {
        var time = new FakeTimeProvider();
        var watcher = new GameSessionWatcher(time, new FakeExecutableNameDiscovery("game"), new FakeProcessProvider(), GameSessionWatcherOptions.Default);
        var outcome = new SessionOutcome();

        var task = watcher.WaitForExitAsync(Game(), (IGameProcess?)null, CancellationToken.None, null, outcome);
        await Task.Delay(50);
        time.Advance(GameSessionWatcherOptions.Default.DiscoveryTimeout);

        Assert.True(await task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(outcome.NeverStarted);
    }

    [Fact]
    public void MinimizeOnGameStart_IsOnByDefault_SoExistingBehaviourIsKept()
    {
        Assert.True(new AppSettings().MinimizeOnGameStart);
        Assert.True(new BackupSettings().MinimizeOnGameStart);
    }
}
