using System.IO;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Tests.TestSupport;
using GameLauncher.ViewModels;

namespace GameLauncher.Tests.Services;

/// <summary>The tweak catalogue after the audit: what was removed, what was added, and that each new tweak changes only what it says and puts it all back.</summary>
[Collection(WpfStaCollection.Name)]
public sealed class TweakAuditTests(WpfStaFixture sta)
{
    [Fact]
    public void TheCatalogue_FollowsTheAudit_NoTelemetryNoSpooler_NoWindowsUpdateStop_AndTheNewOnesExist()
    {
        Assert.Null(GameTweakCatalog.ById("svc-errors"));
        Assert.Null(GameTweakCatalog.ById("svc-telemetry"));   // no measurable effect on a game, and it needed administrator rights
        Assert.Null(GameTweakCatalog.ById("svc-spooler"));
        var all = GameTweakCatalog.All.SelectMany(t => GameTweakCatalog.ServicesFor(t.Id)).ToList();
        Assert.DoesNotContain("WerSvc", all);        // how a crash is diagnosed
        Assert.DoesNotContain("wuauserv", all);      // Windows Update is paused with Windows' own control, not by stopping its services
        Assert.DoesNotContain("DiagTrack", all);
        Assert.DoesNotContain("Spooler", all);
        Assert.Contains("DoSvc", all);               // Delivery Optimization is the one that competes with a game's network
        Assert.Contains("WSearch", all);
        Assert.True(GameTweakCatalog.FreeMemory.Advanced);   // small effect, said so
        Assert.False(GameTweakCatalog.StopSearch.Advanced);
        foreach (var id in new[] { "keep-awake", "sticky-keys", "mouse-accel", "windowed-opt" })
            Assert.NotNull(GameTweakCatalog.ById(id));
    }

    [Fact]
    public void TheWindowedGamesOption_IsMergedIntoTheValueWindowsAlreadyKeeps_AndPutBackExactly()
    {
        var registry = new PretendRegistry();
        var settings = new AppSettings();
        var engine = new GameTweakEngine(registry, settings, () => { });
        var key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        registry.Values[(key, "DirectXUserGlobalSettings")] = "string:VRROptimizeEnable=1;AutoHDREnable=2097;SwapEffectUpgradeEnable=0;";

        engine.Begin(["windowed-opt"], null);

        var during = registry.Values[(key, "DirectXUserGlobalSettings")];
        Assert.Contains("VRROptimizeEnable=1", during);          // the person's other options are kept
        Assert.Contains("AutoHDREnable=2097", during);
        Assert.Contains("SwapEffectUpgradeEnable=1", during);
        Assert.DoesNotContain("SwapEffectUpgradeEnable=0", during);

        engine.End();

        Assert.Equal("string:VRROptimizeEnable=1;AutoHDREnable=2097;SwapEffectUpgradeEnable=0;", registry.Values[(key, "DirectXUserGlobalSettings")]);
    }

