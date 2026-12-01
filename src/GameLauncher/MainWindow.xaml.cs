using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Services.SessionTracking;
using GameLauncher.ViewModels;
using Wpf.Ui.Controls;

namespace GameLauncher;

public partial class MainWindow : FluentWindow
{
    private readonly GameSessionWatcher _sessionWatcher = new();

    // Reads DataContext fresh on every call (via WindowExitDiagnosticsEnabled below) rather than
    // capturing `vm` once, so replacing the context cannot leave diagnostics using stale settings.
    private readonly GameSessionOrchestrator _sessionOrchestrator;

    private CancellationTokenSource? _sessionCts;
    private GameEntry? _watchedGame;
    private int _watchedSessionId;
    private readonly CancellationTokenSource _externalMonitorCts = new();
    private bool _runtimeStarted;

    private bool WindowExitDiagnosticsEnabled() => (DataContext as LibraryViewModel)?.EnableWindowExitDiagnostics ?? false;

    public MainWindow() : this(new LibraryViewModel(), startRuntimeServices: true)
    {
    }

    // Hosts the actual markup with isolated settings in WPF tests, without scanning the machine,
    // starting network lookups, or configuring the real tray icon merely to test a sidebar.
    internal MainWindow(LibraryViewModel viewModel, bool startRuntimeServices, bool? openPerSetting = null)
    {
        ThemeManager.EnsureLoaded(viewModel.AppearanceTheme); // the theme's resources must exist before the markup that reads them is built
        InitializeComponent();
        DataContext = viewModel;
        InitializeShell();
        InitializeAppearance(viewModel);
        InitializeController(viewModel, startRuntimeServices);
        _sessionOrchestrator = new GameSessionOrchestrator(_sessionWatcher, WindowExitDiagnosticsEnabled);
        SizeToDisplay();

        // Opens maximized unless the user turned that off. Tests build the window with runtime services off, and keep the size they set
        // (unless a test asks for the real behaviour with openPerSetting).
        if ((openPerSetting ?? startRuntimeServices) && viewModel.StartMaximized)
            WindowState = WindowState.Maximized;

        // The last state the window was SHOWN in (maximized or normal, never minimized): what it comes back to when it returns from the tray or the taskbar.
        _shownState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
                _shownState = WindowState;
        };

