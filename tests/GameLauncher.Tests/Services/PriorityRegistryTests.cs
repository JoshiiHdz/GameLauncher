using GameLauncher.Services;
using GameLauncher.Tests.TestSupport;

namespace GameLauncher.Tests.Services;

// In the same collection as the tests that swap PriorityRegistry's global test switches, so the two never run at once.
[Collection(WpfStaCollection.Name)]
public class PriorityRegistryTests
{
    /// <summary>A stand-in for the Windows setting that follows the same rules as the real one: someone else's entry is never changed, only ours is removed.</summary>
    private sealed class FakeStore : PriorityRegistry.IImageOptions
    {
        public Dictionary<string, (int Priority, bool Ours)> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool RefuseWrites { get; set; }

        public bool IsHigh(string name) => Entries.TryGetValue(name, out var e) && e.Priority == 3;

        public bool SetHigh(string name)
        {
            if (RefuseWrites)
                throw new UnauthorizedAccessException();

            if (Entries.TryGetValue(name, out var e) && !e.Ours && e.Priority != 3)
                return false;

            Entries[name] = (3, true);
            return true;
        }

        public bool Clear(string name)
        {
            if (RefuseWrites)
                throw new UnauthorizedAccessException();

            if (!Entries.TryGetValue(name, out var e) || !e.Ours)
                return false;

            Entries.Remove(name);
            return true;
        }
    }

    [Theory]
    [InlineData("FC27.exe", true)]
    [InlineData("FortniteClient-Win64-Shipping_EAC_EOS.exe", true)]
    [InlineData("Game Name (x64).exe", true)]
    [InlineData("game.EXE", true)]
    [InlineData(@"C:\Games\game.exe", false)]    // a path
    [InlineData("..\\game.exe", false)]
    [InlineData("game", false)]                   // not an exe
    [InlineData("*.exe", false)]                  // a wildcard
    [InlineData("a\\b.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData(".exe", false)]
    public void OnlyAPlainProgramFileName_IsAccepted(string? name, bool valid) =>
        Assert.Equal(valid, PriorityRegistry.IsValidImageName(name));

    [Theory]
    [InlineData("FC27", "FC27.exe")]
    [InlineData("FC27.exe", "FC27.exe")]
    [InlineData("?", null)]                       // a process the launcher could not name
    [InlineData("", null)]
    [InlineData("bad/name", null)]
    public void ProcessNames_BecomeSettingNames_OrNothing(string processName, string? expected) =>
        Assert.Equal(expected, PriorityRegistry.ImageNameOf(processName));

    [Fact]
    public void Set_MakesTheProgramsStartAtHigh()
    {
        var store = new FakeStore();

        var code = PriorityRegistry.RunFromArguments(["--priority-registry", "set", "FC27.exe,GameHelper.exe"], store);

        Assert.Equal(0, code);
        Assert.True(store.IsHigh("FC27.exe"));
        Assert.True(store.IsHigh("GameHelper.exe"));
    }

    [Fact]
    public void Clear_RemovesOnlyTheLaunchersOwnEntries()
    {
        var store = new FakeStore();
        store.Entries["Mine.exe"] = (3, true);
        store.Entries["Theirs.exe"] = (3, false);   // someone else's, also High

        PriorityRegistry.RunFromArguments(["--priority-registry", "clear", "Mine.exe,Theirs.exe"], store);

        Assert.False(store.Entries.ContainsKey("Mine.exe"));
        Assert.True(store.Entries.ContainsKey("Theirs.exe")); // not ours: left exactly as it was
    }

    [Fact]
    public void Set_NeverOverwritesAPriorityAnotherProgramOrPersonChose()
    {
        var store = new FakeStore();
        store.Entries["Theirs.exe"] = (6, false);       // "above normal", chosen by someone else

        PriorityRegistry.RunFromArguments(["--priority-registry", "set", "Theirs.exe"], store);

        Assert.Equal((6, false), store.Entries["Theirs.exe"]);
    }

    [Fact]
    public void BadNames_AreIgnored_AndNothingValidMeansNothingIsDone()
    {
        var store = new FakeStore();

        var onlyBad = PriorityRegistry.RunFromArguments(["--priority-registry", "set", @"C:\Windows\System32\cmd.exe,*.exe,..\x.exe"], store);
        Assert.Equal(2, onlyBad);
        Assert.Empty(store.Entries);

        var mixed = PriorityRegistry.RunFromArguments(["--priority-registry", "set", "Good.exe,C:\\evil.exe"], store);
        Assert.Equal(0, mixed);
        Assert.Equal(["Good.exe"], store.Entries.Keys);
    }

    [Theory]
    [InlineData("--priority-registry")]
    [InlineData("--priority-registry", "set")]
    [InlineData("--priority-registry", "explode", "A.exe")]   // only set and clear exist
    [InlineData("--priority-registry", "set", "")]
    public void BrokenArguments_DoNothing_AndSayWhy(params string[] args)
    {
        var store = new FakeStore();

        Assert.Equal(2, PriorityRegistry.RunFromArguments(args, store));
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void ARefusedWrite_IsReported_NotSwallowed()
    {
        var store = new FakeStore { RefuseWrites = true };

        Assert.Equal(3, PriorityRegistry.RunFromArguments(["--priority-registry", "set", "A.exe"], store));
    }

    [Fact]
    public void AtMostSixteenProgramsAreHandledInOneCall()
    {
        var store = new FakeStore();
        var many = string.Join(',', Enumerable.Range(0, 40).Select(i => $"p{i}.exe"));

        PriorityRegistry.RunFromArguments(["--priority-registry", "set", many], store);

        Assert.Equal(16, store.Entries.Count);
    }

    [Fact]
    public void AskingForPermission_FromATestHost_NeverRaisesAPrompt()
    {
        // The test host is not the launcher: Request returns false without starting anything.
        Assert.False(PriorityRegistry.Request(["FC27.exe"], enable: true));
    }
}
