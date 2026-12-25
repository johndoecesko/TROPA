namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel
{
    [Reactive] public partial bool AutoFailover { get; set; }
    [Reactive] public partial bool RouteActive { get; set; }
    [Reactive] public partial string RouteDescription { get; set; } = "Выберите режим подключения";

    private readonly RecoveryPolicy _recovery = new();
    private (string, bool, bool, bool) _route;
    private System.Threading.Timer? _timer;
    private CancellationTokenSource? _probe;
    private DateTimeOffset _next;
    private DateTimeOffset _lastTick;
    internal static bool WakeDetected(DateTimeOffset previous, DateTimeOffset now) =>
        previous != default && (now < previous || now - previous > TimeSpan.FromSeconds(15));
    private int _generation;
    private bool _reloading;
    private bool _busy;
    private string? _loadedId;
    private bool Ready => _loadedId == _runningIndexId && CoreManager.Instance.IsRouteRunning;

    internal void MarkLoaded(string id) => _loadedId = id;

    internal void StartMonitor(ProfilesViewModel profiles)
    {
        if (_timer != null) return;
        _timer = new System.Threading.Timer(state =>
            RxSchedulers.MainThreadScheduler.Schedule(() => { _ = PollAsync(profiles); }),
            null, 1000, 1000);
        NetworkChange.NetworkAddressChanged += OnNetworkChange;
        AppEvents.AppExitRequested.AsObservable().Subscribe(_ =>
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkChange;
            _timer?.Dispose();
            _timer = null;
            _generation++;
            _probe?.Cancel();
        });
    }

    private void OnNetworkChange(object? sender, EventArgs args) =>
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            if (!_reloading) _recovery.Reset();
            ResetVerification();
            _next = DateTimeOffset.UtcNow.AddSeconds(1);
        });

    internal void BeginReload()
    {
        _reloading = true;
        _loadedId = null;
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
        var tick = DateTimeOffset.UtcNow;
        if (WakeDetected(_lastTick, tick))
        {
            _recovery.Reset();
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
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            _probe = timeout;
            var delay = Ready
                ? await ProbeAsync(_config.SpeedTestItem.SpeedPingTestUrl, timeout.Token) : -1;
            if (!Current()) return;
            if (!Ready) delay = -1;
            _probe = null;
            BlConnected = delay > 0;
            ActiveServerDelay = delay;
            ConnectionFaultManager.Instance.ReportAvailability(BlConnected);
            _next = DateTimeOffset.UtcNow.AddSeconds(BlConnected ? 8 : 2);
            ConnectionStateDisplay = BlConnected ? ResUI.TbConnected : "Нет ответа";
            var step = _recovery.Observe(id, delay, DateTimeOffset.UtcNow, AutoFailover && !EnableAether);
            if (step == RecoveryStep.Restart)
            {
                ConnectionStateDisplay = "Переподключение";
                ReloadRequested.Publish();
            }
            if (step != RecoveryStep.Switch) return;
            var active = await ConfigDbQuery.GetProfileItem(id);
            if (active == null || string.IsNullOrWhiteSpace(active.Subid)) return;
            var candidates = await ConfigDbQuery.ProfileItems(active.Subid);
            var target = _recovery.Select(active, candidates ?? [],
                await ProfileExManager.Instance.GetProfileExs(), DateTimeOffset.UtcNow);
            if (target == null || !Current() || !AutoFailover || EnableAether) return;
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
