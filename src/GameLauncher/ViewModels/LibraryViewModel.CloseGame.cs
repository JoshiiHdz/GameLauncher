using CommunityToolkit.Mvvm.Input;
using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.ViewModels;

/// <summary>Force close (the button on the Now playing bar and in the menus), and the rule that only one game runs at a time.</summary>
public partial class LibraryViewModel
{
    /// <summary>The ids of a game's processes that are running now. Set by the window, which already knows how to find them (it is what follows the game for
    /// the Running badge and High priority); null in tests that do not need it.</summary>
    internal Func<GameEntry, IReadOnlyCollection<int>>? RunningProcessIds { get; set; }

    /// <summary>Set by the window: gives up on a launch that never produced a game, so the game stops being "Starting" and nothing is left waiting for it.</summary>
    internal Action<GameEntry>? CancelLaunch { get; set; }

    /// <summary>Set by the window: tells the person WHY a game was not started (another one is running) and asks whether to end that one now. Receives the game that
    /// was refused and the one that is running; returns true to end the running game. Null in tests - the status line says it then.</summary>
    internal Func<GameEntry, GameEntry, bool>? ConfirmLaunchBlocked { get; set; }

    /// <summary>Test seam for <see cref="GameCloser"/>: stands in for the real processes.</summary>
    internal Func<int, IGameCloseTarget?>? CloseTargetFactory { get; set; }

    private IReadOnlyCollection<int> ProcessIdsOf(GameEntry game) => RunningProcessIds?.Invoke(game) ?? [];

    /// <summary>The game that is running (or starting) and is not <paramref name="game"/>, or null when nothing else is. Only one game runs at a time from here:
    /// starting another is refused until this one is closed.</summary>
    public GameEntry? OtherRunningGame(GameEntry game) => _allGames.FirstOrDefault(g => g.IsRunning && g.Id != game.Id);

    /// <summary>Ends the game's processes and everything they started. Unsaved progress is lost. For a game that is still only starting (nothing running yet), it
    /// gives up on the launch instead - so a launch that goes nowhere never keeps the next game from starting.</summary>
    [RelayCommand]
    private async Task ForceCloseGameAsync(GameEntry? game)
    {
        if (game is null || !game.IsRunning)
            return;

        game.IsClosing = true;
        RefreshPlayingStatus();
        var ids = await Task.Run(() => ProcessIdsOf(game));

        if (ids.Count == 0)
        {
            if (game.IsStarting)
            {
                Logger.Info($"Force close '{game.Name}': it never started - giving up on the launch.");
                CancelLaunch?.Invoke(game);
            }

            game.IsClosing = false;
            RefreshPlayingStatus();
            return;
        }

        var result = await Task.Run(() => GameCloser.Force(ids, CloseTargetFactory));
        Logger.Info($"Force close '{game.Name}': ended {result.Ended} process(es), Windows refused {result.Refused}.");

        if (result.Refused > 0)
        {
            game.IsClosing = false;
            RefreshPlayingStatus();
            StatusText = $"Windows wouldn't let Axis end {result.Refused} of {game.Name}'s processes - the game or its anti-cheat protects them. "
                + "Run Axis as administrator to close it from here.";
        }
    }
}
