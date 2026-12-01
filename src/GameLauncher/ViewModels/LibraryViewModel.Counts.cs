using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GameLauncher.Models;

namespace GameLauncher.ViewModels;

/// <summary>How many games each library view holds (shown next to the view names in every theme). Counted over the library as it is
/// before search, drive or collection narrowing - the same set the views themselves start from - so a count never moves while typing.</summary>
public partial class LibraryViewModel
{
    [ObservableProperty]
    private int _allGamesCount;

    [ObservableProperty]
    private int _favoritesCount;

    [ObservableProperty]
    private int _recentCount;

    [ObservableProperty]
    private int _unplayedCount;

    [ObservableProperty]
    private int _duplicatesCount;

    /// <summary>How many games are running (or starting) right now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlayingGames))]
    private int _playingCount;

    /// <summary>True while at least one game is running: the Playing entry is only worth showing then.</summary>
    public bool HasPlayingGames => PlayingCount > 0;

    /// <summary>A game started or stopped running: the Now playing bar's list and count follow.</summary>
    private void OnRunningStateChanged()
    {
        UpdateViewCounts();
        ReplaceIfChanged(PlayingGames, _allGames.Where(g => g.IsRunning).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList());
        RefreshPlayingStatus();
    }

    /// <summary>The games that are running or starting, for the Now playing bar. Hidden games are included: it is about what is on, not what is shown.</summary>
    public ObservableCollection<GameEntry> PlayingGames { get; } = new();

    /// <summary>Rewrites each running game's status line ("Running · 12 min"). Called when a game starts, stops or is closed, and once a second by the window
    /// while anything is running so the time moves.</summary>
    public void RefreshPlayingStatus()
    {
        var now = SessionClock();
        foreach (var game in PlayingGames)
            game.PlayingStatus = PlayingStatusOf(game, now);
    }

    internal static string PlayingStatusOf(GameEntry game, DateTime nowUtc)
    {
        if (game.IsClosing)
            return "Closing...";

        // "Starting" is only for a game that was launched from here and has not been seen yet. A game started elsewhere (Steam, a shortcut) has no start time we
        // can trust - it is only tracked from when it was noticed - so it just says Running.
        if (game.IsStarting)
            return "Starting... waiting for the game to open (it may be updating)";

        if (game.PlayingSinceUtc is null)
            return "Running";

        var elapsed = nowUtc - game.PlayingSinceUtc.Value;
        return "Running · " + (elapsed < TimeSpan.FromMinutes(1) ? "just started"
            : elapsed < TimeSpan.FromHours(1) ? $"{(int)elapsed.TotalMinutes} min"
            : $"{(int)elapsed.TotalHours} h {elapsed.Minutes:00} min");
    }

    private void UpdateViewCounts()
    {
        var all = 0;
        var playing = 0;
        var favorites = 0;
        var recent = 0;
        var unplayed = 0;
        var duplicates = 0;
        foreach (var game in _allGames)
        {
            if (game.Hidden || !IsSourceEnabled(game.Source))
                continue;

            all++;
            if (game.Favorite) favorites++;
            if (game.HasPlayTime) recent++; else unplayed++;
            if (game.HasDuplicate) duplicates++;
            if (game.IsRunning) playing++;
        }

        PlayingCount = playing;
        AllGamesCount = all;
        FavoritesCount = favorites;
        RecentCount = recent;
        UnplayedCount = unplayed;
        DuplicatesCount = duplicates;
    }
}