    [Fact]
    public void TheWindowedGamesOption_WhenNoValueExisted_IsCreatedAndRemoved()
    {
        var registry = new PretendRegistry();
        var engine = new GameTweakEngine(registry, new AppSettings(), () => { });

        engine.Begin(["windowed-opt"], null);
        Assert.Equal("string:SwapEffectUpgradeEnable=1;", registry.Values[(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings")]);

        engine.End();
        Assert.Empty(registry.Values);
    }

    // ---- the new tweaks --------------------------------------------------------------------------------------------------------

    [Fact]
    public void StickyKeys_ClearsOnlyTheShortcutBit_KeepsEveryOtherChoice_AndPutsItAllBack()
    {
        var registry = new PretendRegistry();
        // The person already changed Sticky Keys (they turned the audible feedback off); Filter and Toggle Keys are Windows' own defaults.
        registry.Values[(@"Control Panel\Accessibility\StickyKeys", "Flags")] = "string:" + (510 & ~0x40);
        var refreshed = new List<IReadOnlyCollection<string>>();
        var engine = new GameTweakEngine(registry, new AppSettings(), () => { }, ids => refreshed.Add(ids.ToList()));

        engine.Begin(["sticky-keys"], null);

        Assert.Equal("string:" + (510 & ~0x40 & ~0x4), registry.Values[(@"Control Panel\Accessibility\StickyKeys", "Flags")]);      // their other choice kept
        Assert.Equal("string:" + (126 & ~0x4), registry.Values[(@"Control Panel\Accessibility\Keyboard Response", "Flags")]);        // from Windows' default
        Assert.Equal("string:" + (62 & ~0x4), registry.Values[(@"Control Panel\Accessibility\ToggleKeys", "Flags")]);
        Assert.Contains(refreshed, ids => ids.Contains("sticky-keys")); // Windows was told, so it is in force now and not at the next sign-in

        engine.End();

        Assert.Equal("string:" + (510 & ~0x40), registry.Values[(@"Control Panel\Accessibility\StickyKeys", "Flags")]);
        Assert.False(registry.Values.ContainsKey((@"Control Panel\Accessibility\Keyboard Response", "Flags")));  // it did not exist: removed again
        Assert.False(registry.Values.ContainsKey((@"Control Panel\Accessibility\ToggleKeys", "Flags")));
        Assert.Equal(2, refreshed.Count);                                                                          // and told again when put back
    }

    [Fact]
    public void StickyKeys_WhereTheShortcutIsAlreadyOff_ChangesNothing()
    {
        var registry = new PretendRegistry();
        registry.Values[(@"Control Panel\Accessibility\StickyKeys", "Flags")] = "string:506";
        registry.Values[(@"Control Panel\Accessibility\Keyboard Response", "Flags")] = "string:122";
        registry.Values[(@"Control Panel\Accessibility\ToggleKeys", "Flags")] = "string:58";
        var engine = new GameTweakEngine(registry, new AppSettings(), () => { });

        var applied = engine.Begin(["sticky-keys"], null);

        Assert.Empty(applied);   // nothing to change, so nothing was applied and nothing needs putting back
    }

    [Fact]
    public void MouseAcceleration_IsSwitchedOff_AsTextLikeWindowsKeepsIt_AndPutBack()
    {
        var registry = new PretendRegistry();
        registry.Values[(@"Control Panel\Mouse", "MouseSpeed")] = "string:1";
        registry.Values[(@"Control Panel\Mouse", "MouseThreshold1")] = "string:6";
        registry.Values[(@"Control Panel\Mouse", "MouseThreshold2")] = "string:10";
        var engine = new GameTweakEngine(registry, new AppSettings(), () => { });

        engine.Begin(["mouse-accel"], null);
        Assert.Equal("string:0", registry.Values[(@"Control Panel\Mouse", "MouseSpeed")]);
        Assert.Equal("string:0", registry.Values[(@"Control Panel\Mouse", "MouseThreshold1")]);
        Assert.Equal("string:0", registry.Values[(@"Control Panel\Mouse", "MouseThreshold2")]);

        engine.End();
        Assert.Equal("string:1", registry.Values[(@"Control Panel\Mouse", "MouseSpeed")]);
        Assert.Equal("string:6", registry.Values[(@"Control Panel\Mouse", "MouseThreshold1")]);
        Assert.Equal("string:10", registry.Values[(@"Control Panel\Mouse", "MouseThreshold2")]);
    }

    [Fact]
    public void TheWindowsStateLines_KnowTheNewTweaks()
    {
        var registry = new PretendRegistry();
        var services = new NoServices();

        Assert.False(TweakStateReader.Read("mouse-accel", registry, services)!.Applied);   // on in Windows by default
        registry.Values[(@"Control Panel\Mouse", "MouseSpeed")] = "string:0";
        Assert.True(TweakStateReader.Read("mouse-accel", registry, services)!.Applied);

        Assert.False(TweakStateReader.Read("sticky-keys", registry, services)!.Applied);   // Windows' defaults have the shortcuts on
    }

    [Fact]
    public void KeepAwake_AsksWindowsOnceWhileAGameRuns_AndLetsGoAfter()
    {
        var begun = 0;
        var ended = 0;
        var beforeBegin = KeepAwake.BeginForTest;
        var beforeEnd = KeepAwake.EndForTest;
        KeepAwake.BeginForTest = () => begun++;
        KeepAwake.EndForTest = () => ended++;
        try
        {
            KeepAwake.Begin();
            KeepAwake.End();

            Assert.Equal(1, begun);
            Assert.Equal(1, ended);
        }
        finally
        {
            KeepAwake.BeginForTest = beforeBegin;
            KeepAwake.EndForTest = beforeEnd;
        }
    }

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_2786&SUBSYS_...", true)]       // a card on the PCI bus: physical, whoever made it
    [InlineData(@"pci\ven_8086&dev_a780", true)]
    [InlineData(@"ROOT\DISPLAY\0000", false)]                      // a virtual or remote display adapter
    [InlineData(@"SWD\REMOTEDISPLAY\0001", false)]
    [InlineData(null, false)]
    public void APhysicalGraphicsCard_IsToldByItsBus_NotByItsName(string? pnpId, bool physical) =>
        Assert.Equal(physical, GraphicsCards.IsPhysical(pnpId));

    // ---- the memory rule and the tweak list -----------------------------------------------------------------------------------

    private sealed class FakeMemory(long total, long available) : IMemoryOptimizer
    {
        public int Trims;
        public MemoryStatus GetStatus() => new(total, available);

        public MemoryTrimResult Trim(IReadOnlyList<string> protectedFolders)
        {
            Trims++;
            return new MemoryTrimResult(3, 0, available, available + (1L << 30));
        }
    }

    private static LibraryViewModel Library(IMemoryOptimizer memory)
    {
        var directory = Path.Combine(Path.GetTempPath(), "GameLauncherTests-Audit-" + Guid.NewGuid());
        return new LibraryViewModel(new SettingsService(directory), new PendingUpdateNotesService(directory))
        {
            InstallSizeEstimatorForTest = (_, _) => null,
            MemoryOptimizerService = memory,
        };
    }

    [Fact]
    public void TheAtStartTrim_RunsEveryTime_HoweverMuchMemoryIsFree() => sta.RunAsync(async () =>
    {
        var plenty = new FakeMemory(32L << 30, 16L << 30);   // half free
        Library(plenty).FreeMemoryBeforeLaunch();
        Assert.Equal(1, plenty.Trims);                       // trimmed all the same

        var short_ = new FakeMemory(16L << 30, 2L << 30);    // an eighth free
        Library(short_).FreeMemoryBeforeLaunch();
        Assert.Equal(1, short_.Trims);
        await Task.CompletedTask;
    });

    [Fact]
    public void ASingleGraphicsCardPc_DoesNotSeeTheFastestCardTweak_ButATwoCardPcDoes() => sta.RunAsync(async () =>
    {
        var before = LibraryViewModel.GraphicsCardCountFactory;
        try
        {
            LibraryViewModel.GraphicsCardCountFactory = () => 1;
            Assert.DoesNotContain(Library(new FakeMemory(1, 1)).GameTweakRows, r => r.Tweak.Id == "gpu-high");

            LibraryViewModel.GraphicsCardCountFactory = () => 2;
            Assert.Contains(Library(new FakeMemory(1, 1)).GameTweakRows, r => r.Tweak.Id == "gpu-high");
        }
        finally { LibraryViewModel.GraphicsCardCountFactory = before; }

        await Task.CompletedTask;
    });
}
