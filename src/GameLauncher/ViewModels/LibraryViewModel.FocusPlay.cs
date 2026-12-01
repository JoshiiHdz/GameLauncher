using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.ViewModels;

/// <summary>Focus play: a high performance power plan while a game launched from here runs (put back afterwards), and an optional per-game High
/// priority for the game's own processes. Off by default; see FocusPlayService for how the original plan is kept safe.</summary>
public partial class LibraryViewModel
{
    /// <summary>Makes the Windows power-plan access the library uses. Tests replace it, so no test can ever change a real PC's power plan.</summary>
    internal static Func<IPowerPlans> PowerPlansFactory { get; set; } = () => new PowerPlans();

    private IPowerPlans _powerPlans = PowerPlansFactory();
    private FocusPlayService? _focusPlay;

    /// <summary>The Windows power plans; replaced in tests so no real power plan is ever changed.</summary>
    internal IPowerPlans PowerPlansService
    {
        get => _powerPlans;
        set
        {
            _powerPlans = value;
            _focusPlay = null;
            _focusPlayCheck = null;
            FocusPlayChecked = false;
            FocusPlayAvailable = false;
        }
    }

    private FocusPlayService FocusPlayControl => _focusPlay ??= new FocusPlayService(_powerPlans, _settings, SaveSettingsOnUiThread);

    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    /// <summary>The availability check runs on a worker thread, but the settings object and its file belong to the UI thread (play time is saved there), so a
    /// save asked for from the worker is carried out on the UI thread: two saves at once would collide on the file, and one while the UI edits a list would fail.</summary>
    private void SaveSettingsOnUiThread()
    {
        if (_uiContext is null || SynchronizationContext.Current == _uiContext)
            _settingsService.Save(_settings);
        else
            _uiContext.Send(_ => _settingsService.Save(_settings), null);
    }

    // ---- Is Focus play possible on this PC? Found out by trying, once per run, when Settings > Performance is first opened. ----

