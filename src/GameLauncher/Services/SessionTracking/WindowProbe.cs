using System.Runtime.InteropServices;

namespace GameLauncher.Services.SessionTracking;

/// <summary>Asks Windows whether any of the given processes has a window on screen. Only reads window state; nothing is changed or sent to a window.</summary>
internal static class WindowProbe
{
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x80;

    /// <summary>True when at least one of the processes owns a visible top-level window that is not a tool window (tooltips, overlays, tray helpers).
    /// A minimized window is still visible to Windows, so it counts: a game that is only minimized is not closed.</summary>
    public static bool AnyVisibleWindow(IReadOnlyCollection<int> processIds)
    {
        if (processIds.Count == 0)
            return false;

        var wanted = new HashSet<uint>(processIds.Select(id => (uint)id));
        var found = false;

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (!wanted.Contains(pid) || (GetWindowLong(hwnd, GwlExStyle) & WsExToolWindow) != 0)
                return true;

            found = true;
            return false; // stop looking
        }, IntPtr.Zero);

        return found;
    }
}
