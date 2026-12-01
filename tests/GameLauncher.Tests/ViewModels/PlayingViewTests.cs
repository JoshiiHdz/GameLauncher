using System.IO;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.ViewModels;

namespace GameLauncher.Tests.ViewModels;

public sealed class PlayingViewTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "GameLauncherTests-Playing-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
            Directory.Delete(_dataDir, recursive: true);
    }

    private static GameEntry Game(string id, string name) => new()
    {
        Id = id, Name = name, ExecutablePath = @"C:\G\" + id + ".exe", InstallDir = @"C:\G\" + id, Source = GameSource.Manual,
    };

    private LibraryViewModel Library(params GameEntry[] games)
    {
        var vm = new LibraryViewModel(new SettingsService(_dataDir), new PendingUpdateNotesService(_dataDir))
        {
            InstallSizeEstimatorForTest = (_, _) => null,
        };
        vm.SimulateRefreshResult([.. games]);
        vm.SelectViewCommand.Execute("all");
        return vm;
    }

    [Fact]
    public void ALaunchedGame_IsStartingUntilItIsSeen_ThenRunning()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);

        var session = vm.MarkGameRunning(game);
        Assert.True(game.IsRunning);
        Assert.True(game.IsStarting);
        Assert.False(game.IsPlayingNow);

        vm.MarkGameStarted(game, session);
        Assert.True(game.IsRunning);
        Assert.False(game.IsStarting);
        Assert.True(game.IsPlayingNow);

        vm.MarkGameNotRunning(game, session);
        Assert.False(game.IsRunning);
        Assert.False(game.IsStarting);
    }

    [Fact]
    public void TimeSpentUpdatingBeforeTheGameStarts_IsNotPlayTime()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        vm.SessionClock = () => now;

        var session = vm.MarkGameRunning(game);          // Play pressed
        now = now.AddMinutes(30);                         // a 30 minute update
        vm.MarkGameStarted(game, session);                // the game is up
        now = now.AddMinutes(2);                          // two minutes of play
        vm.MarkGameNotRunning(game, session);

        Assert.Equal(120, vm.GetOverride("a")!.TotalPlaySeconds);
    }

    [Fact]
    public void ThePlayingCount_FollowsTheRunningGames()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        Assert.Equal(0, vm.PlayingCount);
        Assert.False(vm.HasPlayingGames);

        var session = vm.MarkGameRunning(b);
        vm.MarkGameStarted(b, session);

        Assert.Equal(1, vm.PlayingCount);
        Assert.True(vm.HasPlayingGames);
        Assert.Equal([b], vm.PlayingGames.ToList());

        vm.MarkGameNotRunning(b, session);
        Assert.Equal(0, vm.PlayingCount);
        Assert.False(vm.HasPlayingGames);
    }

    [Fact]
    public void TheNowPlayingBar_ListsRunningGames_AndSaysWhatEachIsDoing()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        vm.SessionClock = () => now;
        Assert.Empty(vm.PlayingGames);

        var session = vm.MarkGameRunning(b);
        Assert.Equal([b], vm.PlayingGames.ToList());
        Assert.StartsWith("Starting...", b.PlayingStatus);

        vm.MarkGameStarted(b, session);
        Assert.Equal("Running · just started", b.PlayingStatus);

        now = now.AddMinutes(12);
        vm.RefreshPlayingStatus();
        Assert.Equal("Running · 12 min", b.PlayingStatus);

        now = now.AddMinutes(60 + 5);
        vm.RefreshPlayingStatus();
        Assert.Equal("Running · 1 h 17 min", b.PlayingStatus);

        b.IsClosing = true;
        vm.RefreshPlayingStatus();
        Assert.Equal("Closing...", b.PlayingStatus);

        vm.MarkGameNotRunning(b, session);
        Assert.Empty(vm.PlayingGames);
        Assert.Equal(string.Empty, b.PlayingStatus);
    }

    [Fact]
    public void AGameStartedOutsideTheLauncher_SaysRunning_NeverStarting()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);
        game.IsRunning = true; // what the external-game monitor does: running, but never launched from here

        vm.RefreshPlayingStatus();
        Assert.False(game.IsStarting);
        Assert.Equal("Running", GameLauncher.ViewModels.LibraryViewModel.PlayingStatusOf(game, DateTime.UtcNow));
    }

    [Fact]
    public void ALaunchedGame_KeepsItsRunningTime_WhenARescanReplacesTheEntries()
    {
        var before = Game("a", "Alpha");
        var vm = Library(before);
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        vm.SessionClock = () => now;
        vm.MarkGameStarted(before, vm.MarkGameRunning(before));
        now = now.AddMinutes(10);

        var after = Game("a", "Alpha"); // a rescan: the same game, a brand-new entry
        vm.SimulateRefreshResult([after]);

        Assert.True(after.IsRunning);
        Assert.False(after.IsStarting);
        vm.RefreshPlayingStatus();
        Assert.Equal("Running · 10 min", after.PlayingStatus);
    }

    [Fact]
    public async Task ForceClose_EndsTheGamesProcesses()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);
        var session = vm.MarkGameRunning(game);
        vm.MarkGameStarted(game, session);
        var ended = 0;
        vm.RunningProcessIds = _ => [11, 12];
        vm.CloseTargetFactory = _ => new Target(() => ended++);

        await vm.ForceCloseGameCommand.ExecuteAsync(game);

        Assert.Equal(2, ended);
        Assert.True(game.IsClosing); // until the watch sees the game go and clears it
    }

    [Fact]
    public async Task ForceClose_OnAGameThatIsNotRunning_DoesNothing()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);
        var ended = 0;
        vm.RunningProcessIds = _ => [11];
        vm.CloseTargetFactory = _ => new Target(() => ended++);

        await vm.ForceCloseGameCommand.ExecuteAsync(game);

        Assert.Equal(0, ended);
        Assert.False(game.IsClosing);
    }

    [Fact]
    public async Task ForceClose_OnAGameThatNeverStarted_GivesUpOnTheLaunch()
    {
        var game = Game("a", "Alpha");
        var vm = Library(game);
        vm.MarkGameRunning(game); // pressed Play; nothing ever appeared
        GameEntry? cancelled = null;
        vm.RunningProcessIds = _ => [];
        vm.CancelLaunch = g => cancelled = g;

        await vm.ForceCloseGameCommand.ExecuteAsync(game);

        Assert.Same(game, cancelled);
        Assert.False(game.IsClosing);
    }

    [Fact]
    public void AnotherGame_CannotBeStarted_WhileOneIsRunning()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        Assert.Null(vm.OtherRunningGame(b));

        vm.MarkGameRunning(a);

        Assert.Same(a, vm.OtherRunningGame(b)); // b is refused while a runs
        Assert.Null(vm.OtherRunningGame(a));    // a itself is not "another" game

        vm.LaunchCommand.Execute(b);

        Assert.Equal("Alpha is running. Close it before starting Beta.", vm.StatusText);
        Assert.False(b.IsRunning); // nothing was started
    }

    [Fact]
    public void ABlockedLaunch_SaysWhy_AndTheRunningGameCanBeEndedFromThere()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        var session = vm.MarkGameRunning(a);
        vm.MarkGameStarted(a, session);
        var ended = 0;
        vm.RunningProcessIds = _ => [11];
        vm.CloseTargetFactory = _ => new Target(() => ended++);
        GameEntry? asked = null;
        GameEntry? askedAbout = null;
        vm.ConfirmLaunchBlocked = (blocked, running) => { asked = blocked; askedAbout = running; return true; }; // "Close Alpha"

        vm.LaunchCommand.Execute(b);

        Assert.Same(b, asked);       // told why Beta did not start...
        Assert.Same(a, askedAbout);  // ...because Alpha is running
        Assert.False(b.IsRunning);
        // Saying yes ends Alpha (the command runs off the UI thread; give it a moment).
        SpinWait.SpinUntil(() => ended > 0, TimeSpan.FromSeconds(5));
        Assert.Equal(1, ended);
    }

    [Fact]
    public void ABlockedLaunch_AnsweredNotNow_LeavesBothAlone()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        vm.MarkGameStarted(a, vm.MarkGameRunning(a));
        var ended = 0;
        vm.RunningProcessIds = _ => [11];
        vm.CloseTargetFactory = _ => new Target(() => ended++);
        vm.ConfirmLaunchBlocked = (_, _) => false;

        vm.LaunchCommand.Execute(b);
        Thread.Sleep(200);

        Assert.Equal(0, ended);
        Assert.True(a.IsRunning);
        Assert.False(b.IsRunning);
    }

    [Fact]
    public void WhenTheRunningGameIsGone_AnotherGameIsNotBlocked()
    {
        var a = Game("a", "Alpha");
        var b = Game("b", "Beta");
        var vm = Library(a, b);
        var session = vm.MarkGameRunning(a);
        Assert.NotNull(vm.OtherRunningGame(b));

        vm.MarkGameNotRunning(a, session);

        Assert.Null(vm.OtherRunningGame(b));
    }

    private sealed class Target(Action onEnd) : IGameCloseTarget
    {
        public void EndTree() => onEnd();
        public void Dispose() { }
    }
}
