using ServiceLib.Manager;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Manager;

public class RecoveryPolicyTests
{
    [Test]
    public async Task IdleImportDoesNotNeedListener()
    {
        await StatusBarViewModel.RequiresCore(ESysProxyType.ForcedClear, false).Should().BeFalse();
        await StatusBarViewModel.RequiresCore(ESysProxyType.ForcedClear, true).Should().BeTrue();
        await StatusBarViewModel.RequiresCore(ESysProxyType.ForcedChange, false).Should().BeTrue();
        await StatusBarViewModel.RequiresCore(ESysProxyType.Pac, false).Should().BeTrue();
        await StatusBarViewModel.RequiresCore(ESysProxyType.Unchanged, false).Should().BeTrue();
    }

    [Test]
    public async Task ExplicitConnectWaitsForOwnListenerAndRejectsFailedStart()
    {
        var attempts = 0;
        var ready = false;
        Task Start() { ready = ++attempts == 2; return Task.CompletedTask; }
        await (await StatusBarViewModel.EnsureProxyReady(() => ready, Start)).Should().BeFalse();
        await (await StatusBarViewModel.EnsureProxyReady(() => ready, Start)).Should().BeTrue();
        await (await StatusBarViewModel.EnsureProxyReady(() => ready, Start)).Should().BeTrue();
        await attempts.Should().BeEqualTo(2);
    }

    [Test]
    public async Task DetachedWindowsFirewallRulesAreAccepted()
    {
        if (!OperatingSystem.IsWindows()) return;
        // No rules are installed and no policy is changed.
        var count = await KillSwitchManager.CheckRulesAsync(Environment.ProcessPath!);
        await count.Should().BeEqualTo("3");
    }

    [Test]
    public async Task FirewallErrorsNeverExposeCliXml()
    {
        await KillSwitchManager.FirewallError("#< CLIXML ...").Contains("CLIXML").Should().BeFalse();
        await KillSwitchManager.FirewallError("TROPA-ERROR-prepare").Contains("параметры").Should().BeTrue();
    }

    [Test]
    public async Task GamingAndSpeedRankDifferentPeers()
    {
        var policy = new RecoveryPolicy();
        ProfileItem Peer(string id) => new() { IndexId = id, ConfigType = EConfigType.VLESS, Subid = "group" };
        var peers = new[] { Peer("a"), Peer("fast"), Peer("near") };
        ProfileExItem[] results = [new() { IndexId = "fast", Speed = 150, Delay = 150 },
            new() { IndexId = "near", Speed = 1, Delay = 20 }];
        policy.Profile = 1;
        await policy.Select(peers[0], peers, results, DateTimeOffset.UtcNow).Should().BeEqualTo("fast");
        policy.Profile = 3;
        await policy.Select(peers[0], peers, results, DateTimeOffset.UtcNow).Should().BeEqualTo("near");
    }

    [Test]
    public async Task PreferencesSurviveSerialization()
    {
        var item = new SystemProxyItem { AdaptiveMtu = true, ProMode = true, QualityProfile = 3,
            WifiProfiles = new() { ["station"] = 2 }, QuickRoutes = [QuickRoutes.Create("example.org", false, 1)] };
        var config = new Config { SystemProxyItem = item };
        var copy = JsonUtils.Deserialize<Config>(JsonUtils.Serialize(config))!;
        await copy.SystemProxyItem.QualityProfile.Should().BeEqualTo(3);
        await copy.SystemProxyItem.WifiProfiles!["station"].Should().BeEqualTo(2);
        await copy.SystemProxyItem.QuickRoutes![0].OutboundTag.Should().BeEqualTo(Global.DirectTag);
    }