    /// <summary>False until the check finds that this PC can switch to a high performance plan; the Focus play switch stays off-limits until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FocusPlayStatusText))]
    private bool _focusPlayAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FocusPlayStatusText))]
    private bool _focusPlayChecked;

    private string _focusPlayProblem = "";
    private Task? _focusPlayCheck;

    /// <summary>"Checking this PC...", the reason Focus play can't be used here, or nothing when it can.</summary>
    public string FocusPlayStatusText => !FocusPlayChecked ? "Checking whether this PC can use it..." : FocusPlayAvailable ? "" : _focusPlayProblem;

    public bool HasFocusPlayStatus => FocusPlayStatusText.Length > 0;

    partial void OnFocusPlayAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(HasFocusPlayStatus));
        UpdatePowerRow();
    }

    partial void OnFocusPlayCheckedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasFocusPlayStatus));
        UpdatePowerRow();
    }

    /// <summary>Starts the check (once; asking again while it runs or after it has run does nothing). It runs off the UI thread, because switching the
    /// power plan can take a moment.</summary>
    public Task CheckFocusPlayAvailabilityAsync()
    {
        if (_focusPlayCheck is not null)
            return _focusPlayCheck;

        return _focusPlayCheck = RunFocusPlayCheckAsync();
    }

    private async Task RunFocusPlayCheckAsync()
    {
        FocusPlayAvailability result;
        try
        {
            var service = FocusPlayControl;
            result = await Task.Run(service.CheckAvailability);
        }
        catch (Exception ex)
        {
            Logger.Warn("Focus play: the availability check failed.", ex);
            result = new(false, "Focus play couldn't check this PC's power plans.");
        }

        _focusPlayProblem = result.Message;
        FocusPlayAvailable = result.Available;
        FocusPlayChecked = true;
        if (!result.Available)
            Logger.Info($"Focus play isn't available on this PC: {result.Message}");
    }

    [ObservableProperty]
    private bool _focusPlayEnabled;

    partial void OnFocusPlayEnabledChanged(bool value)
    {
        _settings.FocusPlay = value;
        _settingsService.Save(_settings);
        RefreshGameTweakRows(); // the list shows the same switch
        if (!value)
            EndFocusPlay(); // turned off mid-game: the plan goes back now
    }

    [ObservableProperty]
    private bool _focusPlayOnlyWhenPluggedIn = true;

    partial void OnFocusPlayOnlyWhenPluggedInChanged(bool value)
    {
        _settings.FocusPlayOnlyWhenPluggedIn = value;
        _settingsService.Save(_settings);
    }

    /// <summary>Called just before a game is launched from here. True when this launch switched the power plan (so it, and only it, may undo the switch if the
    /// launch fails: a switch already in force belongs to a game that is still running).</summary>
    internal bool BeginFocusPlay() => BeginFocusPlay(FocusPlayEnabled);

    /// <summary>Same, for a launch that was asked for the plan (a game's own list can ask for it while the default list does not).</summary>
    internal bool BeginFocusPlay(bool wanted)
    {
        if (!wanted)
            return false;

        try
        {
            var result = FocusPlayControl.Begin(FocusPlayOnlyWhenPluggedIn);
            Logger.Info($"Focus play: {result.Outcome}. {result.Message}".TrimEnd());
            if (result.Outcome is FocusPlayOutcome.Switched or FocusPlayOutcome.NotAvailable && !string.IsNullOrEmpty(result.Message))
                StatusText = result.Message;

            return result.Outcome == FocusPlayOutcome.Switched;
        }
        catch (Exception ex)
        {
            // Never let a power-plan problem stop a game from starting.
            Logger.Warn("Focus play failed; launching anyway.", ex);
            return false;
        }
    }

    /// <summary>Puts the original power plan back when the game has ended (or could not be found), the app closes, or the setting is turned off.
    /// Also runs at start, which undoes a switch an earlier crash or power cut never got to undo. Does nothing when nothing was switched.</summary>
    public void EndFocusPlay()
    {
        try
        {
            FocusPlayControl.End();
        }
        catch (Exception ex)
        {
            Logger.Warn("Focus play: putting the power plan back failed.", ex);
        }
    }

    /// <summary>Called with the ids of the game's processes as they are found: raises them to High priority when the game is set to it. Best effort - a game that
    /// refuses (run as administrator, anti-cheat) is reported, not treated as an error. Every process is named in the log with what happened to it.</summary>
    internal void OnGameProcessesFound(GameEntry game, IReadOnlySet<int> processIds)
    {
        // The per-game switch is the person's own choice for this game: it does not wait on the power plan being on as well.
        if (processIds.Count == 0 || !GetRaiseGamePriority(game.Id))
            return;

        var results = GamePriority.RaiseEach(processIds);
        LogRaise(game, results);
        HandleRefused(game, results);
        if (results.All(r => !r.Raised) && !results.Any(r => r.Denied))
            StatusText = $"High priority: {game.Name}'s processes didn't allow it - Windows or the game's protection refused.";
    }

    internal bool GetPriorityNeedsHelper(string gameId) => _settings.Overrides.GetValueOrDefault(gameId)?.PriorityNeedsHelper ?? false;

    private void SetPriorityNeedsHelper(string gameId, bool value)
    {
        if (!_settings.Overrides.TryGetValue(gameId, out var over))
        {
            if (!value)
                return;

            over = new GameOverride();
            _settings.Overrides[gameId] = over;
        }

        if (over.PriorityNeedsHelper == value)
            return;

        over.PriorityNeedsHelper = value;
        _settingsService.Save(_settings);
    }

    /// <summary>Programs of the game that refused High priority with "access denied" (their protection does not let the launcher change them). Their file names are
    /// remembered, and the next launch from here asks Windows once to start exactly those at High priority itself - which no protection can refuse, and which never
    /// needs asking again.</summary>
    private void HandleRefused(GameEntry game, IReadOnlyList<RaiseResult> results)
    {
        var denied = results.Where(r => r.Denied).ToList();
        if (denied.Count == 0)
            return;

        RememberRefusedPrograms(game, denied.Select(r => r.Name));
        SetPriorityNeedsHelper(game.Id, true);
        var pending = PriorityImageNamesOf(game.Id).Any(n => !PriorityRegistry.IsApplied(n));
        Logger.Info($"High priority: '{game.Name}' pid {string.Join(", ", denied.Select(r => r.Id))} refused it from the launcher (access denied)."
            + (pending ? " The next launch from here will ask Windows once to start it at High priority itself." : ""));
        if (pending)
            StatusText = $"{game.Name} blocks High priority from the launcher. Start it from here next time: Windows will ask permission once, and from then on it starts at High priority with no prompt.";
    }

    private static void LogRaise(GameEntry game, IReadOnlyList<RaiseResult> results)
    {
        foreach (var r in results)
        {
            Logger.Info(r.Raised
                ? $"High priority: '{game.Name}' {r.Name} (pid {r.Id}) is on High."
                : $"High priority: '{game.Name}' {r.Name} (pid {r.Id}) would not take it ({r.Why}).");
        }
    }

    /// <summary>The game's own process is often not there yet when it is first noticed (a launcher or an anti-cheat stub comes first, the game itself a few seconds
    /// later), so raising only what was running at that moment left the game on Normal. This keeps looking while the session lasts and raises any process of the game it
    /// has not tried yet - looking for new processes every <paramref name="quick"/> (2 s) for the first <paramref name="quickFor"/> (3 minutes), then every
    /// <paramref name="slow"/> (15 s) - and every <paramref name="quick"/> it asks Windows again what the raised processes are on, because a game (or its anti-cheat)
    /// can put its priority back, and a priority that is Normal for twenty seconds is not what was asked for. Ends with <paramref name="ct"/> (the session).</summary>
    internal async Task KeepGamePriorityAsync(GameEntry game, Func<IReadOnlyCollection<int>> findRunning, CancellationToken ct,
        TimeSpan? quick = null, TimeSpan? slow = null, TimeSpan? quickFor = null)
    {
        var every = quick ?? TimeSpan.FromSeconds(2);
        var then = slow ?? TimeSpan.FromSeconds(15);
        var quickWindow = quickFor ?? TimeSpan.FromMinutes(3);
        var started = DateTime.UtcNow;
        var lastLookedForNew = DateTime.MinValue;
        var tried = new HashSet<int>();
        var raisedOk = new Dictionary<int, DateTime>();   // pid -> when it was last raised
        var resets = new Dictionary<int, int>();          // pid -> how many times it was put back
        var protectedPids = new HashSet<int>();           // pid -> its protection refuses us: asking again every 2 s changes nothing and fills the log
        var told = false;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(every, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!GetRaiseGamePriority(game.Id))
                continue;

            // 1. What was raised, is it still raised? Asking is cheap (a handful of processes), so this is every tick.
            foreach (var id in raisedOk.Keys.ToList())
            {
                var now = GamePriority.Current(id);
                if (now is null)
                {
                    raisedOk.Remove(id); // gone
                    protectedPids.Remove(id);
                }
                else if (protectedPids.Contains(id))
                {
                    // Already known to refuse us: not asked again (see below).
                }
                else if (now is not ("High" or "RealTime"))
                {
                    var count = resets[id] = resets.GetValueOrDefault(id) + 1;
                    var held = DateTime.UtcNow - raisedOk[id];
                    Logger.Warn($"High priority: '{game.Name}' pid {id} is on {now} again after {held.TotalSeconds:0} s (put back #{count}) - raising it again.");
                    if (count == 5)
                        Logger.Warn($"High priority: '{game.Name}' pid {id} keeps being put back by the game or its protection; the launcher keeps raising it every {every.TotalSeconds:0} s.");

                    var again = GamePriority.RaiseEach([id]);
                    LogRaise(game, again);
                    HandleRefused(game, again);
                    if (again.Any(r => r.Raised))
                    {
                        raisedOk[id] = DateTime.UtcNow;
                    }
                    else if (again.Any(r => r.Denied))
                    {
                        // The game lowered its own priority and its protection will not let the launcher raise it again. Windows' start-at-High setting only works when a
                        // program is created, so nothing more can be done from here for this process: say so once, and stop asking.
                        protectedPids.Add(id);
                        Logger.Warn($"High priority: '{game.Name}' pid {id} lowered its own priority to {now} and its protection refuses the launcher - not asking again for this process.");
                        StatusText = $"{game.Name} started at High priority, then lowered it to {now} itself, and its protection won't let Axis change it back.";
                    }
                }
            }

            // 2. Any process of the game it has not tried yet.
            if (DateTime.UtcNow - started >= quickWindow && DateTime.UtcNow - lastLookedForNew < then)
                continue;

            lastLookedForNew = DateTime.UtcNow;
            IReadOnlyCollection<int> running;
            try
            {
                running = await Task.Run(findRunning, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.Warn($"High priority: could not look for '{game.Name}' processes this time.", ex);
                continue;
            }

            var fresh = running.Where(tried.Add).ToList();
            if (fresh.Count == 0)
                continue;

            var results = GamePriority.RaiseEach(fresh);
            LogRaise(game, results);
            HandleRefused(game, results);
            foreach (var r in results.Where(r => r.Raised))
                raisedOk[r.Id] = DateTime.UtcNow;

            if (!told && results.Any(r => r.Raised))
            {
                told = true;
                StatusText = $"{game.Name} is running at high priority.";
            }
        }
    }

    internal bool GetRaiseGamePriority(string gameId) => _settings.Overrides.GetValueOrDefault(gameId)?.RaiseGamePriority ?? false;

    internal void SetRaiseGamePriority(string gameId, bool value)
    {
        if (!_settings.Overrides.TryGetValue(gameId, out var over))
        {
            if (!value)
                return;

            over = new GameOverride();
            _settings.Overrides[gameId] = over;
        }

        over.RaiseGamePriority = value;
        _settingsService.Save(_settings);
        foreach (var game in _allGames.Where(g => g.Id == gameId))
            game.HighPriority = value;

        // Turned on for a game whose programs refused before: ask Windows once, now, so it starts at High from then on. Turned off: take that setting away again.
        SyncPriorityRegistry(gameId, value);
    }

    /// <summary>The file names this game's programs refused High priority with (and so need Windows' own start-at-High setting), as seen on this PC.</summary>
    internal IReadOnlyList<string> PriorityImageNamesOf(string gameId) => _settings.Overrides.GetValueOrDefault(gameId)?.PriorityImageNames ?? [];

    /// <summary>Asks Windows (once, in its own permission prompt) to set - or, when <paramref name="enable"/> is false, take away - the start-at-High setting for the programs of
    /// this game that need it and are not in that state yet. Does nothing when there are none, so it never prompts for nothing. Off the UI thread: the prompt waits for the person.</summary>
    private void SyncPriorityRegistry(string gameId, bool enable)
    {
        var names = PriorityImageNamesOf(gameId);
        var todo = names.Where(n => PriorityRegistry.IsApplied(n) != enable).ToList();
        if (todo.Count == 0)
            return;

        // Waits for the answer on purpose: Windows' own prompt is modal anyway, and the setting must be in place BEFORE the game's programs are created (it is applied
        // when they start, not afterwards). It is asked at most once per game, so this is not a pause anyone meets twice.
        var done = PriorityRegistry.Request(todo, enable);
        if (done)
            Logger.Info($"Priority registry: {string.Join(", ", todo)} {(enable ? "now start" : "no longer start")} at High priority.");
    }

    /// <summary>Before a game starts: Windows is asked - once, ever - to start the game's own program at High priority itself, so the very first launch is already right and
    /// no permission prompt appears at any launch after it. The program is the game's own executable (from where the launcher found the game), plus any program that
    /// refused High priority at an earlier launch. This replaces the prompt that used to appear at EVERY launch.</summary>
    internal void EnsurePriorityRegistryBeforeLaunch(GameEntry game)
    {
        if (!GetRaiseGamePriority(game.Id))
            return;

        // The game's own program, read from where it was found - never from a list of names.
        if (PriorityImageNamesOf(game.Id).Count == 0
            && game.ExecutablePath is { } exe && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(exe))
            RememberRefusedPrograms(game, [System.IO.Path.GetFileName(exe)]);

        SyncPriorityRegistry(game.Id, enable: true);
    }

    private void RememberRefusedPrograms(GameEntry game, IEnumerable<string?> processNames)
    {
        var names = processNames.Select(PriorityRegistry.ImageNameOf).Where(n => n is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0)
            return;

        if (!_settings.Overrides.TryGetValue(game.Id, out var over))
        {
            over = new GameOverride();
            _settings.Overrides[game.Id] = over;
        }

        var added = names.Where(n => !over.PriorityImageNames.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        if (added.Count == 0)
            return;

        over.PriorityImageNames.AddRange(added);
        _settingsService.Save(_settings);
    }

    /// <summary>The "High priority" item of a game's menu (Axis's card menu, the More menus, the home cards): one click, no page to open first.</summary>
    [RelayCommand]
    private void ToggleHighPriority(GameEntry? game)
    {
        if (game is null)
            return;

        var on = !GetRaiseGamePriority(game.Id);
        SetRaiseGamePriority(game.Id, on);
        StatusText = on
            ? $"{game.Name} will run at high priority while it plays (some games refuse it)."
            : $"{game.Name} runs at normal priority.";
    }
}
