namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel
{
    [Reactive] public partial bool AutoFailover { get; set; }
    [Reactive] public partial bool RouteActive { get; set; }
    [Reactive] public partial string TransportLabel { get; set; } = "—";
    [Reactive] public partial string LibraryLabel { get; set; } = "—";
    [Reactive] public partial string LatencyLabel { get; set; } = "—";

    internal static string DescribeTransport(ProfileItem? server)
    {
        if (server == null) return "Не выбран";
        var transport = server.ConfigType == EConfigType.Naive
            ? RequiresUdp(server) ? "QUIC" : "HTTPS" : server.Network == "raw" ? "TCP" : server.Network;
        return string.Join(" · ", new[] { server.ConfigType.ToString(), transport, server.StreamSecurity }
            .Where(s => !string.IsNullOrWhiteSpace(s) && s != "none").Select(s => s!.ToUpperInvariant()));
    }

    [Reactive] public partial string RouteDescription { get; set; } = "Выберите режим подключения";

    [Reactive] public partial bool ProMode { get; set; }
    [Reactive] public partial string QualityHistory { get; set; } = "Ожидаем замеры";
    [Reactive] public partial string PauseLabel { get; set; } = "";
    [Reactive] public partial string TrayAction { get; set; } = "Подключить";
    public ReactiveCommand<RxVoid, RxVoid> TrayToggle { get; }
    public ReactiveCommand<RxVoid, RxVoid> PauseFive { get; }
    public ReactiveCommand<RxVoid, RxVoid> PauseFifteen { get; }
    public ReactiveCommand<RxVoid, RxVoid> PauseThirty { get; }
    private DateTimeOffset? _resumeAt;

    internal async Task PauseFor(int minutes)
    {
        if (!IsTrafficRouted || EnableAether || EnableKillSwitch || minutes is not (5 or 15 or 30))
        {
            NoticeManager.Instance.EnqueueWarning("Пауза доступна при подключении без Kill Switch и Aether");
            return;
        }
        await ToggleConnectionAsync();
        if (IsTrafficRouted) return;
        _resumeAt = DateTimeOffset.Now.AddMinutes(minutes);
        PauseLabel = $"Пауза до {_resumeAt:HH:mm} · трафик идёт без VPN";
    }

    [Reactive] public partial string RouteFeedback { get; set; } = "";
    public string[] UserRoutes => (_config.SystemProxyItem.QuickRoutes ?? []).Select(QuickRoutes.Describe).ToArray();

    public async Task EditRoute(string input, bool application, int action, int remove = -1)
    {
        try
        {
            var rules = (_config.SystemProxyItem.QuickRoutes ?? []).ToList();
            if (remove >= 0)
            {
                if (remove >= rules.Count) return;
                rules.RemoveAt(remove);
            }
            else
            {
                var rule = QuickRoutes.Create(input, application, Math.Max(0, action));
                if (action < 0)
                {
                    var found = QuickRoutes.Match(rules, rule);
                    RouteFeedback = application && !EnableTun ? "Для программ включите VPN для всего устройства" :
                        found != null ? "По личным правилам · " + QuickRoutes.Describe(found) :
                        $"Личного правила нет. Действует профиль «{ActiveRoutingName}»";
                    return;
                }
                rules.RemoveAll(r => r.Remarks == rule.Remarks && (r.Process != null) == application);
                rules.Insert(0, rule);
            }
            var previous = _config.SystemProxyItem.QuickRoutes;
            _config.SystemProxyItem.QuickRoutes = rules;
            if (await ConfigTextHandler.SaveConfig() != 0)
            {
                _config.SystemProxyItem.QuickRoutes = previous;
                RouteFeedback = "Не удалось записать правила. Проверьте доступ к папке программы.";
                return;
            }
            this.RaisePropertyChanged(nameof(UserRoutes));
            RouteFeedback = application && !EnableTun ? "Сохранено. Для программ включите VPN для всего устройства." :
                NeedsCore ? "Правила сохранены. Переподключаемся…" : "Правила сохранены для следующего подключения.";
            if (NeedsCore) ReloadRequested.Publish();
        }
        catch (ArgumentException) { RouteFeedback = "Проверьте домен или имя программы без пути"; }
    }

    [Reactive] public partial string Checks { get; set; } = "Проверка использует адрес теста задержки и настройки VPN.";
    public async Task<string> ApplyProtectionAsync(RouteProtection next, bool start = false)
    {
        if (_reloading || SurveyBusy || IsConnecting || _savingProtection) return "Дождитесь завершения текущей операции.";
        _savingProtection = true;
        try { return await SaveProtectionAsync(next, start); }
        finally { _savingProtection = false; }
    }

    private bool _savingProtection;

    private async Task<string> SaveProtectionAsync(RouteProtection next, bool start)
    {
        if (start)
        {
            if (!HasActiveServer) return "Выберите сервер в разделе «Подключение».";
            if (EnableAether) return "Сначала отключите резервный канал Aether.";
            var server = await ConfigTextHandler.GetDefaultServer();
            if (server == null || server.ConfigType == EConfigType.Custom)
                return "Выберите обычный сервер. Пользовательская конфигурация управляет VPN самостоятельно.";
            ProtectionPolicy.Recommend(next);
        }
        if (ProtectionPolicy.Validate(next) is { } problem) return problem;
        if (next.ManagedLan is { Count: > 0 })
            ProtectionPolicy.LimitLan(next, ProtectionPolicy.LocalNetworks());
        var tun = _config.TunModeItem;
        var previous = ProtectionPolicy.Capture(tun);
        ProtectionPolicy.Apply(tun, next);
        var elevate = start && !EnableTun && Utils.IsWindows() && !AllowEnableTun();
        if (elevate) tun.EnableTun = true;
        if (await ConfigTextHandler.SaveConfig() != 0)
        {
            if (elevate) tun.EnableTun = false;
            ProtectionPolicy.Apply(tun, previous);
            return "Не удалось записать настройки. Проверьте доступ к папке программы.";
        }
        if (elevate)
        {
            if (!ProcUtils.RebootAsAdmin())
            {
                tun.EnableTun = false;
                await ConfigTextHandler.SaveConfig();
                return "VPN не включён. Подтвердите запуск TROPA от имени администратора.";
            }
            await AppManager.Instance.AppExitAsync(true);
            return "Перезапускаем TROPA для включения VPN.";
        }
        if (start && !EnableTun)
        {
            EnableTun = true;
            return "Запрошено включение VPN. Проверьте статус в разделе «Подключение».";
        }
        if (EnableTun) ReloadRequested.Publish();
        return EnableTun ? "Сохранено. Переподключаем VPN…" : "Сохранено. Изменения действуют в режиме VPN для всего устройства.";
    }

    public async Task CheckInternetAsync()
    {
        if (RouteActive || EnableKillSwitch || KillSwitchManager.Instance.IsActive)
        {
            Checks = "Прямой тест доступен только при отключённых TROPA и Kill Switch.";
            return;
        }
        if (!Uri.TryCreate(_config.SpeedTestItem.SpeedPingTestUrl, UriKind.Absolute, out var url) ||
            url.Scheme != "https" || url.UserInfo.Length != 0)
        {
            Checks = "Укажите адрес проверки задержки HTTPS без логина и пароля.";
            return;
        }
        var generation = _generation;
        Checks = "Проверяем доступность адреса теста…";
        using var limit = new CancellationTokenSource(6000);
        var results = await Task.WhenAll(NetworkCheck.Probe(url, false, limit.Token), NetworkCheck.Probe(url, true, limit.Token));
        Checks = generation != _generation ? "Маршрут изменился" :
            $"HTTPS (TCP) · {results[0]}\\nHTTP/3 (UDP) · {results[1]}\\nОтсутствие ответа HTTP/3 может означать, что сервер или система не поддерживает QUIC.";
    }

    public async Task DiagnoseAsync(bool repair)
    {
        if (repair)
        {
            if (!RouteActive) { Checks = "Сначала включите подключение"; return; }
            Checks = "Перезапуск ядра. После подключения повторите проверку.";
            ReloadRequested.Publish();
            return;
        }
        var generation = _generation;
        Checks = "Проверяем соединение…";
        try
        {
            using var timeout = new CancellationTokenSource(5000);
            var delay = Ready && RouteActive ? await ProbeAsync(_config.SpeedTestItem.SpeedPingTestUrl, timeout.Token) : -1;
            if (generation != _generation) { Checks = "Маршрут изменился. Повторите проверку."; return; }
            var intact = SysProxyHandler.RouteIntact(_config);
            var tun = _config.TunModeItem;
            var running = Ready && EnableTun ? _loadedProtection : null;
            var dnsRisk = running?.Dns != "hijack" || !running.UseSingBox;
            var v6Risk = running?.IPv6 != true || !running.AutoRoute;
            var router = ProtectionPolicy.RouterReport(running?.Exclusions ?? tun.RouteExcludeAddress, EnableTun);
            var result = new List<string>
            {
                NetworkInterface.GetIsNetworkAvailable() ? "Сетевой интерфейс доступен" : "Нет сети",
                NetworkCheck.Port(AppManager.Instance.GetLocalPort(EInboundProtocol.socks), CoreManager.Instance.IsCoreRunning,
                    IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(ep => ep.Port)),
                Ready ? "Ядро запущено" : "Ядро не готово",
                delay > 0 ? $"Ответ через SOCKS за {delay} мс" : "Нет подтверждённого ответа через SOCKS",
                !BlSystemProxySet && !BlSystemProxyPac ? "Системный прокси TROPA не выбран" :
                    intact == true ? "Системный прокси соответствует настройкам" :
                    intact == false ? "Прокси Windows изменён извне. Возможен трафик вне TROPA." : "Не удалось проверить прокси",
                running == null ? "VPN устройства не подтверждён." :
                    running.AutoRoute && running.StrictRoute ? "В настройках включён запрет обхода VPN. Действуют правила и исключения." :
                    "Возможен обход VPN. Примените рекомендуемые настройки в разделе «Защита».",
                dnsRisk ? "DNS · перехват не подтверждён" : "DNS · перехват настроен",
                v6Risk ? "IPv6 · возможен маршрут вне VPN" : "IPv6 · маршрут через VPN настроен",
                KillSwitchManager.Instance.IsActive ? "Kill Switch включён с исключениями" : "Kill Switch выключен",
                router,
                dnsRisk ? "Для защиты DNS откройте «Защита» и включите VPN для всего устройства." : "Проверьте DNS отдельно в браузере.",
                v6Risk ? "В разделе «Защита» включите VPN устройства с IPv6 и повторите проверку." : "Доступность внешнего IPv6 проверяется отдельно в браузере.",
                "Проверка настроек не подтверждает отсутствие утечек DNS и WebRTC."
            };
            Checks = string.Join(Environment.NewLine, result);
        }
        catch (Exception) { Checks = "Не удалось выполнить проверку. Проверьте адрес теста задержки."; }
    }

    [Reactive] public partial string Recommendation { get; set; } = "";

    public async Task PickMeasuredServer(ProfilesViewModel profiles, bool apply)
    {
        var generation = _generation;
        var active = await ConfigTextHandler.GetDefaultServer();
        if (active == null || string.IsNullOrWhiteSpace(active.Subid) || active.IsComplex() || EnableAether)
        {
            Recommendation = "Выберите обычный сервер подписки без Aether";
            return;
        }
        var peers = await SurveyPeers(active);
        var results = await ProfileExManager.Instance.GetProfileExs();
        var target = _recovery.Select(active, peers, results, DateTimeOffset.UtcNow, CrossSubscriptions);
        if (generation != _generation || _config.IndexId != active.IndexId) return;
        var peer = peers.FirstOrDefault(x => x.IndexId == target);
        if (target == null || peer == null)
        {
            Recommendation = "Нет измеренного резерва. Проверьте задержку серверов подписки.";
            return;
        }
        var caption = $"{peer.Remarks} · {ProfileExManager.Instance.GetTestDelay(target)} мс";
        if (!apply) { Recommendation = "Рекомендуемый резерв · " + caption; return; }
        await profiles.SetDefaultServer(target);
        Recommendation = "Запрошено переключение · " + caption;
    }

    public string[] QualityNames => NetworkPreferences.Names;
    [Reactive] public partial int QualityIndex { get; set; }
    [Reactive] public partial bool AdaptiveMtu { get; set; }
    [Reactive] public partial string WifiMessage { get; set; } = "";
    public string ProfileHint => QualityIndex switch
    {
        1 => "Приоритет скорости при выборе резерва",
        2 => "Приоритет доступности и ровной задержки",
        3 => "Приоритет низкой задержки и джиттера",
        4 => "Приоритет стабильности. Проверьте TUN, маршруты и Kill Switch отдельно.",
        5 => "Проверка раз в 30 секунд",
        6 => "Ручной выбор сервера. Автосмена отключена.",
        _ => "Сбалансированный выбор резерва"
    };

    private readonly RecoveryPolicy _recovery = new();
    private (string, bool, bool, bool) _route;
    private System.Threading.Timer? _timer;
    private CancellationTokenSource? _probe;
    private DateTimeOffset _next;
    private DateTimeOffset _lastTick;
    internal static bool WakeDetected(DateTimeOffset previous, DateTimeOffset now) =>
        previous != default && (now < previous || now - previous > TimeSpan.FromSeconds(15));
    private int _generation;
    private int _wifiGeneration;
    private string? _wifiKey;
    private bool _reloading;
    private bool _busy;
    private string? _loadedId;
    private bool Ready => _loadedId == _runningIndexId && CoreManager.Instance.IsRouteRunning;

    private RouteProtection? _loadedProtection;
    internal void MarkLoaded(string id, RouteProtection? protection)
    {
        _loadedId = id;
        _loadedProtection = protection;
    }

    internal async Task StartMonitor(ProfilesViewModel profiles)
    {
        if (_timer != null) return;
        _recovery.Restore(await ProfileExManager.Instance.GetProfileExs(), DateTimeOffset.UtcNow);
        QualityHistory = _recovery.History(_runningIndexId);
        _ = ApplyWifiAsync();
        _timer = new System.Threading.Timer(state =>
            RxSchedulers.MainThreadScheduler.Schedule(() => { _ = PollAsync(profiles); }),
            null, 1000, 1000);
        NetworkChange.NetworkAddressChanged += OnNetworkChange;
        AppEvents.AppExitRequested.AsObservable().Subscribe(_ =>
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkChange;
            CancelSurvey();
            _timer?.Dispose();
            _timer = null;
            _generation++;
            _probe?.Cancel();
        });
    }

    private void OnNetworkChange(object? sender, EventArgs args) =>
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            if (!_reloading)
            {
                CancelSurvey();
                _recovery.Reset();
                _ = ApplyWifiAsync();
            }
            ResetVerification();
            _next = DateTimeOffset.UtcNow.AddSeconds(1);
        });

    public async Task RememberWifiAsync(bool clear)
    {
        var item = _config.SystemProxyItem;
        _wifiGeneration++;
        if (clear)
        {
            item.WifiProfiles = null;
            item.WifiServers = null;
            _wifiKey = null;
            WifiMessage = "Привязки удалены";
        }
        else
        {
            var key = await NetworkPreferences.WifiKey();
            if (key == null) { WifiMessage = "Не удалось определить Wi-Fi в Windows"; return; }
            _wifiKey = key;
            (item.WifiProfiles ??= [])[key] = QualityIndex;
            if (BlConnected) (item.WifiServers ??= [])[key] = _runningIndexId;
            WifiMessage = "Профиль сохранён для текущего Wi-Fi";
        }
        await ConfigTextHandler.SaveConfig();
    }

    private async Task ApplyWifiAsync()
    {
        var version = ++_wifiGeneration;
        _wifiKey = null;
        if (_config.SystemProxyItem.WifiProfiles is not { Count: > 0 }) return;
        var key = await NetworkPreferences.WifiKey();
        if (version == _wifiGeneration && key != null && _config.SystemProxyItem.WifiProfiles is { } entries &&
            entries.TryGetValue(key, out var profile) && profile >= 0 && profile < QualityNames.Length)
        {
            _wifiKey = key;
            QualityIndex = profile;
        }
    }

    internal void BeginReload()
    {
        _reloading = true;
        _loadedId = null;
        _loadedProtection = null;
        ResetVerification();
    }

    internal void EndReload() => _reloading = false;

    private void ResetVerification()
    {
        _generation++;
        _probe?.Cancel();
        _next = DateTimeOffset.MinValue;
        BlConnected = false;
        RouteActive = IsTrafficRouted;
        TrayAction = RouteActive ? "Отключить" : "Подключить";
        Recommendation = "";
        if (RouteActive)
        {
            _resumeAt = null;
            PauseLabel = "";
        }
        RouteDescription = EnableTun ? "VPN устройства · TUN" :
            BlSystemProxyPac ? "Прокси по правилам PAC" :
            BlSystemProxySet ? "Системный прокси · только совместимые приложения" :
            _config.SystemProxyItem.ResumeTun ? "При подключении · TUN" :
            _config.SystemProxyItem.ResumeProxy == ESysProxyType.Pac ? "При подключении · PAC" :
            "При подключении · системный прокси";
        ConnectionStateDisplay = !RouteActive ? ResUI.TbDisconnected :
            !HasActiveServer ? ResUI.TbNoServerSelected : "Проверка соединения";
    }

    private async Task PollAsync(ProfilesViewModel profiles)
    {
        if (_timer != null && !_busy && !_reloading && _resumeAt is { } deadline && DateTimeOffset.Now >= deadline)
        {
            _resumeAt = null;
            PauseLabel = "";
            if (!IsTrafficRouted)
            {
                try { await ToggleConnectionAsync(); }
                catch (Exception ex) { Logging.SaveLog(nameof(PauseFor), ex); }
            }
            return;
        }
        var tick = DateTimeOffset.UtcNow;
        if (WakeDetected(_lastTick, tick))
        {
            CancelSurvey();
            if (RouteActive) Checks = "После перерыва повторно проверяем маршрут и соединение.";
            _recovery.Reset();
            _ = ApplyWifiAsync();
            ResetVerification();
        }
        _lastTick = tick;
        if (_busy || _timer == null || _reloading || !RouteActive || !HasActiveServer ||
            _runningIndexId != _config.IndexId) return;
        var now = DateTimeOffset.UtcNow;
        if (now < _next && (!BlConnected || Ready)) return;
        _busy = true;
        var generation = _generation;
        var id = _runningIndexId;
        bool Current() => generation == _generation && id == _config.IndexId && _timer != null;
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable())
            {
                BlConnected = false;
                ConnectionStateDisplay = "Нет сети";
                _next = now.AddSeconds(2);
                return;
            }
            if (SysProxyHandler.RouteIntact(_config) == false)
            {
                BlConnected = false;
                ConnectionStateDisplay = "Прокси Windows изменён";
                Checks = "Возможен выход трафика вне TROPA. Проверьте другой VPN или прокси. Автосмена приостановлена.";
                _next = now.AddSeconds(3);
                return;
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            _probe = timeout;
            var delay = Ready
                ? await ProbeAsync(_config.SpeedTestItem.SpeedPingTestUrl, timeout.Token) : -1;
            if (!Current()) return;
            if (!Ready) delay = -1;
            _probe = null;
            BlConnected = delay > 0;
            if (BlConnected && _wifiKey is { } key && _config.SystemProxyItem.WifiProfiles?.ContainsKey(key) == true)
                (_config.SystemProxyItem.WifiServers ??= [])[key] = id;
            if (BlConnected && EnableTun && Ready && !_reloading && !_savingProtection)
            {
                if (!await ProtectionPolicy.RememberVerified(_config.TunModeItem, _loadedProtection, ConfigTextHandler.SaveConfig))
                    NoticeManager.Instance.EnqueueWarning("Не удалось сохранить рабочие настройки VPN. Проверьте доступ к папке программы.");
                if (!Current()) return;
            }
            ActiveServerDelay = delay;
            ConnectionFaultManager.Instance.ReportAvailability(BlConnected);
            _next = DateTimeOffset.UtcNow.AddSeconds(BlConnected ? NetworkPreferences.Interval(QualityIndex) : 2);
            ConnectionStateDisplay = BlConnected ? ResUI.TbConnected : "Нет ответа";
            var step = _recovery.Observe(id, delay, DateTimeOffset.UtcNow, !SurveyBusy && AutoFailover && QualityIndex != 6 && !EnableAether);
            ProfileExManager.Instance.SaveProbes(id, _recovery.Snapshot(id), DateTimeOffset.UtcNow);
            QualityHistory = _recovery.History(id);
            if (step == RecoveryStep.Restart && !SurveyBusy)
            {
                ConnectionStateDisplay = "Переподключение";
                ReloadRequested.Publish();
            }
            if (step != RecoveryStep.Switch || SurveyBusy) return;
            var active = await ConfigDbQuery.GetProfileItem(id);
            if (active == null || string.IsNullOrWhiteSpace(active.Subid)) return;
            var candidates = await SurveyPeers(active);
            var scores = await ProfileExManager.Instance.GetProfileExs();
            var recent = scores.Where(r => DateTimeOffset.UtcNow.ToUnixTimeSeconds() - r.ProbeTime is >= 0 and <= 1800);
            var target = _recovery.Select(active, candidates, recent, DateTimeOffset.UtcNow, CrossSubscriptions);
            if (target == null && Current() && AutoFailover && !SurveyBusy && QualityIndex != 6 && !EnableAether)
            {
                ConnectionStateDisplay = "Проверка резерва";
                await SurveyAsync(profiles);
                if (!Current() || !AutoFailover || BlConnected || QualityIndex == 6 || EnableAether ||
                    !LastSurveyCompleted) return;
                candidates = await SurveyPeers(active);
                var refreshed = (await ProfileExManager.Instance.GetProfileExs()).Where(r =>
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - r.ProbeTime is >= 0 and <= 1800);
                target = _recovery.Select(active, candidates, refreshed,
                    DateTimeOffset.UtcNow, CrossSubscriptions);
            }
            if (target == null || !Current() || !AutoFailover || QualityIndex == 6 || EnableAether) return;
            ConnectionStateDisplay = "Смена сервера";
            await profiles.SetDefaultServer(target);
        }
        catch (Exception ex)
        {
            _probe = null;
            if (Current())
            {
                BlConnected = false;
                ConnectionStateDisplay = "Ошибка проверки";
                _next = DateTimeOffset.UtcNow.AddSeconds(5);
                Logging.SaveLog(nameof(PollAsync), ex);
            }
        }
        finally
        {
            _probe = null;
            _busy = false;
        }
    }

    internal static async Task<int> ProbeAsync(string url, CancellationToken token)
    {
        try
        {
            using var handler = HttpClientHelper.CreateSocketsHttpHandler(true);
            handler.AllowAutoRedirect = false;
            using var client = new HttpClient(handler);
            var watch = Stopwatch.StartNew();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            return AcceptResponse(response.RequestMessage!.RequestUri!, response.StatusCode)
                ? Math.Max(1, (int)watch.ElapsedMilliseconds) : -1;
        }
        catch (HttpRequestException) { return -1; }
        catch (OperationCanceledException) { return -1; }
    }

    internal static bool AcceptResponse(Uri url, HttpStatusCode status) =>
        url.AbsolutePath.EndsWith("/generate_204", StringComparison.OrdinalIgnoreCase)
            ? status == HttpStatusCode.NoContent : (int)status is >= 200 and < 300;
}
