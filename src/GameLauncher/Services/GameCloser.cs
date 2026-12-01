using System.Diagnostics;

namespace GameLauncher.Services;

/// <summary>What a force close did, for the status line and the log.</summary>
public sealed record CloseResult(int Ended, int Refused);

/// <summary>
/// Ends a running game from the launcher: its processes and everything they started. Works on the process ids the launcher already follows for the game,
/// and says plainly when Windows refuses (an elevated game, or one whose anti-cheat protects its process).
/// </summary>
public static class GameCloser
{
    /// <summary>Ends every process and the processes it started. A process Windows will not let us end is counted as refused; one already gone is skipped.</summary>
    public static CloseResult Force(IEnumerable<int> processIds, Func<int, IGameCloseTarget?>? open = null)
    {
        open ??= OpenReal;
        var ended = 0;
        var refused = 0;

        foreach (var id in processIds)
        {
            using var target = open(id);
            if (target is null)
                continue;

            try
            {
                target.EndTree();
                ended++;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException)
            {
                refused++;
            }
        }

        return new CloseResult(ended, refused);
    }

    private static IGameCloseTarget? OpenReal(int id)
    {
        try
        {
            return new RealTarget(Process.GetProcessById(id));
        }
        catch (ArgumentException)
        {
            return null; // not running any more
        }
    }

    private sealed class RealTarget(Process process) : IGameCloseTarget
    {
        public void EndTree() => process.Kill(entireProcessTree: true);

        public void Dispose() => process.Dispose();
    }
}

/// <summary>One process of a game, as far as ending it goes. A seam so the logic is tested without ending real programs.</summary>
public interface IGameCloseTarget : IDisposable
{
    /// <summary>Ends the process and everything it started. Throws when Windows refuses.</summary>
    void EndTree();
}
