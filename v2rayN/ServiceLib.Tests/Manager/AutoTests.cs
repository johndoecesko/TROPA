using ServiceLib.Manager;
using ServiceLib.Handler.SysProxy;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Manager;

public class AutoTests
{
    [Test]
    public async Task PortStates()
    {
        await NetworkCheck.Port(1234, false, [1234]).Contains("занят").Should().BeTrue();
        await NetworkCheck.Port(1234, true, [1234]).Contains("прокси").Should().BeTrue();
        await NetworkCheck.Port(1234, false, []).Contains("свободен").Should().BeTrue();
        await NetworkCheck.Port(1234, true, []).Contains("не слушается").Should().BeTrue();
    }

    [Test]
    public async Task SurveyRejectsDummiesAndManualProfiles()
    {
        var item = new ProfileItem { IsSub = false, ConfigType = EConfigType.VLESS, Port = 443, Address = "example.org" };
        await StatusBarViewModel.CanSurvey(item).Should().BeFalse();
        item.IsSub = true;
        await StatusBarViewModel.CanSurvey(item).Should().BeTrue();
        item.Address = "0.0.0.0";
        await StatusBarViewModel.CanSurvey(item).Should().BeFalse();
    }

    [Test]
    public async Task HistoryIsBoundedAndExpires()
    {
        var policy = new RecoveryPolicy();
        for (var i = 1; i <= 25; i++) policy.Record("a", i);
        var now = DateTimeOffset.UtcNow;
        var row = new ProfileExItem { IndexId = "a", RecentProbes = policy.Snapshot("a"), ProbeTime = now.ToUnixTimeSeconds() };
        await row.RecentProbes.Split(',').Length.Should().BeEqualTo(20);
        var copy = new RecoveryPolicy();
        copy.Restore([row], now);
        await copy.Snapshot("a").Should().BeEqualTo(policy.Snapshot("a"));
        var stale = new RecoveryPolicy();
        stale.Restore([row], now.AddDays(2));
        await stale.Snapshot("a").Should().BeEqualTo("");
    }

    [Test]
    public async Task OptInDoesNotEnableDisabledGroups()
    {
        var peers = new[] { "one", "two", "off" }.Select(id => new ProfileItem
            { IndexId = id, Subid = id, Address = "example.org", Port = 443, ConfigType = EConfigType.VLESS, IsSub = true }).ToList();
        var allowed = StatusBarViewModel.ScopePeers(peers, ["one", "two"], "one", true);
        await allowed.Count.Should().BeEqualTo(2);
        await StatusBarViewModel.ScopePeers(peers, ["one", "two"], "one", false).Count.Should().BeEqualTo(1);
        var results = new [] { new ProfileExItem { IndexId = "two", Delay = 40 }, new ProfileExItem { IndexId = "off", Delay = 1 } };
        var policy = new RecoveryPolicy();
        await policy.Select(peers[0], allowed, results, DateTimeOffset.UtcNow, true).Should().BeEqualTo("two");
        await (policy.Select(peers[0], allowed, results, DateTimeOffset.UtcNow) == null).Should().BeTrue();
    }

    [Test]
    public async Task ProtocolLinksAndTransport()
    {
        var quic = SubscriptionImport.DirectServer("naive+quic://usr:secret@example.org:443")!;
        var tcp = SubscriptionImport.DirectServer("naive+https://usr:secret@example.org:443")!;
        var hy = SubscriptionImport.DirectServer("hy2://secret@example.org:443")!;
        await StatusBarViewModel.RequiresUdp(quic).Should().BeTrue();
        await StatusBarViewModel.RequiresUdp(tcp).Should().BeFalse();
        await StatusBarViewModel.RequiresUdp(hy).Should().BeTrue();
        await (hy.CoreType == ECoreType.sing_box && !hy.IsSub).Should().BeTrue();
        await (SubscriptionImport.DirectServer("hy2://example.org:443") == null).Should().BeTrue();
    }

    [Test]
    public async Task AnyTlsRequiresSecureLinkAndPreservesSni()
    {
        var item = SubscriptionImport.DirectServer("anytls://test%40token@example.org?sni=test.example.org")!;
        await item.Sni.Should().BeEqualTo("test.example.org");
        await item.Port.Should().BeEqualTo(443);
        await item.Password.Should().BeEqualTo("test@token");
        await (item.ConfigType == EConfigType.Anytls && item.CoreType == ECoreType.sing_box).Should().BeTrue();
        await (SubscriptionImport.DirectServer("anytls://test@example.org?insecure=1") == null).Should().BeTrue();
        await (SubscriptionImport.DirectServer("anytls://test@example.org:0") == null).Should().BeTrue();
    }

    [Test]
    public async Task DetectChangedProxyWithoutTouchingWindows()
    {
        const string expected = "127.0.0.1:10808";
        await SysProxyHandler.MatchesRoute(ESysProxyType.ForcedChange, true, expected, null, expected, 1).Should().BeTrue();
        await SysProxyHandler.MatchesRoute(ESysProxyType.ForcedChange, false, expected, null, expected, 1).Should().BeFalse();
        await SysProxyHandler.MatchesRoute(ESysProxyType.ForcedChange, true, "127.0.0.1:9", null, expected, 1).Should().BeFalse();
        await SysProxyHandler.MatchesRoute(ESysProxyType.Pac, false, null, "http://127.0.0.1:1/pac?t=2", expected, 1).Should().BeTrue();
        await SysProxyHandler.MatchesRoute(ESysProxyType.Pac, false, null, "http://127.0.0.1:11/pac?t=2", expected, 1).Should().BeFalse();
    }