    [Test]
    public async Task BackupContainsSnapshotAndConfigOnly()
    {
        var folder = Directory.CreateTempSubdirectory("tropa-copy-").FullName;
        var db = Path.Combine(folder, "guiNDB.db");
        var json = Path.Combine(folder, Global.ConfigFileName);
        var path = Path.Combine(folder, "copy.tropa");
        try
        {
            using (var sql = new SQLite.SQLiteConnection(db, false))
            {
                sql.CreateTable<SubItem>();
                sql.CreateTable<ProfileItem>();
                sql.Insert(new SubItem { Id = "group1", Url = "https://example.org/sub", Remarks = "Group" });
                sql.Insert(new ProfileItem { IndexId = "selected", Subid = "group1", IsSub = true, Address = "example.org", Port = 443 });
            }
            File.WriteAllText(json, """{"IndexId":"selected"}""");
            ProtectedBackup.SaveFrom(folder, path, "test-password-123");
            var data = ProtectedBackup.Read(path, "test-password-123");
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(data));
            await zip.Entries.Count.Should().BeEqualTo(2);
            var unpacked = Path.Combine(folder, "restored");
            try
            {
                System.IO.Compression.ZipFileExtensions.ExtractToDirectory(zip, unpacked);
                using var restored = new SQLite.SQLiteConnection(Path.Combine(unpacked, "guiNDB.db"), false);
                var selected = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(unpacked, Global.ConfigFileName))).RootElement.GetProperty("IndexId").GetString();
                var profile = restored.Get<ProfileItem>(selected);
                await restored.Get<SubItem>(profile.Subid).Url.Should().BeEqualTo("https://example.org/sub");
                await profile.Port.Should().BeEqualTo(443);
            }
            finally { if (Directory.Exists(unpacked)) Directory.Delete(unpacked, true); }
        }
        finally
        {
            foreach (var file in new[] { db, path, json }) File.Delete(file);
            Directory.Delete(folder);
        }
    }

    [Test]
    public async Task ProtectedCopyRoundTripsAndRejectsDamage()
    {
        var input = "sample configuration"u8.ToArray();
        var encrypted = ProtectedBackup.Transform(input, "test-password-123", true);
        var restored = ProtectedBackup.Transform(encrypted, "test-password-123", false);
        await restored.SequenceEqual(input).Should().BeTrue();
        encrypted[^1] ^= 1;
        var rejected = false;
        try { ProtectedBackup.Transform(encrypted, "test-password-123", false); }
        catch (CryptographicException) { rejected = true; }
        await rejected.Should().BeTrue();
    }

    [Test]
    public async Task PersonalRoutesRespectSuffixAndTun()
    {
        var site = QuickRoutes.Create("Example.ORG", false, 1);
        var app = QuickRoutes.Create("firefox.exe", true, 2);
        var original = new RoutingItem { RuleSet = "[]" };
        await QuickRoutes.Merge(original, [app, site], false)!.RuleNum.Should().BeEqualTo(1);
        await QuickRoutes.Merge(original, [app, site], true)!.RuleNum.Should().BeEqualTo(2);
        await original.RuleSet.Should().BeEqualTo("[]");
        await (QuickRoutes.Match([site], QuickRoutes.Create("www.example.org", false, 0)) == site).Should().BeTrue();
        await (QuickRoutes.Match([site], QuickRoutes.Create("badexample.org", false, 0)) == null).Should().BeTrue();
        await (QuickRoutes.Match([app], app) == app).Should().BeTrue();
    }

    [Test]
    public async Task HistoryIsBoundedAndSeparatedByServer()
    {
        var policy = new RecoveryPolicy();
        for (int i = 0; i < 30; i++) policy.Observe("a", 50, DateTimeOffset.UtcNow, false);
        policy.Observe("a", -1, DateTimeOffset.UtcNow, false);
        await policy.History("a").Contains("19/20").Should().BeTrue();
        await policy.History("b").Contains("19/20").Should().BeFalse();
    }

    [Test]
    public async Task NetworkModesRespectBounds()
    {
        await NetworkPreferences.Mtu(1500).Should().BeEqualTo(1400);
        await NetworkPreferences.Mtu(1280).Should().BeEqualTo(1280);
        await NetworkPreferences.Mtu(9000).Should().BeEqualTo(1420);
        await NetworkPreferences.Interval(5).Should().BeEqualTo(30);
        await NetworkPreferences.Interval(3).Should().BeEqualTo(5);
    }

    [Test]
    public async Task ResumeInvalidatesOldMeasurements()
    {
        var now = DateTimeOffset.UtcNow;
        await StatusBarViewModel.WakeDetected(now, now.AddMinutes(2)).Should().BeTrue();
        await StatusBarViewModel.WakeDetected(now, now.AddSeconds(1)).Should().BeFalse();
        await StatusBarViewModel.WakeDetected(default, now).Should().BeFalse();
    }

    [Test]
    public async Task RestoreTunPacAndCombinedModes()
    {
        await (StatusBarViewModel.ResumeProxyMode(true, ESysProxyType.ForcedClear) == null).Should().BeTrue();
        await (StatusBarViewModel.ResumeProxyMode(true, ESysProxyType.Pac) == ESysProxyType.Pac).Should().BeTrue();
        await (StatusBarViewModel.ResumeProxyMode(false, ESysProxyType.Pac) == ESysProxyType.Pac).Should().BeTrue();
        await (StatusBarViewModel.ResumeProxyMode(false, null) == ESysProxyType.ForcedChange).Should().BeTrue();
    }

    [Test]
    public async Task RestartBeforeSwitchAndRespectCooldown()
    {
        var policy = new RecoveryPolicy();
        var now = DateTimeOffset.UtcNow;
        await policy.Observe("a", -1, now, true).Should().BeEqualTo(RecoveryStep.Wait);
        await policy.Observe("a", -1, now, true).Should().BeEqualTo(RecoveryStep.Restart);
        await policy.Observe("a", -1, now, true).Should().BeEqualTo(RecoveryStep.Switch);
        await policy.Observe("a", -1, now, true).Should().BeEqualTo(RecoveryStep.Wait);
        policy.Observe("a", 50, now, true);
        await policy.Failures.Should().BeEqualTo(0);
    }

    [Test]
    public async Task NeverSwitchWhenDisabled()
    {
        var policy = new RecoveryPolicy();
        for (var i = 0; i < 10; i++)
            await (policy.Observe("a", -1, DateTimeOffset.UtcNow, false) == RecoveryStep.Switch)
                .Should().BeEqualTo(false);
    }

    [Test]
    public async Task SelectOnlyMeasuredPeersFromSameSubscription()
    {
        var policy = new RecoveryPolicy();
        var now = DateTimeOffset.UtcNow;
        ProfileItem Peer(string id, string sub = "sub") =>
            new() { IndexId = id, ConfigType = EConfigType.VLESS, Subid = sub };
        var peers = new[] { Peer("a"), Peer("b"), Peer("c"), Peer("d","other"), Peer("e") };
        ProfileExItem[] results = [new() { IndexId = "a", Delay = 1 },
            new() { IndexId = "b", Delay = 100 }, new() { IndexId = "c", Delay = 35 },
            new() { IndexId = "d", Delay = 2 }, new() { IndexId = "e", Delay = -1 }];
        await policy.Select(peers[0], peers, results, now).Should().BeEqualTo("c");
        for (var i = 0; i < 3; i++) policy.Observe("c", -1, now, true);
        await policy.Select(peers[0], peers, results, now).Should().BeEqualTo("b");
        await (policy.Select(Peer("a",""), peers, results, now) == null).Should().BeEqualTo(true);
    }

    [Test]
    public async Task RejectCaptivePortalAndServerErrors()
    {
        var url = new Uri("https://example.org/generate_204");
        await StatusBarViewModel.AcceptResponse(url, HttpStatusCode.OK).Should().BeEqualTo(false);
        await StatusBarViewModel.AcceptResponse(url, HttpStatusCode.NoContent).Should().BeEqualTo(true);
        await StatusBarViewModel.AcceptResponse(new Uri("https://example.org/"), HttpStatusCode.BadGateway)
            .Should().BeEqualTo(false);
    }

    [Test]
    public async Task RejectInvalidAndLegacyFirewallMarkers()
    {
        await KillSwitchManager.IsSnapshot("1,0,1").Should().BeEqualTo(true);
        foreach (var value in new[] { "2026-01-01", "0,0", "0,2,1", "1,1,1;", "" })
            await KillSwitchManager.IsSnapshot(value).Should().BeEqualTo(false);
    }
    [Test]
    public async Task IdleExitIsNoOpAndRestorationUsesOriginalDefaults()
    {
        using var dir = new TemporaryFolder();
        var marker = Path.Combine(dir.Path, "test.marker");
        var calls = new List<string>();
        var manager = new KillSwitchManager(marker, () => true, () => ["dummy.exe"], (script, _) =>
        {
            calls.Add(script);
            if (script != "Snapshot" && !File.Exists(marker)) throw new IOException("Missing snapshot");
            return Task.FromResult("1,0,1");
        });
        await (await manager.DisengageAsync()).Should().BeEqualTo(true);
        await calls.Count.Should().BeEqualTo(0);
        await (await manager.EngageAsync()).Success.Should().BeEqualTo(true);
        await File.ReadAllText(marker).Should().BeEqualTo("1,0,1");
        await (await manager.DisengageAsync()).Should().BeEqualTo(true);
        await calls.Count.Should().BeEqualTo(3);
        await calls.Last().Contains("@(1,0,1)").Should().BeEqualTo(true);
        await File.Exists(marker).Should().BeEqualTo(false);
    }

    [Test]
    public async Task FailedActivationRollsBackAndFailedRollbackRetainsSnapshot()
    {
        using var dir = new TemporaryFolder();
        foreach (var failRestore in new[] { false, true })
        {
            var marker = Path.Combine(dir.Path, "test.marker");
            var manager = new KillSwitchManager(marker, () => true, () => ["dummy.exe"], (script, paths) =>
            {
                if (script == "Snapshot") return Task.FromResult("0,1,1");
                if (paths != null || failRestore) throw new IOException("Simulated failure");
                return Task.FromResult("");
            });
            await (await manager.EngageAsync()).Success.Should().BeEqualTo(false);
            await File.Exists(marker).Should().BeEqualTo(failRestore);
            await manager.IsActive.Should().BeEqualTo(false);
        }
    }

    private sealed class TemporaryFolder : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tropa-test-");
        public string Path => _folder.FullName;
        public void Dispose()
        {
            File.Delete(System.IO.Path.Combine(Path, "test.marker"));
            for (var attempt = 0; ; attempt++)
            {
                try { _folder.Delete(); break; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(50); }
            }
        }
    }
}
