namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel : MyReactiveObject
{
    public Interaction<string, RxVoid> SetClipboardDataInteraction { get; } = new();
    public Interaction<RxVoid, string?> PasswordInputInteraction { get; } = new();
    public Interaction<RxVoid, RxVoid> DispatcherRefreshIconInteraction { get; } = new();
    public EventChannel<bool> SubscriptionsUpdateRequested { get; } = new();
    public EventChannel<bool?> ShowHideWindowRequested { get; } = new();

    private static readonly Lazy<StatusBarViewModel> _instance = new(() => new());
    public static StatusBarViewModel Instance => _instance.Value;

    public EventChannel<RxVoid> ReloadRequested { get; } = new();
    public EventChannel<RxVoid> AddServerViaScanRequested { get; } = new();
    public EventChannel<RxVoid> AddServerViaClipboardRequested { get; } = new();
    public EventChannel<ServerSpeedItem> SpeedSampleReceived { get; } = new();

    private const int MaxSpeedHistorySamples = 60;
    private readonly Queue<(long DownKbps, long UpKbps)> _speedHistory = new(MaxSpeedHistorySamples);

    public IReadOnlyList<(long DownKbps, long UpKbps)> GetSpeedHistory() => _speedHistory.ToArray();

    #region ObservableCollection

    public BulkObservableCollection<RoutingItem> RoutingItems { get; } = [];

    [Reactive]
    public partial RoutingItem SelectedRouting { get; set; }

    #endregion ObservableCollection

    public ReactiveCommand<RxVoid, RxVoid> AddServerViaClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateViaProxyCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CopyProxyCmdToClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> NotifyLeftClickCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ShowWindowCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> HideWindowCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> TestAvailabilityCmd { get; }

    #region System Proxy

    [Reactive]
    public partial bool BlSystemProxyClear { get; set; }

    [Reactive]
    public partial bool BlSystemProxySet { get; set; }

    [Reactive]
    public partial bool BlSystemProxyNothing { get; set; }

    [Reactive]
    public partial bool BlSystemProxyPac { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> SystemProxyClearCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxySetCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxyNothingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SystemProxyPacCmd { get; }

    [Reactive]
    public partial int SystemProxySelected { get; set; }

    [Reactive]
    public partial bool BlSystemProxyPacVisible { get; set; }

    #endregion System Proxy

    #region UI

    [Reactive]
    public partial string InboundDisplay { get; set; }

    [Reactive]
    public partial string InboundLanDisplay { get; set; }

    [Reactive]
    public partial string RunningServerDisplay { get; set; }

    [Reactive]
    public partial string RunningServerToolTipText { get; set; }

    [Reactive]
    public partial string RunningInfoDisplay { get; set; }

    [Reactive]
    public partial string SpeedProxyDisplay { get; set; }

    [Reactive]
    public partial string SpeedDirectDisplay { get; set; }

    [Reactive]
    public partial long ProxyUpBps { get; set; }

    [Reactive]
    public partial long ProxyDownBps { get; set; }

    [Reactive]
    public partial long DirectUpBps { get; set; }

    [Reactive]
    public partial long DirectDownBps { get; set; }

    [Reactive]
    public partial string ProxyUpDisplay { get; set; }

    [Reactive]
    public partial string ProxyDownDisplay { get; set; }

    [Reactive]
    public partial string DirectUpDisplay { get; set; }

    [Reactive]
    public partial string DirectDownDisplay { get; set; }

    [Reactive]
    public partial string ActiveServerName { get; set; }

    [Reactive]
    public partial string ActiveRoutingName { get; set; }

    /// <summary>Remaining traffic / days of the active server's subscription; empty without provider metadata.</summary>
    [Reactive]
    public partial string ActiveSubscriptionDisplay { get; set; }

    /// <summary>Full usage line of the active server's subscription, for the tooltip.</summary>
    [Reactive]
    public partial string ActiveSubscriptionToolTip { get; set; }

    /// <summary>Less than 10% traffic left or expiring within 3 days.</summary>
    [Reactive]
    public partial bool ActiveSubscriptionWarning { get; set; }

    [Reactive]
    public partial bool HasActiveServer { get; set; }

    [Reactive]
    public partial bool EnableTun { get; set; }

    [Reactive]
    public partial bool EnableKillSwitch { get; set; }

    [Reactive]
    public partial bool EnableAether { get; set; }

    [Reactive]
    public partial bool AetherUseHttp2 { get; set; }

    [Reactive]
    public partial string AetherStatusDisplay { get; set; }

    private bool _aetherBusy;
    private string? _preAetherServerIndexId;
    private bool _aetherAutoEnabledProxy;

    [Reactive]
    public partial bool BlIsNonWindows { get; set; }

    #endregion UI

    #region Connection indicator

    // Only the monitor may confirm a working route for the current core generation.
    [Reactive]
    public partial bool BlConnected { get; set; }

    [Reactive]
    public partial string ConnectionStateDisplay { get; set; }

    // True from the moment "connect" is requested until the toggle finishes (or times out).
    [Reactive]
    public partial bool IsConnecting { get; set; }

    // Last measured delay of the active server, ms: 0 = not tested, -1 = timeout.
    [Reactive]
    public partial int ActiveServerDelay { get; set; }

    // "<server name> · <routing name>" for the top bar indicator.
    [Reactive]
    public partial string ConnectionSummaryDisplay { get; set; }

    private string _runningServerName = string.Empty;
    private string _runningIndexId = string.Empty;

    private static readonly TimeSpan ConnectingTimeout = TimeSpan.FromSeconds(15);

    // False until the server list has been read once, so startup does not flash "no server".
    private bool _blServersLoaded;

    #endregion Connection indicator

    public StatusBarViewModel() : this(runInit: true)
    {
    }

    internal StatusBarViewModel(bool runInit)
    {
        _config = ConfigTextHandler.Config;
        SelectedRouting = new();
        RunningServerToolTipText = GetRunningServerToolTipText("-");
        BlSystemProxyPacVisible = Utils.IsWindows();
        BlIsNonWindows = Utils.IsNonWindows();
        ConnectionStateDisplay = ResUI.TbDisconnected;
        ConnectionSummaryDisplay = string.Empty;
        ActiveServerName = string.Empty;
        ActiveRoutingName = string.Empty;
        ActiveSubscriptionDisplay = string.Empty;
        ActiveSubscriptionToolTip = string.Empty;
        HasActiveServer = false;
        ProxyUpDisplay = $"{Utils.HumanFy(0)}/s";
        ProxyDownDisplay = $"{Utils.HumanFy(0)}/s";
        DirectUpDisplay = $"{Utils.HumanFy(0)}/s";
        DirectDownDisplay = $"{Utils.HumanFy(0)}/s";
        AetherStatusDisplay = "Готов (WARP MASQUE · SOCKS5 127.0.0.1:1819)";

        if (_config.TunModeItem.EnableTun && AllowEnableTun())
        {
            EnableTun = true;
        }
        else
        {
            _config.TunModeItem.EnableTun = EnableTun = false;
        }

        if (_config.TunModeItem.EnableKillSwitch && Utils.IsWindows() && Utils.IsAdministrator())
        {
            if (runInit) _ = ResumeProtectionAsync();
        }
        else
        {
            if (runInit && _config.TunModeItem.EnableKillSwitch && Utils.IsWindows())
                NoticeManager.Instance.EnqueueWarning("Проверьте Kill Switch. Для управления брандмауэром нужны права администратора.");
            _config.TunModeItem.EnableKillSwitch = EnableKillSwitch = false;
        }

        #region WhenAnyValue && ReactiveCommand

        this.WhenAnyValue(x => x.SelectedRouting)
            .Where(y => y != null && !y.Remarks.IsNullOrEmpty())
            .SubscribeAsync(async _ => await RoutingSelectedChangedAsync());

        TrayToggle = ReactiveCommand.CreateFromTask(ToggleConnectionAsync);
        PauseFive = ReactiveCommand.CreateFromTask(() => PauseFor(5));
        PauseFifteen = ReactiveCommand.CreateFromTask(() => PauseFor(15));
        PauseThirty = ReactiveCommand.CreateFromTask(() => PauseFor(30));
        ProMode = _config.SystemProxyItem.ProMode;
        this.WhenAnyValue(x => x.ProMode).Skip(1).SubscribeAsync(async value =>
        {
            _config.SystemProxyItem.ProMode = value;
            await ConfigTextHandler.SaveConfig();
        });
        QualityIndex = _recovery.Profile = Math.Clamp(_config.SystemProxyItem.QualityProfile, 0, QualityNames.Length - 1);
        AdaptiveMtu = _config.SystemProxyItem.AdaptiveMtu;
        this.WhenAnyValue(x => x.QualityIndex).Skip(1).Where(i => i >= 0 && i < QualityNames.Length)
            .SubscribeAsync(async i =>
            {
                _config.SystemProxyItem.QualityProfile = _recovery.Profile = i;
                this.RaisePropertyChanged(nameof(ProfileHint));
                await ConfigTextHandler.SaveConfig();
            });
        this.WhenAnyValue(x => x.AdaptiveMtu).Skip(1).SubscribeAsync(async value =>
        {
            _config.SystemProxyItem.AdaptiveMtu = value;
            await ConfigTextHandler.SaveConfig();
            if (EnableTun) ReloadRequested.Publish();
        });
        SkipUdp = _config.SystemProxyItem.SkipUdp;
        this.WhenAnyValue(x => x.SkipUdp).Skip(1).SubscribeAsync(async value =>
        {
            CancelSurvey();
            Recommendation = Ranking = "";
            _config.SystemProxyItem.SkipUdp = value;
            await ConfigTextHandler.SaveConfig();
        });
        CrossSubscriptions = _config.SystemProxyItem.CrossSubscriptions;
        this.WhenAnyValue(x => x.CrossSubscriptions).Skip(1).SubscribeAsync(async value =>
        {
            CancelSurvey();
            Recommendation = Ranking = "";
            _config.SystemProxyItem.CrossSubscriptions = value;
            await ConfigTextHandler.SaveConfig();
        });
        this.WhenAnyValue(x => x.ActiveServerDelay).Subscribe(ms => LatencyLabel = ms > 0 ? $"{ms} мс" : "—");
        AutoFailover = _config.SystemProxyItem.AutoFailover;
        this.WhenAnyValue(x => x.AutoFailover).Skip(1).SubscribeAsync(async value =>
        {
            _config.SystemProxyItem.AutoFailover = value;
            await ConfigTextHandler.SaveConfig();
        });

        SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
        this.WhenAnyValue(x => x.SystemProxySelected)
            .Where(y => y >= 0)
            .SubscribeAsync(async _ => await DoSystemProxySelected());

        this.WhenAnyValue(x => x.EnableTun)
            .SubscribeAsync(async _ => await DoEnableTun());

        this.WhenAnyValue(x => x.EnableKillSwitch)
            .Skip(1)
            .SubscribeAsync(async _ => await DoEnableKillSwitch());

        this.WhenAnyValue(x => x.EnableAether)
            .SubscribeAsync(async _ => await DoEnableAether());

        this.WhenAnyValue(
                x => x.BlSystemProxySet,
                x => x.BlSystemProxyPac,
                x => x.EnableTun,
                (sysProxySet, sysProxyPac, tun) => sysProxySet || sysProxyPac || tun)
            .Subscribe(_ => UpdateConnectionState());

        this.WhenAnyValue(x => x.SelectedRouting)
            .Subscribe(_ => UpdateConnectionSummary());

        CopyProxyCmdToClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await CopyProxyCmdToClipboard();
        });

        NotifyLeftClickCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(null);
            await Task.CompletedTask;
        });
        ShowWindowCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(true);
            await Task.CompletedTask;
        });
        HideWindowCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            ShowHideWindowRequested.Publish(false);
            await Task.CompletedTask;
        });

        AddServerViaClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
            {
                await AddServerViaClipboard();
            });
        AddServerViaScanCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaScan();
        });
        SubUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(false);
        });
        SubUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(true);
        });
        TestAvailabilityCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await TestServerAvailability();
        });

        //System proxy
        SystemProxyClearCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.ForcedClear);
        });
        SystemProxySetCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.ForcedChange);
        });
        SystemProxyNothingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.Unchanged);
        });
        SystemProxyPacCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SetListenerType(ESysProxyType.Pac);
        });

        #endregion WhenAnyValue && ReactiveCommand

        #region AppEvents

        AppEvents.DispatcherStatisticsRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async result => await UpdateStatistics(result));

        AppEvents.SysProxyChangeRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async result => await SetListenerType(result));

        #endregion AppEvents

        if (runInit)
        {
            _ = Init();
        }
    }

    private async Task Init()
    {
        await ConfigDbHandler.InitBuiltinRouting();
        await RefreshRoutingsMenu();
        await InboundDisplayStatus();
        // The view refreshes its icon on initialization; interaction handlers are not registered yet.
        await ChangeSystemProxyAsync(_config.SystemProxyItem.SysProxyType, false);
    }

    private async Task CopyProxyCmdToClipboard()
    {
        var cmd = Utils.IsWindows() ? "set" : "export";
        var address = $"{Global.Loopback}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}";

        var sb = new StringBuilder();
        sb.AppendLine($"{cmd} http_proxy={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} https_proxy={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} all_proxy={Global.Socks5Protocol}{address}");
        sb.AppendLine("");
        sb.AppendLine($"{cmd} HTTP_PROXY={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} HTTPS_PROXY={Global.HttpProtocol}{address}");
        sb.AppendLine($"{cmd} ALL_PROXY={Global.Socks5Protocol}{address}");

        await SetClipboardDataInteraction.HandleSafe(sb.ToString());
        NoticeManager.Instance.EnqueueSuccess(ResUI.CopiedToClipboard);
    }

    private async Task AddServerViaClipboard()
    {
        AddServerViaClipboardRequested.Publish();
        await Task.Delay(1000);
    }

    private async Task AddServerViaScan()
    {
        AddServerViaScanRequested.Publish();
        await Task.Delay(1000);
    }

    private async Task UpdateSubscriptionProcess(bool blProxy)
    {
        SubscriptionsUpdateRequested.Publish(blProxy);
        await Task.Delay(1000);
    }

    public async Task RefreshServersBiz()
    {
        //display running server
        var running = await ConfigTextHandler.GetDefaultServer();
        _blServersLoaded = true;
        if (running != null)
        {
            RunningServerDisplay = running.GetSummary();
            RunningServerToolTipText = GetRunningServerToolTipText(RunningServerDisplay);
            _runningServerName = running.Remarks.IsNullOrEmpty() ? RunningServerDisplay : running.Remarks;
            _runningIndexId = running.IndexId;
        }
        else
        {
            RunningServerDisplay = ResUI.CheckServerSettings;
            RunningServerToolTipText = GetRunningServerToolTipText(RunningServerDisplay);
            _runningServerName = string.Empty;
            _runningIndexId = string.Empty;
        }
        TransportLabel = DescribeTransport(running);
        var count = await SQLiteHelper.Instance.TableAsync<ProfileItem>().CountAsync();
        var groups = await SQLiteHelper.Instance.TableAsync<SubItem>().Where(g => g.Url != null && g.Url != "").CountAsync();
        LibraryLabel = $"{count} / {groups}";
        await UpdateActiveSubscriptionInfo(running);
        ActiveServerDelay = ProfileExManager.Instance.GetTestDelay(_runningIndexId);
        UpdateConnectionState();
        UpdateConnectionSummary();
    }

    private async Task UpdateActiveSubscriptionInfo(ProfileItem? running)
    {
        SubItem? subItem = null;
        try
        {
            if (running?.Subid.IsNotEmpty() == true)
            {
                subItem = await ConfigDbQuery.GetSubItem(running.Subid);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(StatusBarViewModel), ex);
        }

        var now = DateTimeOffset.Now;
        ActiveSubscriptionDisplay = SubscriptionMetadataFormatter.FormatRemaining(subItem, now);
        ActiveSubscriptionToolTip = SubscriptionMetadataFormatter.FormatUsage(subItem, now);
        ActiveSubscriptionWarning = SubscriptionMetadataFormatter.IsWarning(subItem, now);
    }

    internal Func<Task>? PrepareProxyCore { get; set; }

    // Unchanged is also used for clients that explicitly use a local proxy.
    internal static bool RequiresCore(ESysProxyType mode, bool tun) =>
        tun || mode != ESysProxyType.ForcedClear;

    internal bool NeedsCore => RequiresCore(_config.SystemProxyItem.SysProxyType, EnableTun || _config.TunModeItem.EnableTun);

    internal static async Task<bool> EnsureProxyReady(Func<bool> ready, Func<Task>? prepare)
    {
        if (ready()) return true;
        if (prepare == null) return false;
        await prepare();
        return ready();
    }

    private bool IsTrafficRouted => BlSystemProxySet || BlSystemProxyPac || EnableTun;

    private void UpdateConnectionState()
    {
        HasActiveServer = _runningServerName.IsNotEmpty();
        var route = (_runningIndexId, BlSystemProxySet, BlSystemProxyPac, EnableTun);
        if (_route == route) return;
        _route = route;
        QualityHistory = _recovery.History(_runningIndexId);
        _recovery.Reset();
        ResetVerification();
    }

    private void UpdateConnectionSummary()
    {
        HasActiveServer = _runningServerName.IsNotEmpty();
        ActiveRoutingName = SelectedRouting?.Remarks.IsNotEmpty() == true
            ? GetRoutingDisplayName(SelectedRouting.Remarks)
            : string.Empty;

        if (!HasActiveServer)
        {
            ActiveServerName = _blServersLoaded ? ResUI.TbNoServerSelected : string.Empty;
            ConnectionSummaryDisplay = ActiveServerName;
            return;
        }

        ActiveServerName = _runningServerName;
        var parts = new List<string> { ActiveServerName };
        if (ActiveRoutingName.IsNotEmpty())
        {
            parts.Add(ActiveRoutingName);
        }
        ConnectionSummaryDisplay = string.Join(" · ", parts);
    }

    /// <summary>
    /// Built-in routing presets are stored as "V4-&lt;name&gt;"; the version prefix is technical
    /// and is not shown in the top bar.
    /// </summary>
    public static string GetRoutingDisplayName(string? remarks)
    {
        if (remarks.IsNullOrEmpty())
        {
            return string.Empty;
        }
        var match = Regex.Match(remarks, @"^V\d+-(.+)$");
        return match.Success ? match.Groups[1].Value : remarks;
    }

    /// <summary>
    /// Top bar connection toggle. Reuses the existing system proxy / TUN switches:
    /// Save both switches before disconnecting so TUN-only sessions stay TUN-only.
    /// </summary>
    public async Task ToggleConnectionAsync()
    {
        if (!IsTrafficRouted)
        {
            if (IsConnecting) return;
            CancelSurvey();
            // Without an active server the core is not running: pointing the system proxy
            // at the local port would cut the user off from the network.
            if (await ConfigTextHandler.GetDefaultServer() == null)
            {
                NoticeManager.Instance.EnqueueWarning(ResUI.TbNoServerSelectedTip);
                return;
            }

            IsConnecting = true;
            try
            {
                var prefs = _config.SystemProxyItem;
                if (prefs.ResumeTun) EnableTun = true;
                var connect = ResumeProxyMode(prefs.ResumeTun, prefs.ResumeProxy) is { } mode
                    ? SetListenerType(mode) : Task.CompletedTask;
                // The UI must not stay in "connecting" forever if the proxy switch hangs.
                await Task.WhenAny(connect, Task.Delay(ConnectingTimeout));
                if (connect.IsCompleted)
                {
                    await connect;
                }
            }
            finally
            {
                IsConnecting = false;
            }
            // The monitor verifies the route after the core is ready.
            return;
        }

        _config.SystemProxyItem.ResumeTun = EnableTun;
        _config.SystemProxyItem.ResumeProxy = _config.SystemProxyItem.SysProxyType;
        if (_config.SystemProxyItem.SysProxyType is ESysProxyType.ForcedChange or ESysProxyType.Pac)
        {
            await SetListenerType(ESysProxyType.ForcedClear);
        }
        if (EnableTun)
        {
            EnableTun = false;
        }
    }

    internal static ESysProxyType? ResumeProxyMode(bool tun, ESysProxyType? previous) =>
        previous is ESysProxyType.Pac or ESysProxyType.ForcedChange ? previous :
        tun ? null : ESysProxyType.ForcedChange;

    private string GetRunningServerToolTipText(string serverInfo)
    {
        return Utils.IsLinux() ? Global.AppDisplayName : serverInfo;
    }

    public async Task<AvailabilityCheckResult?> TestServerAvailability()
    {
        var item = await ConfigTextHandler.GetDefaultServer();
        if (item == null)
        {
            return null;
        }

        await TestServerAvailabilitySub(ResUI.Speedtesting);

        var generation = _generation;
        var result = await Task.Run(ConnectionHandler.RunAvailabilityCheck);
        if (generation != _generation || item.IndexId != _config.IndexId) return null;
        var msg = string.Format(ResUI.TestMeOutput, result.Time, result.Ip);
        if (!IsTrafficRouted) ConnectionFaultManager.Instance.ReportAvailability(result.Time > 0);

        var ip = result.GetValidIp();
        if (ip.IsNotEmpty())
        {
            ProfileExManager.Instance.SetTestIpInfo(item.IndexId, ip);
        }
        if (result.Time > 0)
        {
            ProfileExManager.Instance.SetTestDelay(item.IndexId, result.Time);
        }
        SetActiveServerDelay(item.IndexId, result.Time > 0 ? result.Time : -1);

        NoticeManager.Instance.SendMessageEx(msg);
        await TestServerAvailabilitySub(msg);
        return result;
    }

    /// <summary>
    /// Updates the dashboard signal bars when a delay test finished for the running server.
    /// </summary>
    public void SetActiveServerDelay(string? indexId, int delay)
    {
        if (indexId.IsNullOrEmpty() || indexId != _runningIndexId)
        {
            return;
        }
        RxSchedulers.MainThreadScheduler.Schedule(() => { ActiveServerDelay = delay; });
    }

    private async Task TestServerAvailabilitySub(string msg)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            _ = TestServerAvailabilityResult(msg);
        });
        await Task.CompletedTask;
    }

    public async Task TestServerAvailabilityResult(string msg)
    {
        RunningInfoDisplay = msg;
        await Task.CompletedTask;
    }

    #region System proxy and Routings

    private async Task SetListenerType(ESysProxyType type)
    {
        if (_config.SystemProxyItem.SysProxyType == type)
        {
            return;
        }
        // Never point Windows at another application's listener if our core failed to bind.
        if (type is ESysProxyType.ForcedChange or ESysProxyType.Pac && !EnableTun && !EnableAether)
        {
            if (!await EnsureProxyReady(() => Ready && _loadedId == _config.IndexId, PrepareProxyCore))
            {
                SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
                return;
            }
        }
        var external = type == ESysProxyType.ForcedClear && SysProxyHandler.RouteIntact(_config) == false;
        _config.SystemProxyItem.SysProxyType = type;
        await ChangeSystemProxyAsync(type, !external);
        NoticeManager.Instance.SendMessageEx($"{ResUI.TipChangeSystemProxy} - {GetSysProxyTypeDisplay(type)}");

        SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
        await ConfigTextHandler.SaveConfig();
    }

    private static string GetSysProxyTypeDisplay(ESysProxyType type)
    {
        return type switch
        {
            ESysProxyType.ForcedClear => ResUI.menuSystemProxyClear,
            ESysProxyType.ForcedChange => ResUI.menuSystemProxySet,
            ESysProxyType.Unchanged => ResUI.menuSystemProxyNothing,
            ESysProxyType.Pac => ResUI.menuSystemProxyPac,
            _ => type.ToString(),
        };
    }

    public async Task ChangeSystemProxyAsync(ESysProxyType type, bool blChange)
    {
        // Opening an idle client must leave the existing Windows proxy alone.
        if (blChange || type != ESysProxyType.ForcedClear)
            await SysProxyHandler.UpdateSysProxy(_config, false);

        BlSystemProxyClear = type == ESysProxyType.ForcedClear;
        BlSystemProxySet = type == ESysProxyType.ForcedChange;
        BlSystemProxyNothing = type == ESysProxyType.Unchanged;
        BlSystemProxyPac = type == ESysProxyType.Pac;

        if (blChange)
        {
            await DispatcherRefreshIconInteraction.HandleSafe(RxVoid.Default);
        }
    }

    public async Task RefreshRoutingsMenu()
    {
        var routings = await ConfigDbQuery.RoutingItems();

        RoutingItems.ReplaceRange(routings);

        SelectedRouting = routings.FirstOrDefault(t => t.IsActive == true);
    }

    private async Task RoutingSelectedChangedAsync()
    {
        if (SelectedRouting == null)
        {
            return;
        }

        var item = await ConfigDbQuery.GetRoutingItem(SelectedRouting?.Id);
        if (item is null)
        {
            return;
        }

        if (await ConfigDbHandler.SetDefaultRouting(item) == 0)
        {
            NoticeManager.Instance.SendMessageEx(ResUI.TipChangeRouting);
            RouteFeedback = NeedsCore ? "Профиль сохранён. Переподключаемся…" : "Профиль сохранён для следующего подключения.";
            if (NeedsCore) ReloadRequested.Publish();
            await DispatcherRefreshIconInteraction.HandleSafe(RxVoid.Default);
        }
    }

    private async Task DoSystemProxySelected()
    {
        if (_config.SystemProxyItem.SysProxyType == (ESysProxyType)SystemProxySelected)
        {
            return;
        }
        await SetListenerType((ESysProxyType)SystemProxySelected);
    }

    private async Task DoEnableTun()
    {
        if (_config.TunModeItem.EnableTun == EnableTun)
        {
            return;
        }

        _config.TunModeItem.EnableTun = EnableTun;

        if (EnableTun && AllowEnableTun() == false)
        {
            // When running as a non-administrator, reboot to administrator mode
            if (Utils.IsWindows())
            {
                _config.TunModeItem.EnableTun = false;
                await AppManager.Instance.RebootAsAdmin();
                return;
            }
            else
            {
                var password = await PasswordInputInteraction.HandleSafe(RxVoid.Default);
                if (password.IsNullOrEmpty())
                {
                    _config.TunModeItem.EnableTun = EnableTun = false;
                    return;
                }
            }
        }

        await ConfigTextHandler.SaveConfig();
        ReloadRequested.Publish();
    }

    private async Task ResumeProtectionAsync()
    {
        var (ok, error) = await KillSwitchManager.Instance.EngageAsync();
        _config.TunModeItem.EnableKillSwitch = ok;
        EnableKillSwitch = ok;
        if (!ok) NoticeManager.Instance.EnqueueError(error);
    }

    private async Task DoEnableKillSwitch()
    {
        if (_config.TunModeItem.EnableKillSwitch == EnableKillSwitch)
        {
            return;
        }

        if (EnableKillSwitch)
        {
            if (!Utils.IsWindows())
            {
                EnableKillSwitch = false;
                NoticeManager.Instance.EnqueueWarning("Kill Switch поддерживается только в Windows");
                return;
            }

            if (!Utils.IsAdministrator())
            {
                _config.TunModeItem.EnableKillSwitch = false;
                EnableKillSwitch = false;
                await AppManager.Instance.RebootAsAdmin();
                return;
            }

            var (ok, err) = await KillSwitchManager.Instance.EngageAsync();
            if (!ok)
            {
                _config.TunModeItem.EnableKillSwitch = false;
                EnableKillSwitch = false;
                NoticeManager.Instance.EnqueueError(err);
                return;
            }

            _config.TunModeItem.EnableKillSwitch = true;
            await ConfigTextHandler.SaveConfig();
            NoticeManager.Instance.EnqueueSuccess("Kill Switch включён · действуют исключения брандмауэра");
        }
        else
        {
            if (!await KillSwitchManager.Instance.DisengageAsync())
            {
                EnableKillSwitch = true;
                return;
            }
            _config.TunModeItem.EnableKillSwitch = false;
            await ConfigTextHandler.SaveConfig();
            NoticeManager.Instance.EnqueueSuccess("Kill Switch отключён");
        }
    }

    private async Task DoEnableAether()
    {
        if (_aetherBusy)
        {
            return;
        }

        _aetherBusy = true;
        try
        {
            if (EnableAether)
            {
                AetherStatusDisplay = AetherManager.Instance.IsInstalled
                    ? "Запуск Aether WARP…"
                    : "Скачивание Aether…";

                var current = await ConfigTextHandler.GetDefaultServer();
                _preAetherServerIndexId = current != null && current.Remarks != AetherManager.ProfileRemarks
                    ? current.IndexId
                    : null;

                var (ok, msg) = await AetherManager.Instance.StartAsync(AetherUseHttp2);
                if (!ok)
                {
                    _preAetherServerIndexId = null;
                    EnableAether = false;
                    AetherStatusDisplay = "Ошибка запуска Aether";
                    NoticeManager.Instance.EnqueueError(msg);
                    return;
                }

                await AetherManager.Instance.EnsureAndSelectProfileAsync();
                _aetherAutoEnabledProxy = false;
                if (!IsTrafficRouted)
                {
                    _aetherAutoEnabledProxy = true;
                    await SetListenerType(ESysProxyType.ForcedChange);
                }
                ReloadRequested.Publish();

                AetherStatusDisplay = string.IsNullOrEmpty(msg)
                    ? "Активен · WARP MASQUE (127.0.0.1:1819)"
                    : msg;
                NoticeManager.Instance.EnqueueSuccess("Aether WARP запущен и выбран активным сервером");
            }
            else
            {
                await AetherManager.Instance.StopAsync();
                if (!string.IsNullOrEmpty(_preAetherServerIndexId)
                    && await ConfigDbQuery.GetProfileItem(_preAetherServerIndexId) != null)
                {
                    await ConfigTextHandler.SetDefaultServerIndex(_preAetherServerIndexId);
                    if (_aetherAutoEnabledProxy)
                    {
                        await SetListenerType(ESysProxyType.ForcedClear);
                    }
                    ReloadRequested.Publish();
                }
                else
                {
                    if (_config.SystemProxyItem.SysProxyType is ESysProxyType.ForcedChange or ESysProxyType.Pac)
                    {
                        await SetListenerType(ESysProxyType.ForcedClear);
                    }
                    if (EnableTun)
                    {
                        EnableTun = false;
                    }
                }
                _preAetherServerIndexId = null;
                _aetherAutoEnabledProxy = false;
                AetherStatusDisplay = "Остановлен · резервный канал WARP MASQUE";
                NoticeManager.Instance.EnqueueSuccess("Aether WARP остановлен");
            }
        }
        finally
        {
            _aetherBusy = false;
        }
    }

    private bool AllowEnableTun()
    {
        if (Utils.IsWindows())
        {
            return Utils.IsAdministrator();
        }
        else if (Utils.IsLinux())
        {
            return AppManager.Instance.LinuxSudoPwd.IsNotEmpty();
        }
        else if (Utils.IsMacOS())
        {
            return AppManager.Instance.LinuxSudoPwd.IsNotEmpty();
        }
        return false;
    }

    #endregion System proxy and Routings

    #region UI

    public async Task InboundDisplayStatus()
    {
        StringBuilder sb = new();
        sb.Append($"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}");
        if (_config.Inbound.First().SecondLocalPortEnabled)
        {
            sb.Append($",{AppManager.Instance.GetLocalPort(EInboundProtocol.socks2)}");
        }
        sb.Append(']');
        InboundDisplay = $"{ResUI.LabLocal}:{sb}";

        if (_config.Inbound.First().AllowLANConn)
        {
            var lan = _config.Inbound.First().NewPort4LAN
                ? $"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks3)}]"
                : $"[{EInboundProtocol.mixed}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}]";
            InboundLanDisplay = $"{ResUI.LabLAN}:{lan}";
        }
        else
        {
            InboundLanDisplay = $"{ResUI.LabLAN}:{Global.None}";
        }
        await Task.CompletedTask;
    }

    public async Task UpdateStatistics(ServerSpeedItem update)
    {
        if (update == null)
        {
            return;
        }

        ProxyUpBps = update.ProxyUp;
        ProxyDownBps = update.ProxyDown;
        DirectUpBps = update.DirectUp;
        DirectDownBps = update.DirectDown;
        ProxyUpDisplay = $"{Utils.HumanFy(update.ProxyUp)}/s";
        ProxyDownDisplay = $"{Utils.HumanFy(update.ProxyDown)}/s";
        DirectUpDisplay = $"{Utils.HumanFy(update.DirectUp)}/s";
        DirectDownDisplay = $"{Utils.HumanFy(update.DirectDown)}/s";

        if (_speedHistory.Count >= MaxSpeedHistorySamples)
        {
            _speedHistory.Dequeue();
        }
        _speedHistory.Enqueue((Math.Max(0, update.ProxyDown), Math.Max(0, update.ProxyUp)));

        SpeedSampleReceived.Publish(update);

        if (!_config.GuiItem.DisplayRealTimeSpeed)
        {
            return;
        }

        try
        {
            if (AppManager.Instance.IsRunningCore(ECoreType.sing_box))
            {
                SpeedProxyDisplay = string.Format(ResUI.SpeedDisplayText, EInboundProtocol.mixed, Utils.HumanFy(update.ProxyUp), Utils.HumanFy(update.ProxyDown));
                SpeedDirectDisplay = string.Empty;
            }
            else
            {
                SpeedProxyDisplay = string.Format(ResUI.SpeedDisplayText, Global.ProxyTag, Utils.HumanFy(update.ProxyUp), Utils.HumanFy(update.ProxyDown));
                SpeedDirectDisplay = string.Format(ResUI.SpeedDisplayText, Global.DirectTag, Utils.HumanFy(update.DirectUp), Utils.HumanFy(update.DirectDown));
            }
        }
        catch
        {
        }
        await Task.CompletedTask;
    }

    #endregion UI
}
