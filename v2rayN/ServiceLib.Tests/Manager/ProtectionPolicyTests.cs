using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Manager;

public class ProtectionPolicyTests
{
    [Test]
    public async Task OnlyPrivateOnLinkGatewayNetworksAreProposed()
    {
        static string? Check(string address, int mask, string gateway) =>
            ProtectionPolicy.LanNetwork(IPAddress.Parse(address), mask, IPAddress.Parse(gateway));

        await Check("192.168.0.123", 24, "192.168.0.1").Should().BeEqualTo("192.168.0.0/24");
        await Check("172.31.5.216", 26, "172.31.5.193").Should().BeEqualTo("172.31.5.192/26");
        await (Check("192.168.0.123", 24, "192.168.1.1") == null).Should().BeTrue();
        await (Check("172.32.0.123", 24, "172.32.0.1") == null).Should().BeTrue();
        await (Check("10.0.0.12", 8, "10.0.0.1") == null).Should().BeTrue();
        await (Check("10.0.0.12", 24, "10.0.0.12") == null).Should().BeTrue();
    }

    [Test]
    public async Task LanSwitchPreservesManualRulesEvenWhenTheyMatchDetectedNetworks()
    {
        var manual = new List<string> { "10.0.0.0/24", "192.168.10.0/24", "fc00::/7" };
        var policy = new RouteProtection { Exclusions = manual };
        ProtectionPolicy.SetLan(policy, ["10.0.0.0/24", "192.168.0.0/24", "0.0.0.0/0", "1.1.1.0/24"]);
        await policy.ManagedLan!.Single().Should().BeEqualTo("192.168.0.0/24");
        ProtectionPolicy.LimitLan(policy, ["192.168.1.0/24"]);
        await policy.Exclusions!.SequenceEqual(manual).Should().BeTrue();
        ProtectionPolicy.SetLan(policy, ["192.168.0.0/24"]);
        ProtectionPolicy.SetLan(policy, []);
        await policy.Exclusions!.SequenceEqual(manual).Should().BeTrue();
    }

    [Test]
    public async Task RouterReportUsesTheActualSubnetAndDoesNotClaimReachability()
    {
        var home = new Dictionary<string, IPAddress> { ["192.168.0.0/24"] = IPAddress.Parse("192.168.0.1") };
        await ProtectionPolicy.RouterReport([], true, home).Should().Contain("Для 192.168.0.1 нет исключения");
        await ProtectionPolicy.RouterReport(["192.168.0.1/32"], true, home).Should().Contain("не проверялся");
        await ProtectionPolicy.RouterReport([], true, new() { ["10.0.5.0/24"] = IPAddress.Parse("10.0.5.254") })
            .Should().Contain("10.0.5.254");
    }

    [Test]
    public async Task ConflictsAndDefaultRouteExclusionsAreRejected()
    {
        var p = new RouteProtection { StrictRoute = true };
        await (ProtectionPolicy.Validate(p) != null).Should().BeTrue();
        ProtectionPolicy.Recommend(p);
        foreach (var range in new[] { "bad", "0.0.0.0/0", "::/0", "10.0.0.0/33" })
        {
            p.Exclusions = [range];
            await (ProtectionPolicy.Validate(p) != null).Should().BeTrue();
        }
    }

    [Test]
    public async Task OnlyMatchingSuccessfullyLoadedSettingsArePersistedOnce()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var t = config.TunModeItem;
        t.EnableTun = true;
        t.RouteExcludeAddress = ["192.168.0.0/24"];
        t.ManagedLan = ["192.168.0.0/24"];
        var loaded = ProtectionPolicy.Capture(t);
        var writes = 0;
        Task<int> Save() { writes++; return Task.FromResult(0); }
        await ProtectionPolicy.RememberVerified(t, null, Save);
        t.EnableIPv6Address = !loaded.IPv6;
        await ProtectionPolicy.RememberVerified(t, loaded, Save);
        await writes.Should().BeEqualTo(0);
        ProtectionPolicy.Apply(t, loaded);
        await ProtectionPolicy.RememberVerified(t, loaded, Save);
        await ProtectionPolicy.RememberVerified(t, loaded, Save);
        await writes.Should().BeEqualTo(1);
        t.RouteExcludeAddress!.Clear();
        var saved = JsonUtils.DeepCopy(config).TunModeItem.VerifiedProtection!;
        await ProtectionPolicy.Matches(saved, loaded).Should().BeTrue();
        var ok = await ProtectionPolicy.RememberVerified(t, ProtectionPolicy.Capture(t), () => Task.FromResult(-1));
        await ok.Should().BeFalse();
        await ProtectionPolicy.Matches(t.VerifiedProtection, loaded).Should().BeTrue();
    }
}
