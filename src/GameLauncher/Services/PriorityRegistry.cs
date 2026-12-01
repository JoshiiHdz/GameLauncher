using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameLauncher.Services;

/// <summary>
/// Makes Windows start a game's programs at High priority by itself, so the launcher never has to touch a protected process.
///
/// A game whose anti-cheat protects its process refuses a normal program changing its priority ("access denied") - which is why raising it after the game started
/// fails, and why an administrator helper used to be started (and Windows' permission prompt shown) at every launch. Windows has a per-program setting for this:
/// <c>Image File Execution Options\&lt;program&gt;\PerfOptions\CpuPriorityClass</c>. The system itself applies it when the program is created, so no anti-cheat is
/// asked anything. Writing it needs administrator rights, but only ONCE per program (and once more to take it off), not at every launch.
///
/// Only High is ever written. Only the entries this launcher made (marked, see <see cref="MarkerName"/>) are ever changed or removed - an entry someone else set up
/// is left exactly as it is. Which programs is never decided here: the launcher passes the names of the processes that actually refused, seen on the person's PC.
/// </summary>
public static class PriorityRegistry
{
    internal const string Switch = "--priority-registry";

    private const string KeyBase = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string ValueName = "CpuPriorityClass";
    private const int High = 3; // Windows' own number for the High class

    /// <summary>Written beside the priority value, so the launcher can tell its own entry from one made by anyone else.</summary>
    internal const string MarkerName = "AxisGameLauncher";

    private const int MaxNames = 16;

    private static readonly Regex ImageNamePattern = new(@"^[A-Za-z0-9][A-Za-z0-9 ._()\-]{0,95}\.exe$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>A program's file name as Windows keeps it in that setting: a plain file name ending in .exe, nothing like a path or a wildcard.</summary>
    internal static bool IsValidImageName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ImageNamePattern.IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>The setting's name for a process name as the launcher sees it ("FC27" -> "FC27.exe"), or null when that cannot be a program file name.</summary>
    internal static string? ImageNameOf(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName) || processName == "?")
            return null;

