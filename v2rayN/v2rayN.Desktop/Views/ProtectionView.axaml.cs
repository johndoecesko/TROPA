namespace v2rayN.Desktop.Views;

public partial class ProtectionView : ReactiveUserControl<MainWindowViewModel>
{
    public ProtectionView()
    {
        InitializeComponent();
        if (Utils.IsNonWindows() && !cmbSystemProxy.Items.IsReadOnly)
            cmbSystemProxy.Items.RemoveAt(cmbSystemProxy.Items.Count - 1);

        Loaded += (_, _) => RefreshPolicy();
        enableDevice.Click += async (_, _) => await ApplyAsync(ProtectionPolicy.Recommend, start: true);
        disableDevice.Click += (_, _) =>
        {
            if (ViewModel == null) return;
            ViewModel.StatusBarViewModel.EnableTun = false;
            protectionFeedback.Text = "Режим для всего устройства выключен. Проверьте режим подключения.";
        };
        recommended.Click += async (_, _) => await ApplyAsync(ProtectionPolicy.Recommend);
        restoreVerified.Click += async (_, _) => await ApplyAsync(restore: true);
        autoRoutes.Click += async (_, _) => await ApplyAsync(s => s.AutoRoute = autoRoutes.IsChecked == true);
        strictRoutes.Click += async (_, _) => await ApplyAsync(s => s.StrictRoute = strictRoutes.IsChecked == true);
        ipv6.Click += async (_, _) => await ApplyAsync(s => s.IPv6 = ipv6.IsChecked == true);
        dns.Click += async (_, _) => await ApplyAsync(s => s.Dns = dns.IsChecked == true ? "hijack" : "disabled");
    }

    private void RefreshPolicy()
    {
        if (ViewModel == null) return;
        var tun = ConfigTextHandler.Config.TunModeItem;
        autoRoutes.IsChecked = tun.AutoRoute;
        strictRoutes.IsChecked = tun.StrictRoute;
        ipv6.IsChecked = tun.EnableIPv6Address;
        dns.IsChecked = tun.DnsMode != "disabled";
        var routeText = tun.AutoRoute && tun.StrictRoute ? "строгие" : "возможен обход";
        var dnsText = tun.DnsMode == "disabled" ? "без перехвата" : tun.DnsMode == "hijack" ? "перехват" : "по настройкам адаптера";
        var ipText = tun.EnableIPv6Address ? "через VPN" : "возможен обход";
        summary.Text = $"Настройки VPN · Маршруты — {routeText} · DNS — {dnsText} · IPv6 — {ipText}";
        restoreVerified.IsEnabled = tun.VerifiedProtection != null;
        restoreHint.Text = restoreVerified.IsEnabled
            ? "Проверенные настройки вернут маршруты, адаптер, DNS, IPv6 и исключения на момент успешной проверки. Рекомендуемые сохранят текущие исключения."
            : "Проверенные настройки появятся после успешного подключения в режиме VPN для всего устройства. Рекомендуемые сохранят текущие исключения.";
    }

    private async Task ApplyAsync(Action<RouteProtection>? change = null, bool start = false, bool restore = false)
    {
        if (ViewModel == null || !IsEnabled) return;
        var tun = ConfigTextHandler.Config.TunModeItem;
        var next = restore ? tun.VerifiedProtection : ProtectionPolicy.Capture(tun);
        if (next == null) return;
        change?.Invoke(next);
        IsEnabled = false;
        protectionFeedback.Text = expertFeedback.Text = "Применяем настройки…";
        try
        {
            protectionFeedback.Text = expertFeedback.Text = await ViewModel.StatusBarViewModel.ApplyProtectionAsync(next, start);
        }
        catch (Exception)
        {
            protectionFeedback.Text = expertFeedback.Text = "Не удалось изменить защиту. Проверьте журнал и повторите попытку.";
        }
        finally
        {
            IsEnabled = true;
            RefreshPolicy();
        }
    }
}