        // Restoring from maximized (or reopening where it was left on another monitor or resolution) must not leave the bottom of the window under the
        // taskbar: keep a normal window inside its monitor's work area. Tests place their windows off screen on purpose, so only the real app does this.
        if (startRuntimeServices)
        {
            StateChanged += (_, _) =>
            {
                if (WindowState == WindowState.Normal)
                    Dispatcher.BeginInvoke(() => WindowWorkArea.Clamp(this), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            Loaded += (_, _) => WindowWorkArea.Clamp(this);
        }

        Loaded += async (_, _) =>
        {
            if (!startRuntimeServices || _runtimeStarted)
                return;

            if (DataContext is not LibraryViewModel vm)
                return;

            _runtimeStarted = true;

            TrayIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty);

            vm.GameLaunched += OnGameLaunched;
            vm.RunningProcessIds = game => RunningProcessFinder(game)(); // what Force close ends
            vm.CancelLaunch = CancelLaunchOf;
            vm.ConfirmLaunchBlocked = (blocked, running) => AppShell.Confirm(
                $"Can't start {blocked.Name}",
                $"{running.Name} is still {(running.IsStarting ? "starting" : "running")}, and only one game can run at a time.\n\n"
                + $"Close {running.Name} now? Anything unsaved in it will be lost.",
                yes: $"Close {running.Name}", no: "Not now", warning: true);

            // "Running · 12 min" on the Now playing bar moves once a second, and only while something is running.
            var playingClock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            playingClock.Tick += (_, _) =>
            {
                if (vm.HasPlayingGames)
                    vm.RefreshPlayingStatus();
            };
            playingClock.Start();
            vm.ExternalGameDetected += OnExternalGameDetected;
            _ = vm.MonitorExternalGamesAsync(_externalMonitorCts.Token);
            vm.VibrantBackgroundChanged += ApplyBackdrop;
            ApplyBackdrop(vm.VibrantBackground);

            UpdateGlobalHotkey(vm);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LibraryViewModel.GlobalHotkeyEnabled))
                    UpdateGlobalHotkey(vm);
            };
            ThemeState.Instance.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ThemeState.ShortcutsEnabled))
                    UpdateGlobalHotkey(vm); // given back when a console theme is chosen, taken again when Axis is
            };

            // Covers both launching a game and minimizing by hand.
            StateChanged += (_, _) =>
            {
                if (WindowState == WindowState.Minimized)
                    MemoryTrimmer.Trim("window minimized");
            };

            // The minimize button (or any minimize) goes to the tray instead of the taskbar when the setting is on. Deferred so the window
            // is not hidden from inside its own state-change notification; RestoreFromTray already brings back a hidden or minimized window.
            StateChanged += (_, _) =>
            {
                if (WindowState == WindowState.Minimized && vm.MinimizeToTrayOnMinimize)
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (WindowState == WindowState.Minimized && vm.MinimizeToTrayOnMinimize && IsVisible)
                            HideToTray();
                    });
            };

            await vm.RefreshCommand.ExecuteAsync(null);

            // ShowWhatsNew is only ever true on the one launch right after DownloadUpdateAsync applied
            // an update and restarted the app (see PendingUpdateNotesService) - shown after the scan,
            // not before, so it appears in front of the user's actual library rather than the empty
            // state.
            if (vm.ShowWhatsNew)
            {
                AppShell.ShowModal("What's New", new WhatsNewDialog(vm));

                // Only reached once the card has actually closed, regardless of how (the "Got it"
                // button, its close button, Esc, ...) - the marker is only deleted here,
                // never at read time, so the notes survive to try again on a later launch if the app
                // never gets this far (a crash, a forced shutdown, a scan that hangs).
                vm.AcknowledgeWhatsNew();
            }
        };

        Closed += (_, _) =>
        {
            _hotkey?.Dispose();
            _externalMonitorCts.Cancel();
            viewModel.StopPassiveTracking();
            viewModel.EndFocusPlay();
            viewModel.EndGameTweaks();
            if (_watchedGame is { } game) viewModel.MarkGameNotRunning(game, _watchedSessionId);
            _sessionCts?.Cancel();
            TrayIcon.Dispose();
        };
    }

    private GlobalHotkeyService? _hotkey;

    /// <summary>Gives up on a launch that never produced a game (Force close on a game that is only "Starting"): the watch stops, the game stops being Running,
    /// and whatever the launch switched on (the power plan, the tweaks) is put back. Without this a launch that goes nowhere would keep every other game from starting.</summary>
    private void CancelLaunchOf(GameEntry game)
    {
        if (DataContext is not LibraryViewModel vm || _watchedGame is null || _watchedGame.Id != game.Id)
            return;

        Logger.Info($"Launch of '{game.Name}' given up on.");
        var sessionId = _watchedSessionId;
        _sessionCts?.Cancel();
        vm.EndFocusPlay();
        vm.EndGameTweaks();
        vm.MarkGameNotRunning(game, sessionId);
        _watchedGame = null;
    }

    /// <summary>Maximized or Normal: how the window was last on screen, so putting it away (to the tray, or minimized while a game runs) and bringing it back
    /// does not change its size.</summary>
    private WindowState _shownState = WindowState.Normal;

    /// <summary>Registers (or gives back) Ctrl+Alt+Space to match the setting. If another program already has the combination the
    /// launcher simply runs without a hotkey - Ctrl+K inside the window still works.</summary>
    private void UpdateGlobalHotkey(LibraryViewModel vm)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        if (!vm.GlobalHotkeyEnabled || !ThemeState.Instance.ShortcutsEnabled)
            return;

        _hotkey = GlobalHotkeyService.TryRegister(this, Key.Space, ModifierKeys.Control | ModifierKeys.Alt);
        if (_hotkey is not null)
        {
            _hotkey.Pressed += () => Dispatcher.BeginInvoke(() =>
            {
                RestoreFromTray();
                vm.ShowCommandPaletteCommand.Execute(null);
            });
        }
    }

    private async void OnGameLaunched(GameEntry game, Process? started)
    {
        if (DataContext is not LibraryViewModel vm)
            return;

        // Session tracking (and so the "Running" badge and LibraryViewModel's update guard) runs
        // regardless of the tray setting - MinimizeToTrayWhileGaming only decides whether the window
        // also hides/restores itself. Routed through the view model rather than setting
        // GameEntry.IsRunning directly, so its running-game tracking (which survives a rescan
        // replacing every GameEntry) can never drift out of sync with the badge. The returned session
        // id is what makes the cleanup call below safe regardless of call order: relaunching this
        // exact game after a refresh means the superseded entry and the new one share the same game
        // id, so only a session id - not the game id - can tell "the session being cleaned up" apart
        // from "the session that just replaced it."
        var previousSessionId = _watchedSessionId;
        _watchedSessionId = vm.MarkGameRunning(game);

        // Only one game session is tracked at a time; launching again supersedes the previous watch.
        // Clear the superseded game's badge right here, rather than trusting the cancelled watch to
        // do it on its way out - WaitForExitAsync swallows OperationCanceledException internally on
        // every await path and returns a plain bool instead, so the code below can't reliably tell
        // "cancelled" apart from "exited" for the game that just got superseded.
        //
        // Called unconditionally whenever a previous session existed - deliberately NOT skipped when
        // `previouslyWatched` happens to be the exact same GameEntry instance being relaunched (a real,
        // confirmed leak in an earlier version of this method: skipping the call meant the superseded
        // session's own entry in LibraryViewModel's internal session-tracking map was never retired,
        // since neither this call nor the cancelled watch's own OperationCanceledException path below
        // ever reached MarkGameNotRunning for it). MarkGameNotRunning's own session-ownership check
        // (comparing sessionId against whichever session is CURRENTLY canonical - already the new one,
        // since MarkGameRunning above already ran) is what correctly leaves the badge alone for a same-
        // instance relaunch while still retiring the stale session entry - the same mechanism that
        // already protects the ordinary "different game" case, just no longer bypassed here.
        _sessionCts?.Cancel();
        if (_watchedGame is { } previouslyWatched)
            vm.MarkGameNotRunning(previouslyWatched, previousSessionId);
        _watchedGame = game;

        _sessionCts = new CancellationTokenSource();
        var token = _sessionCts.Token;

        // High priority is raised on what the watch finds first, and then kept up for the whole session: the game's own process usually starts after the launcher or
        // anti-cheat stub that was noticed first.
        if (vm.GetRaiseGamePriority(game.Id))
            _ = vm.KeepGamePriorityAsync(game, RunningProcessFinder(game), token);

        // Captured locally rather than read from _watchedSessionId after the await below: a newer
        // launch can overwrite that field (and _watchedGame) before this session's watch resolves,
        // and the cleanup call at the end of this method must always identify *this* session, not
        // whatever the field currently holds.
        var sessionId = _watchedSessionId;

        // The window is only ever given back if this launch put it away, so with "Minimize when a game starts" off nothing here touches it.
        var putAway = vm.MinimizeOnGameStart;
        var awayNow = false;

        void PutWindowAway()
        {
            awayNow = true;
            if (vm.MinimizeToTrayWhileGaming)
            {
                Logger.Info($"Hiding to tray while '{game.Name}' runs.");
                HideToTray();
            }
            else
            {
                Logger.Info($"Minimizing while '{game.Name}' runs.");
                WindowState = WindowState.Minimized;
            }
        }

        // The window goes away when the GAME is on screen - not when something was merely started. What starts first is often only a bootstrapper: Apex's exe
        // lived 0.1 s and handed over to the EA app's update; a launch link (steam://, uplay://, the Xbox app) hands back its own handler; any of them may never
        // produce a game at all (not signed in, an update, a prompt). Hiding at that moment left the person with no window - or a window that hid and came straight
        // back. So the launcher stays where it is until a window of the game is really showing, and a launch that goes nowhere never hides it.
        var seenRunning = false;
        var endedForLookAgain = false;

        if (!putAway)
            Logger.Info($"Staying in place while '{game.Name}' runs (minimize on game start is off).");
        else
            Logger.Info($"'{game.Name}': the window goes away once the game's own window is on screen.");

        // And it is given back as soon as the GAME's window is closed, not when its last process ends: a game's processes (anti-cheat, a launcher stub) can
        // outlive its window by many seconds. See GameWindowPresence for what counts as closed and how a game that only changes screens is told apart.
        using var windowWatchCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (putAway)
            _ = WatchGameWindowAsync(windowWatchCts.Token);

        async Task WatchGameWindowAsync(CancellationToken windowToken)
        {
            var options = GameSessionWatcherOptions.Default;
            var presence = new GameWindowPresence(minimumUp: options.ChainConfirmationThreshold, debounce: options.LongSessionHandoffCheck);
            var runningIds = RunningProcessFinder(game);
            DateTime? processesSince = null;  // since when something of the game has been running without a break
            var givenBackForClose = false;    // the window was closed: the processes shutting down must not put the launcher away again

            try
            {
                while (!windowToken.IsCancellationRequested)
                {
                    await Task.Delay(options.HandoffPollInterval, windowToken);
                    var ids = await Task.Run(() => runningIds(), windowToken);
                    var anyWindow = WindowProbe.AnyVisibleWindow([.. ids]);
                    processesSince = ids.Count > 0 ? processesSince ?? DateTime.UtcNow : null;

                    // Put the launcher away: the game's window is up - or, for a game whose window this cannot see, once it has plainly been running as long as a real
                    // session takes to be confirmed (the watcher's own bar), so the setting is never left doing nothing.
                    TimeSpan? runningFor = processesSince is { } since ? DateTime.UtcNow - since : null;
                    if (WindowAwayRule.ShouldPutAway(awayNow, givenBackForClose, anyWindow, runningFor, options.ChainConfirmationThreshold))
                    {
                        Logger.Info($"'{game.Name}': {(anyWindow ? "its window is on screen" : "it has been running a while")} - putting the launcher away.");
                        PutWindowAway();
                    }

                    switch (presence.Observe(anyWindow, DateTimeOffset.UtcNow))
                    {
                        case WindowPresenceChange.Closed when awayNow:
                            Logger.Info($"'{game.Name}': its window is closed (the game's processes may still be shutting down) - bringing the launcher back.");
                            awayNow = false;
                            givenBackForClose = true;
                            RestoreFromTray();
                            break;
                        case WindowPresenceChange.Reopened:
                            givenBackForClose = false;
                            if (!awayNow)
                            {
                                Logger.Info($"'{game.Name}': a window is back - putting the launcher away again.");
                                PutWindowAway();
                            }

                            break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The launch is over or was superseded.
            }
        }

        var firstPass = true;
        bool exited;
        try
        {
            exited = await LaunchWatch.RunAsync(
                (outcome, onProcesses) =>
                {
                    // The started process only means something to the first pass; later passes look the game up by what is running.
                    var process = firstPass ? started : null;
                    firstPass = false;
                    return _sessionOrchestrator.WaitForExitAsync(sessionId, game, process, token, onProcesses, outcome, LauncherUpdateSignal.For(game));
                },
                onUnconfirmedExit: () =>
                {
                    // What was followed ended without ever being the real game (a stub, a helper, an anti-cheat starter): the game may only be slow.
                    // The window comes back now, in case nothing more ever starts, and the watch goes on.
                    Logger.Info($"'{game.Name}': what was followed ended before the game was up - looking for it to start.");
                    if (putAway && awayNow)
                    {
                        awayNow = false;
                        RestoreFromTray();
                    }

                    // The Running badge and the game's tweaks end now, as they always did - a game closed within its first minute must not look
                    // like it is still running while the look-again goes on. If the game does start after all, it is marked running again below.
                    vm.EndFocusPlay();
                    vm.EndGameTweaks();
                    vm.MarkGameNotRunning(game, sessionId);
                    endedForLookAgain = true;
                },
                onGameFoundAgain: () => Dispatcher.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    if (endedForLookAgain)
                    {
                        endedForLookAgain = false;
                        sessionId = vm.MarkGameRunning(game);
                        _watchedSessionId = sessionId;
                        vm.MarkGameStarted(game, sessionId); // it was just seen running
                    }

                    // (The window goes away again by itself, once the game's window is on screen: see WatchGameWindowAsync.)
                }),
                onProcesses: ids =>
                {
                    vm.OnGameProcessesFound(game, ids);
                    if (seenRunning || ids.Count == 0)
                        return;

                    seenRunning = true;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (token.IsCancellationRequested)
                            return;

                        vm.MarkGameStarted(game, sessionId); // from here it is Running, and its play time counts
                    });
                },
                token);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer launch - that launch already cleared this game's badge above.
            return;
        }
        finally
        {
            windowWatchCts.Cancel();
        }

        if (token.IsCancellationRequested)
            return;

        // The game has ended, or was never found (nothing more to wait for either way): Focus play puts the power plan back.
        vm.EndFocusPlay();
        vm.EndGameTweaks();

        // If the game's processes were never found, leave the window hidden (and the badge showing)
        // rather than assuming it's closed - it's most likely still running, and the tray icon is
        // the way back regardless.
        if (!exited)
            return;

        vm.MarkGameNotRunning(game, sessionId);

        // Restore regardless of which way the window was put away - RestoreFromTray() handles a
        // plain minimized window fine too (Show()/WindowState=Normal/Activate all still apply, and
        // collapsing an already-collapsed tray icon is a no-op). Previously this only ran when
        // MinimizeToTrayWhileGaming was on, so with that setting off the window stayed minimized on
        // the taskbar forever after the game closed - IsRunning cleared correctly, but nothing ever
        // brought the window back, which read as "it doesn't reopen when the game closes."
        if (putAway && awayNow)
            RestoreFromTray();
    }

    /// <summary>A game was started outside the launcher (from Steam, the Epic launcher, the Xbox app, a shortcut) and has just been seen running: it gets what a game
    /// started from here gets - the memory trim when that tweak is on, and High priority when the game is set to it (kept up until the game is gone).</summary>
    private void OnExternalGameDetected(GameEntry game, CancellationToken token)
    {
        if (DataContext is not LibraryViewModel vm)
            return;

        Logger.Info($"External game '{game.Name}': applying what is on for it (memory trim {(vm.TweaksForGame(game.Id).Contains(GameTweakCatalog.MemoryTrimId) ? "on" : "off")}, high priority {(vm.GetRaiseGamePriority(game.Id) ? "on" : "off")}).");
        if (vm.TweaksForGame(game.Id).Contains(GameTweakCatalog.MemoryTrimId))
            vm.FreeMemoryBeforeLaunch(game.InstallDir);

        _ = vm.KeepGamePriorityAsync(game, RunningProcessFinder(game), token);
    }

    /// <summary>A function that lists the ids of the game's processes running now. The exe names are read from the install folder at most every 30 seconds; it is
    /// called off the UI thread.</summary>
    private Func<IReadOnlyCollection<int>> RunningProcessFinder(GameEntry game)
    {
        HashSet<string>? names = null;
        var readAt = DateTime.MinValue;
        return () =>
        {
            if (names is null || DateTime.UtcNow - readAt > TimeSpan.FromSeconds(30))
            {
                names = _sessionWatcher.CandidateNamesFor(game);
                readAt = DateTime.UtcNow;
            }

            return _sessionWatcher.RunningIdsNow(game, names);
        };
    }

    private void HideToTray()
    {
        TrayIcon.Visibility = Visibility.Visible;
        Hide();
        MemoryTrimmer.Trim("hidden to tray");
    }

    /// <summary>
    /// Windows enforces a well-documented restriction (the foreground-lock): a background process
    /// cannot forcibly steal focus from whatever currently owns it. After sitting hidden in the tray
    /// while a game owned focus, a plain Activate() call can silently do nothing - no exception, no
    /// log signal, the window just stays exactly where it was. This is the standard failure mode for
    /// tray-icon apps specifically, and the Topmost-toggle below is the standard, widely-used
    /// workaround: forcing the window topmost and immediately releasing it makes Windows actually
    /// bring it to the front, where Activate() alone could not.
    ///
    /// Also called by App.OnStartup's single-instance listener: a second launch attempt (double-
    /// clicking the exe/shortcut again) signals this instance instead of opening a duplicate window,
    /// and lands here whether this window was hidden to tray, minimized, or just sitting behind
    /// other windows - every one of those needs the same "get to the front" handling.
    /// </summary>
    public void RestoreFromTray()
    {
        Logger.Info("Restoring window from tray.");
        Show();

        // Back to how it was shown before it was put away: a launcher that was full-screen when the game started comes back full-screen, not as a smaller window.
        WindowState = _shownState;
        Activate();

        Topmost = true;
        Topmost = false;
        Focus();

        TrayIcon.Visibility = Visibility.Collapsed;
    }

    private void TrayIcon_Restore(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayExit_Click(object sender, RoutedEventArgs e)
    {
        _sessionCts?.Cancel();
        TrayIcon.Dispose();
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Applies the backdrop via WindowBackdrop rather than the FluentWindow.WindowBackdropType
    /// property: setting that property after the window has loaded makes WPF-UI re-run
    /// SetWindowChrome(), which throws on the already-attached chrome Freezable and kills the app.
    /// Wrapped defensively - a cosmetic effect must never be able to take the launcher down.
    /// </summary>
    private void ApplyBackdrop(bool vibrant)
    {
        try
        {
            if (vibrant)
                WindowBackdrop.ApplyBackdrop(this, WindowBackdropType.Acrylic);
            else
                WindowBackdrop.RemoveBackdrop(this);
        }
        catch (Exception ex)
        {
            Logger.Warn("Couldn't apply the window backdrop; continuing without it.", ex);
        }
    }

    /// <summary>
    /// Opens at a size proportional to the display rather than a fixed 1180x760, which was cramped on a
    /// large monitor and close to full-screen on a small laptop. Runs in the constructor, before the
    /// window is shown, so WindowStartupLocation="CenterScreen" centres the size actually used.
    ///
    /// Measured against the WORK AREA, not the full screen, so the taskbar never ends up underneath the
    /// window. The upper caps matter on ultrawides: a straight percentage there would stretch the
    /// library into one enormous row of cards, which is worse than simply being wide enough.
    /// </summary>
    private void SizeToDisplay()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0)
            return; // no usable work area reported - keep the XAML defaults

        const double widthFraction = 0.80;
        const double heightFraction = 0.86;
        const double maxWidth = 1800;
        const double maxHeight = 1200;

        Width = Math.Clamp(work.Width * widthFraction, MinWidth, Math.Min(maxWidth, work.Width));
        Height = Math.Clamp(work.Height * heightFraction, MinHeight, Math.Min(maxHeight, work.Height));
    }

    /// <summary>Forwards the wheel from the horizontal "Recently played" strip up to the page beneath it.
    /// A nested ScrollViewer marks MouseWheel handled even when it has no room to scroll in that
    /// direction, so without this the page stops scrolling the moment the pointer is over that row -
    /// which, since the row is full of cards, reads as "scrolling breaks over a card".</summary>
    private void HorizontalStrip_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not UIElement strip || e.Handled)
            return;

        e.Handled = true;
        var bubbled = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = strip,
        };

        // Raised on the PARENT, not on the strip: raising it here would come straight back to this
        // handler and the wheel would go nowhere.
        (VisualTreeHelper.GetParent(strip) as UIElement)?.RaiseEvent(bubbled);
    }

    protected override void SetWindowChrome()
    {
        base.SetWindowChrome();
        if (WindowChrome.GetWindowChrome(this) is not { } chrome) return;
        // Keep FluentWindow's resize border/backdrop settings, but restore a real non-client caption.
        // DragMove alone cannot provide Windows' maximized-to-restored drag behavior.
        var captionChrome = (WindowChrome)chrome.Clone();
        captionChrome.CaptionHeight = CurrentCaptionHeight;
        WindowChrome.SetWindowChrome(this, captionChrome);
    }

    // The app still draws the caption buttons; their input is excluded from native caption hit testing.
    /// <summary>The 3-dot button on a drive row opens the row's own context menu (the one a right-click opens).</summary>
    private void DriveMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FrameworkElement row, } && row.ContextMenu is { } menu)
        {
            menu.PlacementTarget = row;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        e.Handled = true;
    }

    private void CaptionMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CaptionMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CaptionClose_Click(object sender, RoutedEventArgs e) => Close();
}