        var name = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName : processName + ".exe";
        return IsValidImageName(name) ? name : null;
    }

    // ---- the Windows setting, behind an interface so tests never touch the real registry ------------------------------------

    internal interface IImageOptions
    {
        /// <summary>The program already starts at High because of this setting (whoever made it).</summary>
        bool IsHigh(string imageName);

        /// <summary>Makes the program start at High. Leaves it alone (false) when someone else already set a priority for it.</summary>
        bool SetHigh(string imageName);

        /// <summary>Takes away the launcher's own entry. Leaves it alone (false) when it is not the launcher's.</summary>
        bool Clear(string imageName);
    }

    /// <summary>Test seam for the launcher side (asking Windows for permission): receives the names and whether to set (true) or clear (false); returns whether it worked.</summary>
    internal static Func<IReadOnlyList<string>, bool, bool>? RequestForTest { get; set; }

    /// <summary>Test seam for the read the launcher does without any permission.</summary>
    internal static Func<string, bool>? IsAppliedForTest { get; set; }

    /// <summary>True when the program already starts at High priority because of this setting. Reading it needs no administrator rights.</summary>
    public static bool IsApplied(string imageName)
    {
        if (IsAppliedForTest is { } seam)
            return seam(imageName);

        return IsValidImageName(imageName) && new RegistryImageOptions().IsHigh(imageName);
    }

    // ---- the elevated copy ----------------------------------------------------------------------------------------------------

    /// <summary>The elevated copy's work: <c>--priority-registry set|clear name.exe,name.exe</c>. Returns the exit code: 0 all done, 2 the arguments make no sense, 3 something
    /// was refused or could not be written.</summary>
    internal static int RunFromArguments(IReadOnlyList<string> args, IImageOptions? store = null)
    {
        var at = args.ToList().FindIndex(a => a == Switch);
        if (at < 0 || at + 2 >= args.Count)
            return 2;

        var mode = args[at + 1];
        if (mode is not ("set" or "clear"))
            return 2;

        var names = args[at + 2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(IsValidImageName).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList();
        if (names.Count == 0)
            return 2;

        store ??= new RegistryImageOptions();
        var failed = 0;
        foreach (var name in names)
        {
            try
            {
                var done = mode == "set" ? store.SetHigh(name) : store.Clear(name);
                Logger.Info($"Priority registry: {name} - {(mode == "set" ? (done ? "set to start at High" : "left alone (already has a priority set by someone else)") : (done ? "setting removed" : "left alone (not set by Axis)"))}.");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                failed++;
                Logger.Warn($"Priority registry: {name} could not be changed.", ex);
            }
        }

        return failed == 0 ? 0 : 3;
    }

    // ---- the launcher's side ----------------------------------------------------------------------------------------------------

    /// <summary>Asks Windows for permission (its own prompt) and has the elevated copy set - or take away - the High-at-start setting for these programs. Blocks until the
    /// person has answered, so call it off the UI thread. False when permission was declined or the copy could not start.</summary>
    internal static bool Request(IReadOnlyList<string> imageNames, bool enable)
    {
        var names = imageNames.Where(IsValidImageName).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList();
        if (names.Count == 0)
            return false;

        if (RequestForTest is { } seam)
            return seam(names, enable);

        // Only the launcher itself starts an elevated copy: a test host, or anything else running this code, must never raise a permission prompt.
        if (!ElevatedCleaner.IsTheLauncher || Environment.ProcessPath is not { } exe)
            return false;

        try
        {
            Logger.Info($"Priority registry: asking Windows for permission once to {(enable ? "make" : "stop making")} {string.Join(", ", names)} start at High priority.");
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = true, // required for the "runas" verb: Windows shows its own permission prompt
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"{Switch} {(enable ? "set" : "clear")} {string.Join(',', names)}",
            };

            using var process = Process.Start(start);
            if (process is null)
                return false;

            process.WaitForExit((int)TimeSpan.FromMinutes(10).TotalMilliseconds); // the prompt waits for the person
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Win32Exception ex)
        {
            Logger.Info($"Priority registry: not changed ({ex.Message}) - the permission prompt was probably declined.");
            return false;
        }
    }

    // ---- the real thing ---------------------------------------------------------------------------------------------------------

    private sealed class RegistryImageOptions : IImageOptions
    {
        private static RegistryKey Hklm64() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        public bool IsHigh(string imageName)
        {
            try
            {
                using var hklm = Hklm64();
                using var perf = hklm.OpenSubKey($@"{KeyBase}\{imageName}\PerfOptions");
                return perf?.GetValue(ValueName) is int value && value == High;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }

        public bool SetHigh(string imageName)
        {
            using var hklm = Hklm64();
            using var perf = hklm.CreateSubKey($@"{KeyBase}\{imageName}\PerfOptions", writable: true);
            var existing = perf.GetValue(ValueName);
            var ours = perf.GetValue(MarkerName) is not null;
            if (existing is not null && !ours && !(existing is int already && already == High))
                return false; // someone else chose a priority for this program: not ours to change

            perf.SetValue(ValueName, High, RegistryValueKind.DWord);
            perf.SetValue(MarkerName, 1, RegistryValueKind.DWord);
            return true;
        }

        public bool Clear(string imageName)
        {
            using var hklm = Hklm64();
            using var perf = hklm.OpenSubKey($@"{KeyBase}\{imageName}\PerfOptions", writable: true);
            if (perf is null || perf.GetValue(MarkerName) is null)
                return false; // not ours

            perf.DeleteValue(ValueName, throwOnMissingValue: false);
            perf.DeleteValue(MarkerName, throwOnMissingValue: false);
            var empty = perf.ValueCount == 0 && perf.SubKeyCount == 0;
            perf.Close();

            if (empty)
            {
                using var image = hklm.OpenSubKey($@"{KeyBase}\{imageName}", writable: true);
                image?.DeleteSubKey("PerfOptions", throwOnMissingSubKey: false);
                var imageEmpty = image is not null && image.ValueCount == 0 && image.SubKeyCount == 0;
                image?.Close();
                if (imageEmpty)
                {
                    using var parent = hklm.OpenSubKey(KeyBase, writable: true);
                    parent?.DeleteSubKey(imageName, throwOnMissingSubKey: false);
                }
            }

            return true;
        }
    }
}
