namespace ServiceLib.Manager;

public static class NetworkPreferences
{
    public static readonly string[] Names = ["Автоматический", "Скорость", "Стабильный", "Игровой", "Публичный Wi-Fi", "Экономичный", "Свой"];
    public static int Interval(int mode) => mode switch { 2 or 3 => 5, 5 => 30, _ => 8 };
    public static int Mtu(int link) => Math.Clamp(link - 100, 1280, 1420);

    public static int EffectiveMtu(Config config)
    {
        if (!config.SystemProxyItem.AdaptiveMtu) return config.TunModeItem.Mtu;
        try
        {
            var link = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                .Select(n => n.GetIPProperties()).Where(p => p.GatewayAddresses.Count > 0)
                .Select(p => p.GetIPv4Properties()?.Mtu ?? 0).Where(m => m >= 1280).DefaultIfEmpty(1500).Min();
            return Mtu(link);
        }
        catch (NetworkInformationException) { return config.TunModeItem.Mtu; }
    }

    // Only read the current SSID after opting in. Do not retain or log the raw output.
    public static async Task<string?> WifiKey()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"),
                "wlan show interfaces") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8 });
            if (proc == null) return null;
            var text = proc.StandardOutput.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(3000);
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { proc.Kill(); return null; }
            var match = Regex.Match(await text, @"(?m)^[ \t]*SSID[ \t]*:[ \t]*([^\r\n]+)");
            if (!match.Success || match.Groups[1].Value.Contains('�')) return null;
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(match.Groups[1].Value.Trim())));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return null; }
    }
}
