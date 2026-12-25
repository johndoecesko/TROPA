namespace ServiceLib.ViewModels;

public partial class StatusBarViewModel
{
    [Reactive] public partial string SurveyText { get; set; } = "Проверка отправит запрос через каждый подходящий сервер.";
    [Reactive] public partial bool SurveyBusy { get; set; }
    [Reactive] public partial string Ranking { get; set; } = "";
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

    public async Task SurveyAsync(ProfilesViewModel profiles, bool speed = false)
    {
        if (SurveyBusy || EnableAether) return;
        SurveyBusy = true;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(speed ? 15 : 3));
        _survey = limit;
        try
        {
            var active = await ConfigDbQuery.GetProfileItem(_config.IndexId);
            var peers = active == null ? [] : await SurveyPeers(active);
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
            if (_config.IndexId == active!.IndexId) await PickMeasuredServer(profiles, false);
        }
        catch (OperationCanceledException) { SurveyText = "Проверка остановлена"; }
        catch (Exception) { SurveyText = "Не удалось завершить проверку. Проверьте адрес теста и ядра."; }
        finally { _survey = null; SurveyBusy = false; }
    }
}
