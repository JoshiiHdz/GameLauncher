using System.IO;
using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.Tests.Services;

/// <summary>Regression tests for the problems seen in the 2026-11-30 launcher log.</summary>
public sealed class LogIssueFixesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GameLauncherTests_Companion_" + Guid.NewGuid());

    public LogIssueFixesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("C:/Program Files (x86)/Ubisoft/Ubisoft Game Launcher/games/Skull and Bones/", "Skull and Bones")]
    [InlineData("C:/Program Files (x86)/Ubisoft/Ubisoft Game Launcher/games/Skull and Bones", "Skull and Bones")]
    [InlineData(@"G:\Ubisoft\Skull and Bones\", "Skull and Bones")]
    [InlineData(@"G:\Ubisoft\Skull and Bones", "Skull and Bones")]
    public void Ubisoft_NameFromInstallDir_HandlesEitherSeparatorAndATrailingOne(string installDir, string expected) =>
        Assert.Equal(expected, UbisoftScanner.NameFromInstallDir(installDir));

    [Fact]
    public void ALauncherGameWithForwardSlashPaths_MergesWithTheSameFolderFoundByTheDiskSearch()
    {
        var launcher = new GameEntry
        {
            Id = "ubisoft-1713", Name = "Skull and Bones", Source = GameSource.Ubisoft,
            InstallDir = "G:/Ubisoft/Skull and Bones/", ExecutablePath = "G:/Ubisoft/Skull and Bones/sb.exe",
        };
        var manual = new GameEntry
        {
            Id = "manual-1", Name = "Skull and Bones", Source = GameSource.Manual,
            InstallDir = @"G:\Ubisoft\Skull and Bones", ExecutablePath = @"G:\Ubisoft\Skull and Bones\sb.exe",
        };

        var (deduped, _) = GameScannerService.DeduplicateByInstallLocation([launcher, manual]);

        Assert.Single(deduped);
        Assert.Equal(GameSource.Ubisoft, deduped[0].Source);
        Assert.Equal(DiskGameFinder.Normalize(launcher.InstallDir), DiskGameFinder.Normalize(manual.InstallDir));
    }

    private GameEntry Game(string title, string folder, string exeName, int megabytes)
    {
        var dir = Path.Combine(_root, title, folder);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, exeName);
        using (var fs = File.Create(exe))
            fs.SetLength(megabytes * 1024L * 1024L);
        return new GameEntry { Id = exe, Name = folder, ExecutablePath = exe, InstallDir = dir, Source = GameSource.Manual };
    }

    [Fact]
    public void ExtrasNamedAfterTheTitle_AndMuchSmallerThanTheGame_AreDropped()
    {
        var game = Game("ELDEN RING", "Game", "eldenring.exe", 200);
        var guide = Game("ELDEN RING", "AdvGuide", "ELDEN RING Adventure Guide.exe", 2);
        var artbook = Game("ELDEN RING", "ArtbookOST", "ELDEN RING™ Digital Artbook & Soundtrack.exe", 2);
        var list = new List<GameEntry> { game, guide, artbook };

        var removed = CompanionFilter.Remove(list);

        Assert.Equal([game], list);
        Assert.Equal(2, removed.Count);
    }

    [Fact]
    public void AFranchiseFolderOfSimilarSizedGames_IsLeftAlone()
    {
        var a = Game("Resident Evil", "RE", "residentevil.exe", 100);
        var b = Game("Resident Evil", "Village", "Resident Evil Village.exe", 90);
        var list = new List<GameEntry> { a, b };

        Assert.Empty(CompanionFilter.Remove(list));
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void ALibraryFolderOfUnrelatedGames_IsLeftAlone()
    {
        var big = Game("Games", "Big", "big.exe", 200);
        var indie = Game("Games", "Indie", "indie.exe", 2);
        var list = new List<GameEntry> { big, indie };

        Assert.Empty(CompanionFilter.Remove(list));
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void WithoutAnExeNamedLikeTheTitleFolder_NothingIsDropped()
    {
        var big = Game("Some Title", "Game", "launcher_x64.exe", 200);
        var small = Game("Some Title", "Extra", "Some Title Bonus.exe", 2);
        var list = new List<GameEntry> { big, small };

        Assert.Empty(CompanionFilter.Remove(list));
    }

    [Fact]
    public void LauncherEntries_AreNeverFiltered()
    {
        var game = Game("ELDEN RING", "Game", "eldenring.exe", 200);
        var guide = Game("ELDEN RING", "AdvGuide", "ELDEN RING Adventure Guide.exe", 2);
        guide.Source = GameSource.Steam;
        var list = new List<GameEntry> { game, guide };

        Assert.Empty(CompanionFilter.Remove(list));
    }

    [Theory]
    [InlineData("ELDEN RING™ Shadow of the Erdtree Digital Artbook", "eldenring", true)]
    [InlineData("eldenring", "eldenring", false)]
    [InlineData("Other Game", "eldenring", false)]
    public void TitlePlusMoreWords_IgnoresCaseSpacingAndSymbols(string exe, string title, bool expected) =>
        Assert.Equal(expected, CompanionFilter.IsTitlePlusMoreWords(exe, title));
}
