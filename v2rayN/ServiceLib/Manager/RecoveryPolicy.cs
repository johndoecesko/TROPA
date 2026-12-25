namespace ServiceLib.Manager;

public enum RecoveryStep { Wait, Restart, Switch }

/// <summary>Session-local observations. Never cross subscription boundaries.</summary>
public sealed class RecoveryPolicy
{
    private readonly Dictionary<string, DateTimeOffset> _excluded = [];
    private readonly Dictionary<string, Queue<int>> _samples = [];
    private DateTimeOffset _lastRestart;
    private DateTimeOffset _lastSwitch;
    public int Failures { get; private set; }

    public void Reset() => Failures = 0;

    public RecoveryStep Observe(string id, int delay, DateTimeOffset now, bool auto)
    {
        if (!_samples.TryGetValue(id, out var history)) _samples[id] = history = new();
        history.Enqueue(delay);
        if (history.Count > 20) history.Dequeue();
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
        IEnumerable<ProfileExItem> results, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(active.Subid) || active.IsComplex() ||
            active.Remarks == AetherManager.ProfileRemarks) return null;
        var eligible = profiles.Where(p => p.IndexId != active.IndexId && p.Subid == active.Subid &&
            !p.IsComplex() && p.Remarks != AetherManager.ProfileRemarks &&
            _excluded.GetValueOrDefault(p.IndexId) <= now).Select(p => p.IndexId).ToHashSet();
        return results.Where(r => r.Delay > 0 && eligible.Contains(r.IndexId))
            .OrderByDescending(Score).ThenBy(r => r.IndexId, StringComparer.Ordinal)
            .Select(r => r.IndexId).FirstOrDefault();
    }

    private double Score(ProfileExItem result)
    {
        var samples = _samples.GetValueOrDefault(result.IndexId);
        var good = samples?.Where(x => x > 0).ToArray() ?? [];
        var reliability = samples == null ? 0.8 : (good.Length + 4d) / (samples.Count + 5);
        var latency = good.Length > 0 ? good.Average() : result.Delay;
        var jitter = good.Length > 1 ? good.Zip(good.Skip(1), (a,b) => Math.Abs(a-b)).Average() : 0;
        var speed = Math.Max(0, (double)result.Speed);
        return 0.45 * reliability + 0.30 / (1 + latency / 150) +
            0.15 * speed / (speed + 10) + 0.10 / (1 + jitter / 50);
    }
}
