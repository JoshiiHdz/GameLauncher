using System.IO;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Services.SessionTracking;
using GameLauncher.Tests.Services.SessionTracking;
using Microsoft.Extensions.Time.Testing;

namespace GameLauncher.Tests.Services;

public class PlayingAndUpdateTests
{
    // ---- Steam's update state -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(4L, false)]            // fully installed
    [InlineData(6L, false)]            // fully installed, update required: waiting to begin, not working yet
    [InlineData(1048576L | 4, true)]   // downloading
    [InlineData(256L | 4, true)]       // update running
    [InlineData(1024L | 6, true)]      // update started
    [InlineData(2097152L, true)]       // staging
    [InlineData(2048L | 1048576, false)] // uninstalling wins over everything
    [InlineData(0L, false)]
    public void SteamStateFlags_SaySteamIsWorkingOnTheFilesOrNot(long flags, bool working) =>
        Assert.Equal(working, LauncherUpdateSignal.IsSteamWorking(flags));

    [Fact]
    public void StateFlags_AreReadFromTheManifestText()
    {
        const string text = "\"AppState\"\n{\n\t\"appid\"\t\t\"3241660\"\n\t\"StateFlags\"\t\t\"1048580\"\n}";
        Assert.Equal(1048580L, LauncherUpdateSignal.ReadStateFlags(text));
        Assert.Null(LauncherUpdateSignal.ReadStateFlags("\"AppState\" { }"));
    }

    [Fact]
    public void OnlySteamGamesHaveAnUpdateSignal()
    {
        var epic = new GameEntry { Id = "epic-1", Name = "E", ExecutablePath = "x", InstallDir = @"C:\E\E", Source = GameSource.Epic };
        Assert.Null(LauncherUpdateSignal.For(epic));
    }

    [Fact]
    public void TheSteamSignal_FollowsTheManifestFile()
    {
        var steamApps = Path.Combine(Path.GetTempPath(), "GameLauncherTests_Steam_" + Guid.NewGuid(), "steamapps");
        var installDir = Path.Combine(steamApps, "common", "SomeGame");
        Directory.CreateDirectory(installDir);
        var manifest = Path.Combine(steamApps, "appmanifest_42.acf");
        try
        {
            var game = new GameEntry { Id = "steam-42", Name = "Some Game", ExecutablePath = installDir, InstallDir = installDir, Source = GameSource.Steam };
            var signal = LauncherUpdateSignal.For(game)!;

            Assert.False(signal()); // no manifest yet

            File.WriteAllText(manifest, "\"AppState\"\n{\n\t\"StateFlags\"\t\t\"1048580\"\n}");
            Assert.True(signal());  // downloading

            File.WriteAllText(manifest, "\"AppState\"\n{\n\t\"StateFlags\"\t\t\"4\"\n}");
            Assert.False(signal()); // fully installed again
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(steamApps)!, true); } catch (IOException) { }
        }
    }

    // ---- the watch waits while the launcher updates -------------------------------------------------------------------------

    private const string InstallDir = @"C:\Games\UpdatingGame";

    private static GameEntry Game() => new()
    {
        Id = "steam-42", Name = "Updating Game", ExecutablePath = Path.Combine(InstallDir, "game.exe"), InstallDir = InstallDir, Source = GameSource.Steam,
    };

    [Fact]
    public async Task TheWatch_DoesNotGiveUpOnTheClock_WhileTheLauncherIsUpdating()
    {
        var time = new FakeTimeProvider();
        var provider = new FakeProcessProvider();
        var watcher = new GameSessionWatcher(time, new FakeExecutableNameDiscovery("game"), provider, GameSessionWatcherOptions.Default);
        var busy = true;
        var outcome = new SessionOutcome();

        var task = watcher.WaitForExitAsync(Game(), (IGameProcess?)null, CancellationToken.None, null, outcome, () => busy);
        await Task.Delay(50);

        time.Advance(GameSessionWatcherOptions.Default.DiscoveryTimeout); // the whole limit passes, the update is still going
        await Task.Delay(100);
        Assert.False(task.IsCompleted);

        time.Advance(TimeSpan.FromHours(1)); // a long update
        await Task.Delay(100);
        Assert.False(task.IsCompleted);

        // The game starts once the update is done and is followed as usual.
        busy = false;
        var game = provider.AddRunning(1, "game", Path.Combine(InstallDir, "game.exe"), time.GetUtcNow());
        time.Advance(GameSessionWatcherOptions.Default.PollInterval);
        await Task.Delay(100);
        Assert.False(task.IsCompleted); // now watching the running game
        provider.Exit(game);
    }

    [Fact]
    public async Task TheWatch_StillGivesUpAtTheLimit_WhenTheLauncherIsNotUpdating()
    {
        var time = new FakeTimeProvider();
        var watcher = new GameSessionWatcher(time, new FakeExecutableNameDiscovery("game"), new FakeProcessProvider(), GameSessionWatcherOptions.Default);
        var outcome = new SessionOutcome();

        var task = watcher.WaitForExitAsync(Game(), (IGameProcess?)null, CancellationToken.None, null, outcome, () => false);
        await Task.Delay(50);
        time.Advance(GameSessionWatcherOptions.Default.DiscoveryTimeout);

        Assert.True(await task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(outcome.NeverStarted);
    }

    // ---- closing a game -----------------------------------------------------------------------------------------------------

    private sealed class FakeTarget(bool refusesKill = false) : IGameCloseTarget
    {
        public bool Ended { get; private set; }
        public bool Disposed { get; private set; }

        public void EndTree()
        {
            if (refusesKill)
                throw new System.ComponentModel.Win32Exception(5, "Access is denied");
            Ended = true;
        }

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void Force_EndsTheProcesses_SkipsOnesAlreadyGone_AndReportsOnesWindowsRefuses()
    {
        var ok = new FakeTarget();
        var protectedProcess = new FakeTarget(refusesKill: true);
        var targets = new Dictionary<int, FakeTarget> { [1] = ok, [2] = protectedProcess };

        var result = GameCloser.Force([1, 2, 3], id => targets.GetValueOrDefault(id)); // 3 is already gone

        Assert.Equal(1, result.Ended);
        Assert.Equal(1, result.Refused);
        Assert.True(ok.Ended);
        Assert.False(protectedProcess.Ended);
        Assert.True(ok.Disposed && protectedProcess.Disposed);
    }
}
