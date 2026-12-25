namespace ServiceLib.Manager;

public enum RecoveryStep { Wait, Restart, Switch }

/// <summary>Bounded measurements and session-local cooldowns.</summary>
public sealed class RecoveryPolicy
{
    private readonly Dictionary<string, DateTimeOffset> _excluded = [];
    private readonly Dictionary<string, Queue<int>> _samples = [];
    private DateTimeOffset _lastRestart;
    private DateTimeOffset _lastSwitch;
    public int Profile { get; set; }
    public int Failures { get; private set; }

    public void Reset() => Failures = 0;

    public RecoveryStep Observe(string id, int delay, DateTimeOffset now, bool auto)
    {
        Record(id, delay);
        if (delay > 0)
        {
            Reset();
            _excluded.Remove(id);
            return RecoveryStep.Wait;
        }
        Failures++;
        if (auto && Failures >= 3 && now - _lastSwitch >= TimeSpan.FromSeconds(30))
        {
            _lastSwitch = now;
            _excluded[id] = now.AddMinutes(2);
            return RecoveryStep.Switch;
        }
        if (Failures >= 2 && now - _lastRestart >= TimeSpan.FromMinutes(1))
        {
            _lastRestart = now;
            return RecoveryStep.Restart;
        }
        return RecoveryStep.Wait;
    }

    public string? Select(ProfileItem active, IEnumerable<ProfileItem> profiles,
        IEnumerable<ProfileExItem> results, DateTimeOffset now, bool cross = false)
    {
        if (string.IsNullOrWhiteSpace(active.Subid) || active.IsComplex() ||
            active.Remarks == AetherManager.ProfileRemarks) return null;
        var eligible = profiles.Where(p => p.IndexId != active.IndexId && (p.Subid == active.Subid || (cross && p.IsSub && !string.IsNullOrEmpty(p.Subid))) &&
            !p.IsComplex() && p.Remarks != AetherManager.ProfileRemarks &&
            _excluded.GetValueOrDefault(p.IndexId) <= now).Select(p => p.IndexId).ToHashSet();
        return results.Where(r => r.Delay > 0 && eligible.Contains(r.IndexId))
            .OrderByDescending(Score).ThenBy(r => r.IndexId, StringComparer.Ordinal)
            .Select(r => r.IndexId).FirstOrDefault();
    }

    internal string? BestVerified(IEnumerable<ProfileExItem> rows, IReadOnlyDictionary<string, int> verified,
        DateTimeOffset now, string? preferred)
    {
        return rows.Where(r => verified.TryGetValue(r.IndexId, out var ms) && ms > 0 &&
                r.Delay > 0 && _excluded.GetValueOrDefault(r.IndexId) <= now)
            .OrderByDescending(r => Score(r) + (r.IndexId == preferred ? .03 : 0))
            .ThenBy(r => r.IndexId, StringComparer.Ordinal).Select(r => r.IndexId).FirstOrDefault();
    }

    internal void Record(string id, int delay)
    {
        if (!_samples.TryGetValue(id, out var history)) _samples[id] = history = new();
        history.Enqueue(delay);
        if (history.Count > 20) history.Dequeue();
    }

    internal string Snapshot(string id) => _samples.TryGetValue(id, out var q) ? string.Join(",", q) : "";

    internal void Restore(IEnumerable<ProfileExItem> rows, DateTimeOffset now)
    {
        foreach (var row in rows)
        {
            var age = now.ToUnixTimeSeconds() - row.ProbeTime;
            if (age is < 0 or > 86400 || row.RecentProbes is not { Length: > 0 and < 256 }) continue;
            foreach (var part in row.RecentProbes.Split(',').TakeLast(20))
                if (int.TryParse(part, out var ms) && ms is >= -1 and <= 600000) Record(row.IndexId, ms);
        }
    }

    internal string Ranking(IEnumerable<ProfileItem> peers, IEnumerable<ProfileExItem> results)
    {
        var map = peers.ToDictionary(p => p.IndexId);
        return string.Join(Environment.NewLine, results.Where(r => r.Delay > 0 && map.ContainsKey(r.IndexId))
            .OrderByDescending(Score).ThenBy(r => r.IndexId, StringComparer.Ordinal).Take(5)
            .Select(r => $"{Score(r) * 100:F0}/100 · {r.Delay} мс · {map[r.IndexId].Remarks} · {History(r.IndexId)}"));
    }

    public string History(string id)
    {
        if (!_samples.TryGetValue(id, out var samples)) return "Ожидаем замеры";
        var bars = string.Concat(samples.Select(ms => ms switch
        {
            <= 0 => "×", < 50 => "▁", < 100 => "▂", < 150 => "▃",
            < 200 => "▄", < 300 => "▅", < 500 => "▆", < 750 => "▇", _ => "█"
        }));
        var good = samples.Where(ms => ms > 0).ToArray();
        var average = good.Length == 0 ? "нет ответа" : $"{good.Average():F0} мс";
        return $"{bars}   ·   среднее {average}   ·   успешно {good.Length}/{samples.Count}";
    }

    private double Score(ProfileExItem result)
    {
        var samples = _samples.GetValueOrDefault(result.IndexId);
        var good = samples?.Where(x => x > 0).ToArray() ?? [];
        var reliability = samples == null ? 0.8 : (good.Length + 4d) / (samples.Count + 5);
        var latency = good.Length > 0 ? good.Average() : result.Delay;
        var jitter = good.Length > 1 ? good.Zip(good.Skip(1), (a,b) => Math.Abs(a-b)).Average() : 0;
        var speed = Math.Max(0, (double)result.Speed);
        var fast = speed / (speed + 10);
        var quick = 1 / (1 + latency / 150);
        var stable = 1 / (1 + jitter / 50);
        return Profile switch
        {
            1 => .5 * fast + .3 * reliability + .2 * quick,
            2 or 4 => .65 * reliability + .25 * stable + .1 * quick,
            3 => .4 * quick + .35 * stable + .25 * reliability,
            _ => .45 * reliability + .30 * quick + .15 * fast + .10 * stable
        };
    }
}
