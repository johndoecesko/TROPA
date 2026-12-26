using Network = System.Net.IPNetwork;

namespace ServiceLib.Manager;

public static class ProtectionPolicy
{
    public static RouteProtection Capture(TunModeItem t) => new()
    {
        AutoRoute = t.AutoRoute, StrictRoute = t.StrictRoute, IPv6 = t.EnableIPv6Address,
        UseSingBox = t.EnableLegacyProtect, Dns = t.DnsMode,
        Exclusions = t.RouteExcludeAddress?.ToList(), ManagedLan = t.ManagedLan?.ToList()
    };

    internal static void Apply(TunModeItem t, RouteProtection state)
    {
        t.AutoRoute = state.AutoRoute;
        t.StrictRoute = state.StrictRoute;
        t.EnableIPv6Address = state.IPv6;
        t.EnableLegacyProtect = state.UseSingBox;
        t.DnsMode = state.Dns;
        t.RouteExcludeAddress = state.Exclusions?.ToList();
        t.ManagedLan = state.ManagedLan?.ToList();
    }

    public static void Recommend(RouteProtection state)
    {
        state.AutoRoute = state.StrictRoute = state.IPv6 = state.UseSingBox = true;
        state.Dns = "hijack";
    }

    internal static string? Validate(RouteProtection state)
    {
        if (!state.AutoRoute && state.StrictRoute)
            return "Для запрета обхода VPN включите автоматическую настройку маршрутов.";
        if (!string.IsNullOrEmpty(state.Dns) && !Global.TunDnsModes.Contains(state.Dns))
            return "Выберите режим DNS из списка.";
        foreach (var range in state.Exclusions ?? [])
        {
            if (!Network.TryParse(range, out var net) || net.PrefixLength == 0)
                return "Проверьте исключения VPN. Укажите адрес сети с маской, например 192.168.0.0/24. Нулевая маска отключит VPN.";
        }
        return null;
    }

    internal static bool Matches(RouteProtection? a, RouteProtection b) =>
        a != null && a.AutoRoute == b.AutoRoute && a.StrictRoute == b.StrictRoute && a.IPv6 == b.IPv6 &&
        a.UseSingBox == b.UseSingBox && a.Dns == b.Dns &&
        (a.Exclusions ?? []).SequenceEqual(b.Exclusions ?? []) && (a.ManagedLan ?? []).SequenceEqual(b.ManagedLan ?? []);

    internal static async Task<bool> RememberVerified(TunModeItem t, RouteProtection? loaded, Func<Task<int>> save)
    {
        if (!t.EnableTun || loaded == null || !Matches(loaded, Capture(t)) ||
            Matches(t.VerifiedProtection, loaded) || Validate(loaded) != null) return true;
        var previous = t.VerifiedProtection;
        t.VerifiedProtection = Capture(t);
        if (await save() == 0) return true;
        t.VerifiedProtection = previous;
        return false;
    }

    internal static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 ||
            b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    internal static string? LanNetwork(IPAddress ip, int prefix, IPAddress gateway)
    {
        if (prefix is < 16 or > 30 || !IsPrivate(ip) || !IsPrivate(gateway) || ip.Equals(gateway)) return null;
        var bytes = ip.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(bytes[i] & (0xff << Math.Clamp((i + 1) * 8 - prefix, 0, 8)));
        var network = new Network(new IPAddress(bytes), prefix);
        return network.Contains(gateway) ? network.ToString() : null;
    }

    private static Dictionary<string, IPAddress> Gateways()
    {
        var networks = new Dictionary<string, IPAddress>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
            {
                var props = adapter.GetIPProperties();
                foreach (var ip in props.UnicastAddresses.Where(x => IsPrivate(x.Address)))
                foreach (var gateway in props.GatewayAddresses)
                    if (LanNetwork(ip.Address, ip.PrefixLength, gateway.Address) is { } range)
                        networks[range] = gateway.Address;
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            Logging.SaveLog(nameof(Gateways), ex);
        }
        return networks;
    }

    public static List<string> LocalNetworks() => Gateways().Keys.ToList();

    public static void SetLan(RouteProtection state, IEnumerable<string> ranges)
    {
        var manual = state.Exclusions?.ToList() ?? [];
        foreach (var owned in state.ManagedLan ?? []) manual.Remove(owned);
        state.ManagedLan = ranges.Where(r => Network.TryParse(r, out var net) &&
            net.PrefixLength is >= 16 and <= 30 && IsPrivate(net.BaseAddress)).Except(manual).ToList();
        state.Exclusions = [.. manual, .. state.ManagedLan];
    }

    // Remember only the networks the user selected. Never extend the exception to a new Wi-Fi.
    internal static void LimitLan(RouteProtection state, IEnumerable<string> current)
    {
        if (state.ManagedLan is not { Count: > 0 }) return;
        var active = state.ManagedLan.Intersect(current).Intersect(state.Exclusions ?? []).ToList();
        SetLan(state, active);
    }

    public static string RouterReport(IEnumerable<string>? exclusions, bool tun) =>
        RouterReport(exclusions, tun, Gateways());

    internal static string RouterReport(IEnumerable<string>? exclusions, bool tun, Dictionary<string, IPAddress> gateways)
    {
        var router = IPAddress.Parse("192.168.0.1");
        if (!gateways.Keys.Any(n => Network.Parse(n).Contains(router)))
        {
            if (gateways.Count == 0)
                return "Шлюз домашней сети не найден. Уточните адрес роутера в свойствах сети Windows.";
            router = gateways.Values.First();
        }
        var bypass = exclusions?.Any(n => Network.TryParse(n, out var net) && net.Contains(router)) == true;
        if (tun && !bypass) return $"Для {router} нет исключения VPN. В разделе «Маршруты» разрешите доступ к домашней сети и повторите проверку.";
        return $"{router} входит в локальную подсеть. Проверьте доступ в браузере и правила брандмауэра. Ответ роутера не проверялся.";
    }
}
