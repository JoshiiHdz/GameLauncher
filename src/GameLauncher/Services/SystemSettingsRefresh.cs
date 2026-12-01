using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GameLauncher.Services;

/// <summary>
/// Tells Windows that a current-user setting was changed in the registry, for the ones it only reads at sign-in unless asked: the keyboard shortcuts of Sticky Keys,
/// Filter Keys and Toggle Keys, and the mouse acceleration. Without this a change made for a game would not be in force until the next sign-in. It sets only the live
/// state - the values the tweak engine writes to (and puts back in) the registry are what lasts - and reads what to set from that registry, so it cannot disagree with it.
/// </summary>
public static class SystemSettingsRefresh
{
    private const uint GetStickyKeys = 0x003A, SetStickyKeys = 0x003B;
    private const uint GetFilterKeys = 0x0032, SetFilterKeys = 0x0033;
    private const uint GetToggleKeys = 0x0034, SetToggleKeys = 0x0035;
    private const uint SetMouse = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct StickyKeys { public uint Size; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ToggleKeys { public uint Size; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterKeys { public uint Size; public uint Flags; public uint WaitMs; public uint DelayMs; public uint RepeatMs; public uint BounceMs; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref StickyKeys value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref ToggleKeys value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref FilterKeys value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] value, uint winIni);

    /// <summary>Puts into force what the registry now says for the settings behind these tweak ids. Does nothing for any other id. Never throws.</summary>
    public static void Apply(IReadOnlyCollection<string> tweakIds)
    {
        try
        {
            if (tweakIds.Contains(GameTweakCatalog.StickyKeysOff.Id))
                ApplyAccessibilityShortcuts();

            if (tweakIds.Contains(GameTweakCatalog.MouseAccelOff.Id))
                ApplyMouseAcceleration();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or System.Security.SecurityException)
        {
            Logger.Warn("Game tweaks: Windows could not be told about a changed setting; it applies at the next sign-in.", ex);
        }
    }

    private static uint FlagsFrom(string key, string fallback)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        return uint.TryParse(k?.GetValue("Flags") as string, out var flags) ? flags : uint.Parse(fallback);
    }

    private static void ApplyAccessibilityShortcuts()
    {
        var shortcuts = GameTweakCatalog.AccessibilityShortcuts;

        var sticky = new StickyKeys { Size = (uint)Marshal.SizeOf<StickyKeys>() };
        if (SystemParametersInfo(GetStickyKeys, sticky.Size, ref sticky, 0))
        {
            sticky.Flags = FlagsFrom(shortcuts[0].Key, shortcuts[0].Default);
            SystemParametersInfo(SetStickyKeys, sticky.Size, ref sticky, 0);
        }

        var filter = new FilterKeys { Size = (uint)Marshal.SizeOf<FilterKeys>() };
        if (SystemParametersInfo(GetFilterKeys, filter.Size, ref filter, 0))
        {
            filter.Flags = FlagsFrom(shortcuts[1].Key, shortcuts[1].Default);
            SystemParametersInfo(SetFilterKeys, filter.Size, ref filter, 0);
        }

        var toggle = new ToggleKeys { Size = (uint)Marshal.SizeOf<ToggleKeys>() };
        if (SystemParametersInfo(GetToggleKeys, toggle.Size, ref toggle, 0))
        {
            toggle.Flags = FlagsFrom(shortcuts[2].Key, shortcuts[2].Default);
            SystemParametersInfo(SetToggleKeys, toggle.Size, ref toggle, 0);
        }
    }

    private static void ApplyMouseAcceleration()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        int Number(string name, int fallback) => int.TryParse(k?.GetValue(name) as string, out var n) ? n : fallback;

        // SPI_SETMOUSE takes: first threshold, second threshold, acceleration (0 off, 1 or 2 on) - the same three numbers the registry holds.
        var values = new[] { Number("MouseThreshold1", 6), Number("MouseThreshold2", 10), Number("MouseSpeed", 1) };
        SystemParametersInfo(SetMouse, 0, values, 0);
    }
}