    [Test]
    public async Task UpdateRequiresPublishedNewVersionWithDigest()
    {
        var data = """[{"draft":false,"tag_name":"10.0.0-preview.1","assets":[{"name":"Tropa-10.0.0-preview.1-win-x64.zip","digest":"sha256:HASH"}]}]""";
        using var valid = System.Text.Json.JsonDocument.Parse(data.Replace("HASH", new string('a',64)));
        using var invalid = System.Text.Json.JsonDocument.Parse(data);
        await PortableUpdate.Find(valid.RootElement, new Version(9,8,0))!.Tag.Should().BeEqualTo("10.0.0-preview.1");
        await (PortableUpdate.Find(valid.RootElement, new Version(10,0,0)) == null).Should().BeTrue();
        await (PortableUpdate.Find(invalid.RootElement, new Version(9,8,0)) == null).Should().BeTrue();
    }

    [Test]
    public async Task RankingUnderLoad()
    {
        var policy = new RecoveryPolicy();
        var peers = Enumerable.Range(1, 2000).Select(i => new ProfileItem { IndexId = i.ToString(), Remarks = $"server-{i}", Network = "xhttp", ConfigType = EConfigType.VLESS, StreamSecurity = "tls" }).ToArray();
        foreach (var p in peers)
            for (int i = 0; i < 50; i++) policy.Record(p.IndexId, i % 3 == 0 ? -1 : i);
        var top = policy.Ranking(peers, peers.Select(p => new ProfileExItem { IndexId = p.IndexId, Delay = 100 }));
        await top.Split(Environment.NewLine).Length.Should().BeEqualTo(5);
        await StatusBarViewModel.DescribeTransport(peers[0]).Should().BeEqualTo("VLESS · XHTTP · TLS");
    }

    [Test]
    public async Task StagedUpdateKeepsPrivateSettingsOutsideTheArchive()
    {
        var root = Directory.CreateTempSubdirectory("tropa-transfer-test-");
        try
        {
            var source = root.CreateSubdirectory("old").FullName;
            File.WriteAllText(Path.Combine(source, Global.ConfigFileName), """{"IndexId":"one"}""");
            using var db = new SQLite.SQLiteConnection(Path.Combine(source, "guiNDB.db"), false);
            db.Execute("CREATE TABLE SubItem(Id TEXT)");
            db.Execute("INSERT INTO SubItem VALUES ('one')");
            var dest = Path.Combine(root.FullName, "new");
            PortableUpdate.CopySettings(source, dest);
            db.Execute("DELETE FROM SubItem");
            using var snapshot = new SQLite.SQLiteConnection(Path.Combine(dest, "guiNDB.db"), false);
            await snapshot.ExecuteScalar<string>("SELECT Id FROM SubItem").Should().BeEqualTo("one");
            await File.ReadAllText(Path.Combine(dest, Global.ConfigFileName)).Contains("one").Should().BeTrue();
        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task AutoUsesOnlyVerifiedCandidatesAndHonorsCooldown()
    {
        var policy = new RecoveryPolicy();
        var rows = new[] { new ProfileExItem { IndexId = "a", Delay = 40 }, new ProfileExItem { IndexId = "b", Delay = 41 } };
        var verified = new Dictionary<string, int> { ["a"] = 40, ["b"] = 41 };
        var now = DateTimeOffset.UtcNow;
        await policy.BestVerified(rows, verified, now, "b").Should().BeEqualTo("b");
        verified["b"] = -1;
        await policy.BestVerified(rows, verified, now, "b").Should().BeEqualTo("a");
        for (var i = 0; i < 3; i++) policy.Observe("a", -1, now, true);
        await (policy.BestVerified(rows, verified, now, null) == null).Should().BeTrue();
        await policy.BestVerified(rows, verified, now.AddMinutes(3), null).Should().BeEqualTo("a");
        verified.Clear();
        await (policy.BestVerified(rows, verified, now.AddMinutes(4), null) == null).Should().BeTrue();
    }

    [Test]
    public async Task UpdateChecksDigestAndProhibitsBundledConfig()
    {
        var root = Directory.CreateTempSubdirectory("tropa-zip-");
        try
        {
            var path = Path.Combine(root.FullName, "test.zip");
            var release = new PortableUpdate(new Version(10,0,0), "10.0.0-preview.1", "invalid");
            using (var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "Tropa.exe", "bin/xray/xray.exe", "bin/mihomo/mihomo.exe", "bin/sing_box/sing-box.exe" })
                    z.CreateEntry(release.Root + "/" + name);
            }
            bool Rejects(PortableUpdate update)
            {
                try { update.Extract(path, root.FullName); return false; }
                catch (InvalidDataException) { return true; }
            }
            string Digest() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            await Rejects(release).Should().BeTrue();
            release = release with { Digest = Digest() };
            release.Extract(path, root.FullName);
            await File.Exists(Path.Combine(root.FullName, release.Root, "Tropa.exe")).Should().BeTrue();
            using (var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
                z.CreateEntry(release.Root + "/guiConfigs/guiNDB.db");
            await Rejects(release with { Digest = Digest() }).Should().BeTrue();
        }
        finally { root.Delete(true); }
    }
}
