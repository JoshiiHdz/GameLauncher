using System.Runtime.InteropServices;

namespace GameLauncher.Services;

/// <summary>
/// Keeps the screen on and the PC awake while a game runs. A controller is not keyboard or mouse activity, so Windows' idle timer keeps counting during a game played with
/// a pad and the screen (or the whole PC) can go to sleep in the middle of it. This asks Windows, the documented way, to stay awake - and the request lasts only as long as
/// the thread that made it, so it can never outlive the launcher: if the app closes or crashes, Windows is free to sleep again at once.
/// </summary>
public static class KeepAwake
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;
    private const uint DisplayRequired = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private static readonly object Gate = new();
    private static Thread? _holder;
    private static ManualResetEventSlim? _release;

    /// <summary>Test seams: stand in for the real request.</summary>
    internal static Action? BeginForTest { get; set; }
    internal static Action? EndForTest { get; set; }

    /// <summary>True while the request is being held.</summary>
    public static bool IsActive
    {
        get { lock (Gate) return _holder is not null; }
    }

    /// <summary>Starts keeping Windows awake. Does nothing when it already is.</summary>
    public static void Begin()
    {
        if (BeginForTest is { } seam)
        {
            seam();
            return;
        }

        lock (Gate)
        {
            if (_holder is not null)
                return;

            var release = new ManualResetEventSlim(false);
            // The request belongs to the thread that makes it, so a thread of its own holds it until told to let go.
            var holder = new Thread(() =>
            {
                SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired);
                release.Wait();
                SetThreadExecutionState(Continuous);
            })
            {
                IsBackground = true,
                Name = "KeepAwake",
            };

            _release = release;
            _holder = holder;
            holder.Start();
            Logger.Info("Keep awake: asking Windows to keep the screen and PC awake while the game runs.");
        }
    }

    /// <summary>Lets Windows sleep again. Safe to call when nothing was requested.</summary>
    public static void End()
    {
        if (EndForTest is { } seam)
        {
            seam();
            return;
        }

        Thread? holder;
        lock (Gate)
        {
            holder = _holder;
            _holder = null;
            _release?.Set();
            _release = null;
        }

        if (holder is not null)
        {
            holder.Join(2000);
            Logger.Info("Keep awake: Windows may sleep again.");
        }
    }
}
