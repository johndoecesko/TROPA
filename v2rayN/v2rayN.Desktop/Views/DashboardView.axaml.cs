using Avalonia.Automation;
using Avalonia.Input.Platform;
using v2rayN.Desktop.Controls;

namespace v2rayN.Desktop.Views;

public partial class DashboardView : ReactiveUserControl<MainWindowViewModel>
{
    public event Action? TransferRequested;
    public event Action? NavigateToServersRequested;

    public event Action? NavigateToLogsRequested;

    public DashboardView()
    {
        InitializeComponent();
        transferSettings.Click += (_, _) => TransferRequested?.Invoke();
        InitSubscriptionPanel();

        if (Utils.IsNonWindows() && cmbSystemProxy.Items.IsReadOnly == false)
        {
            cmbSystemProxy.Items.RemoveAt(cmbSystemProxy.Items.Count - 1);
            btnQuickScan.IsVisible = false;
        }

        async Task Edit(int action, int remove = -1)
        {
            if (ViewModel != null)
                await ViewModel.StatusBarViewModel.EditRoute(ruleInput.Text ?? "", ruleType.SelectedIndex == 1, action, remove);
        }
        saveRoute.Click += async (_, _) => await Edit(ruleTarget.SelectedIndex);
        inspectRoute.Click += async (_, _) => await Edit(-1);
        removeRoute.Click += async (_, _) =>
        {
            if (personalRoutes.SelectedIndex >= 0) await Edit(-1, personalRoutes.SelectedIndex);
        };
        externalDns.Click += (_, _) => OpenTest("https://www.dnsleaktest.com/");
        externalIPv6.Click += (_, _) => OpenTest("https://test-ipv6.com/");
        suggestPeer.Click += async (_, _) =>
        {
            if (ViewModel != null) await ViewModel.StatusBarViewModel.PickMeasuredServer(ViewModel.ProfilesViewModel, false);
        };
        switchPeer.Click += async (_, _) =>
        {
            if (ViewModel != null) await ViewModel.StatusBarViewModel.PickMeasuredServer(ViewModel.ProfilesViewModel, true);
        };
        connectAuto.IsCheckedChanged += (_, _) =>
        {
            if (ViewModel?.StatusBarViewModel is { } bar)
                UpdateConnectionVisuals(bar.BlConnected, bar.IsConnecting, bar.RouteActive);
        };
        btnPower.Click += async (_, _) =>
        {
            if (ViewModel is not { } vm) return;
            var bar = vm.StatusBarViewModel;
            if (!bar.RouteActive) details.Offset = default;
            if (bar.RouteActive) await bar.ToggleConnectionAsync();
            else if (bar.SurveyBusy) bar.CancelSurvey();
            else if (!bar.HasActiveServer) showSubscription.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            else if (connectAuto.IsChecked == true) await bar.AutoConnectAsync(vm.ProfilesViewModel);
            else await bar.ToggleConnectionAsync();
        };
        cancelAuto.Click += (_, _) => ViewModel?.StatusBarViewModel.CancelSurvey();
        surveyPeers.Click += async (_, _) => { if (ViewModel is { } vm) await vm.StatusBarViewModel.SurveyAsync(vm.ProfilesViewModel); };
        surveySpeed.Click += async (_, _) => { if (ViewModel is { } vm) await vm.StatusBarViewModel.SurveyAsync(vm.ProfilesViewModel, true); };
        stopSurvey.Click += (_, _) => ViewModel?.StatusBarViewModel.CancelSurvey();
        checkInternet.Click += async (_, _) => { if (ViewModel != null) await ViewModel.StatusBarViewModel.CheckInternetAsync(); };
        checkConnection.Click += async (_, _) => { if (ViewModel != null) await ViewModel.StatusBarViewModel.DiagnoseAsync(false); };
        restartConnection.Click += async (_, _) => { if (ViewModel != null) await ViewModel.StatusBarViewModel.DiagnoseAsync(true); };
        copyReport.Click += async (_, _) =>
        {
            if (ViewModel != null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(ViewModel.StatusBarViewModel.Checks);
        };
        rememberWifi.Click += async (_, _) => { if (ViewModel != null) await ViewModel.StatusBarViewModel.RememberWifiAsync(false); };
        forgetWifi.Click += async (_, _) => { if (ViewModel != null) await ViewModel.StatusBarViewModel.RememberWifiAsync(true); };
        btnChooseServer.Click += (_, _) => { connectAuto.IsChecked = false; NavigateToServersRequested?.Invoke(); };
        btnFaultOtherServer.Click += (_, _) => NavigateToServersRequested?.Invoke();
        btnFaultLogs.Click += (_, _) => NavigateToLogsRequested?.Invoke();

        this.WhenActivated(disposables =>
        {
            if (ViewModel is null)
            {
                return;
            }

            speedGraph.SetSamples(ViewModel.StatusBarViewModel.GetSpeedHistory());

            this.WhenAnyValue(
                    v => v.ViewModel!.StatusBarViewModel.BlConnected,
                    v => v.ViewModel!.StatusBarViewModel.IsConnecting,
                    v => v.ViewModel!.StatusBarViewModel.RouteActive,
                    (connected, connecting, routed) => (connected, connecting, routed))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(t => UpdateConnectionVisuals(t.connected, t.connecting, t.routed))
                .DisposeWith(disposables);

            this.WhenAnyValue(v => v.ViewModel!.StatusBarViewModel.SurveyBusy,
                    v => v.ViewModel!.StatusBarViewModel.HasActiveServer,
                    (busy, hasServer) => (busy, hasServer))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    var bar = ViewModel.StatusBarViewModel;
                    UpdateConnectionVisuals(bar.BlConnected, bar.IsConnecting, bar.RouteActive);
                }).DisposeWith(disposables);

            this.WhenAnyValue(v => v.ViewModel!.StatusBarViewModel.ActiveServerDelay)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(UpdateSignalBars)
                .DisposeWith(disposables);

            ViewModel.StatusBarViewModel.SpeedSampleReceived
                .AsObservable()
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(sample => speedGraph.PushSample(sample.ProxyDown, sample.ProxyUp))
                .DisposeWith(disposables);
        });
    }

    private void InitSubscriptionPanel()
    {
        CancellationTokenSource? active = null;
        showSubscription.Click += (_, _) =>
        {
            details.Offset = default;
            subscriptionPanel.IsVisible = true;
            subscriptionInput.Focus();
        };
        closeSubscription.Click += (_, _) =>
        {
            if (active != null) return;
            subscriptionInput.Text = "";
            subscriptionResult.Text = "";
            allowSubscriptionId.IsVisible = openImported.IsVisible = subscriptionPanel.IsVisible = false;
        };
        pasteSubscription.Click += async (_, _) =>
        {
            try
            {
                if (TopLevel.GetTopLevel(this) is not Window owner) return;
                var text = await v2rayN.Desktop.Common.AvaUtils.GetClipboardData(owner);
                if (active != null || !subscriptionPanel.IsVisible) return;
                if (string.IsNullOrWhiteSpace(text))
                {
                    subscriptionResult.Text = "В буфере обмена нет текста";
                    subscriptionInput.Focus();
                    return;
                }
                subscriptionInput.Text = text.Trim();
            }
            catch { subscriptionResult.Text = "Вставьте ссылку сочетанием Ctrl+V"; return; }
            await Submit();
        };
        cancelSubscription.Click += (_, _) => active?.Cancel();
        openImported.Click += (_, _) => NavigateToServersRequested?.Invoke();
        subscriptionInput.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || active != null) return;
            allowSubscriptionId.IsVisible = openImported.IsVisible = false;
            importSubscription.IsVisible = !string.IsNullOrWhiteSpace(subscriptionInput.Text);
            subscriptionResult.Text = importSubscription.IsVisible ? "Нажмите Enter или «Загрузить серверы»." : "";
        };
        allowSubscriptionId.Click += async (_, _) => await Submit(true);
        async Task Submit(bool allowDeviceId = false)
        {
            if (active != null || ViewModel == null) return;
            active = new CancellationTokenSource();
            subscriptionInput.IsEnabled = pasteSubscription.IsEnabled = closeSubscription.IsEnabled = false;
            allowSubscriptionId.IsVisible = importSubscription.IsVisible = openImported.IsVisible = false;
            cancelSubscription.IsVisible = true;
            subscriptionResult.Text = "Загружаем серверы…";
            try
            {
                var result = await ViewModel.QuickImportAsync(subscriptionInput.Text, active.Token, allowDeviceId);
                allowSubscriptionId.IsVisible = result.OfferDeviceId;
                subscriptionResult.Text = result.Message;
                if (result.Count > 0)
                {
                    subscriptionInput.Text = "";
                    openImported.IsVisible = true;
                }
            }
            finally
            {
                active.Dispose();
                active = null;
                subscriptionInput.IsEnabled = pasteSubscription.IsEnabled = closeSubscription.IsEnabled = true;
                importSubscription.IsVisible = !allowSubscriptionId.IsVisible && !string.IsNullOrWhiteSpace(subscriptionInput.Text);
                cancelSubscription.IsVisible = false;
            }
        }
        importSubscription.Click += async (_, _) => await Submit();
        subscriptionInput.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Submit();
        };
    }

    private static void OpenTest(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { NoticeManager.Instance.EnqueueWarning("Не удалось открыть браузер"); }
    }

    private async void ChooseProfile(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } && ViewModel != null)
            await ViewModel.ProfilesViewModel.SetDefaultServer(id);
    }

    private void UpdateConnectionVisuals(bool connected, bool connecting, bool routed)
    {
        connectAuto.IsEnabled = ViewModel?.StatusBarViewModel.SurveyBusy != true;
        dotConnected.IsVisible = connected;
        dotDisconnected.IsVisible = !connected;
        var bar = ViewModel?.StatusBarViewModel;
        var action = routed ? "Отключить" : connecting ? "Подключение…" :
            bar?.SurveyBusy == true ? "Остановить" : bar?.HasActiveServer == false ? "Добавить подписку" :
            connectAuto.IsChecked == true ? "Автоподключение" : "Подключить";
        btnPower.IsEnabled = routed || !connecting;
        txtPowerAction.Text = action;
        ToolTip.SetTip(btnPower, action);
        AutomationProperties.SetName(btnPower, action);
    }

    /// <summary>
    /// Hero signal bars from the active server delay: 4 bars &lt; 150 ms, 3 &lt; 300, 2 &lt; 600,
    /// 1 otherwise; none (grey) when the server is untested (0) or timed out (&lt; 0).
    /// </summary>
    private void UpdateSignalBars(int delay)
    {
        var level = delay switch
        {
            <= 0 => 0,
            < 150 => 4,
            < 300 => 3,
            < 600 => 2,
            _ => 1,
        };

        var bars = new[] { sigBar1, sigBar2, sigBar3, sigBar4 };
        for (var i = 0; i < bars.Length; i++)
        {
            bars[i].Classes.Set("On", i < level);
        }
        pnlSignalBars.Classes.Set("SignalGood", level >= 3);
        pnlSignalBars.Classes.Set("SignalFair", level == 2);
        pnlSignalBars.Classes.Set("SignalPoor", level == 1);

        ToolTip.SetTip(pnlSignalBars, delay switch
        {
            0 => ResUI.LatencyUntested,
            < 0 => ResUI.LatencyTimeout,
            _ => string.Format(ResUI.LatencyMs, delay),
        });
    }
}
