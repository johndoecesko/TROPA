namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel
{
    [Reactive] public partial string SurveyText { get; set; } = "Проверка отправит запрос через каждый подходящий сервер.";
    [Reactive] public partial bool SurveyBusy { get; set; }
    [Reactive] public partial string Ranking { get; set; } = "";
    private bool LastSurveyCompleted;
    private CancellationTokenSource? _survey;

    [Reactive] public partial bool SkipUdp { get; set; }

    internal static bool RequiresUdp(ProfileItem p) => p.ConfigType is EConfigType.Hysteria2 or EConfigType.TUIC or EConfigType.WireGuard ||
        p.ConfigType == EConfigType.Naive && p.GetProtocolExtra().NaiveQuic == true ||
        p.Network is "quic" or "kcp";

    internal static bool CanSurvey(ProfileItem item) => item.IsSub && !item.IsComplex() &&
        item.ConfigType != EConfigType.Custom && item.Port is > 0 and <= 65535 &&
        !string.IsNullOrWhiteSpace(item.Address) && item.Address is not ("0.0.0.0" or "::") &&
        item.Remarks != AetherManager.ProfileRemarks;

    [Reactive] public partial bool CrossSubscriptions { get; set; }

    internal static List<ProfileItem> ScopePeers(IEnumerable<ProfileItem> peers, HashSet<string> enabled, string current, bool cross) =>
        peers.Where(p => CanSurvey(p) && !string.IsNullOrEmpty(p.Subid) && enabled.Contains(p.Subid) &&
            (cross || p.Subid == current)).ToList();

    private async Task<List<ProfileItem>> SurveyPeers(ProfileItem active)
    {
        if (string.IsNullOrEmpty(active.Subid)) return [];
        var cross = CrossSubscriptions;
        var enabled = (await ConfigDbQuery.SubItems() ?? []).Where(g => g.Enabled).Select(g => g.Id).ToHashSet();
        var peers = await ConfigDbQuery.ProfileItems(cross ? "" : active.Subid);
        return ScopePeers(peers ?? [], enabled, active.Subid, cross && CrossSubscriptions).Where(p => !SkipUdp || !RequiresUdp(p)).ToList();
    }

    public void CancelSurvey() => _survey?.Cancel();

    [Reactive] public partial string AutoMessage { get; set; } = "";

    public async Task AutoConnectAsync(ProfilesViewModel profiles)
    {
        if (SurveyBusy || IsConnecting || _reloading || RouteActive) return;
        if (QualityIndex == 6 || EnableAether || NeedsCore)
        {
            AutoMessage = "Для автоподбора отключите Aether и TUN, выберите обычный режим без локального прокси и профиль кроме «Эксперт».";
            return;
        }
        AutoMessage = "Проверка серверов…";
        await SurveyAsync(profiles, connect: true);
        AutoMessage = SurveyText;
    }

    public async Task SurveyAsync(ProfilesViewModel profiles, bool speed = false, bool connect = false)
    {
        if (SurveyBusy) return;
        if (EnableAether) { SurveyText = "Проверка недоступна с активным Aether."; return; }
        SurveyBusy = true;
        LastSurveyCompleted = false;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(speed ? 15 : 3));
        _survey = limit;
        try
        {
            var generation = _generation;
            if (connect && _resumeAt != null)
            {
                _resumeAt = null;
                PauseLabel = "";
            }
            var active = await ConfigDbQuery.GetProfileItem(_config.IndexId);
            var peers = active == null ? [] : await SurveyPeers(active);
            Ranking = Recommendation = "";
            if (peers.Count == 0) { SurveyText = "Выберите сервер включённой подписки."; return; }
            var completed = new ConcurrentDictionary<string, int>();
            var service = new SpeedtestService(_config, result =>
            {
                if (result.IndexId.IsNullOrEmpty()) return Task.CompletedTask;
                if (int.TryParse(result.Delay, out var delay) && delay != 0) completed[result.IndexId] = delay;
                RxSchedulers.MainThreadScheduler.Schedule(() =>
                {
                    if (_survey != limit) return;
                    _ = profiles.SetSpeedTestResult(result);
                    SurveyText = $"Проверено {completed.Count} из {peers.Count}";
                });
                return Task.CompletedTask;
            });
            SurveyText = $"Проверка · {peers.Count} серверов";
            foreach (var batch in peers.Chunk(12))
            {
                limit.Token.ThrowIfCancellationRequested();
                await service.RunLoop(speed ? ESpeedActionType.Mixedtest : ESpeedActionType.Realping, batch.ToList(), limit.Token);
            }
            limit.Token.ThrowIfCancellationRequested();
            foreach (var peer in peers)
            {
                var ms = completed.GetValueOrDefault(peer.IndexId, -1);
                _recovery.Record(peer.IndexId, ms);
                ProfileExManager.Instance.SetTestDelay(peer.IndexId, ms);
                ProfileExManager.Instance.SaveProbes(peer.IndexId, _recovery.Snapshot(peer.IndexId), DateTimeOffset.UtcNow);
            }
            await ProfileExManager.Instance.SaveTo();
            Ranking = _recovery.Ranking(peers, await ProfileExManager.Instance.GetProfileExs());
            QualityHistory = _recovery.History(_runningIndexId);
            SurveyText = $"Ответили {completed.Values.Count(ms => ms > 0)} из {peers.Count} · без результата {peers.Count - completed.Count}";
            if (!connect)
            {
                if (_config.IndexId == active!.IndexId) await PickMeasuredServer(profiles, false);
                LastSurveyCompleted = !limit.IsCancellationRequested;
                return;
            }

            var current = await SurveyPeers(active!);
            var allowed = current.Where(p => completed.TryGetValue(p.IndexId, out var delay) && delay > 0)
                .ToDictionary(p => p.IndexId, p => completed[p.IndexId]);
            var preferred = _wifiKey == null ? null : _config.SystemProxyItem.WifiServers?.GetValueOrDefault(_wifiKey);
            var target = _recovery.BestVerified(await ProfileExManager.Instance.GetProfileExs(), allowed, DateTimeOffset.UtcNow, preferred);
            limit.Token.ThrowIfCancellationRequested();
            if (target == null) { SurveyText = "Нет проверенных серверов. Проверьте сеть и подписки."; return; }
            if (_generation != generation || _config.IndexId != active!.IndexId || QualityIndex == 6 ||
                RouteActive || EnableAether || IsConnecting || NeedsCore || _reloading)
            {
                SurveyText = "Настройки или сеть изменились. Повторите автоподбор.";
                return;
            }
            if (target != active.IndexId)
            {
                await profiles.SetDefaultServer(target);
                await RefreshServersBiz();
            }
            limit.Token.ThrowIfCancellationRequested();
            if (_config.IndexId != target || _runningIndexId != target || RouteActive || IsConnecting ||
                EnableAether || QualityIndex == 6 || NeedsCore || _reloading)
            {
                SurveyText = "Выбор изменился. Автоподключение остановлено.";
                return;
            }
            _resumeAt = null;
            PauseLabel = "";
            SurveyText = $"Выбран сервер · {TransportLabel} · {allowed[target]} мс";
            await ToggleConnectionAsync();
            if (!RouteActive) SurveyText = "Подключение не включено. Проверьте порт и диагностику.";
        }
        catch (OperationCanceledException) { SurveyText = "Проверка остановлена"; }
        catch (Exception) { SurveyText = "Не удалось завершить проверку. Проверьте адрес теста и ядра."; }
        finally { _survey = null; SurveyBusy = false; }
    }
}
