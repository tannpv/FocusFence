namespace FocusFence.Core;

public sealed record TimeLimitEvaluation(IReadOnlyList<AppTarget> Blocked, IReadOnlyList<TimeLimitWarning> Warnings, IReadOnlyList<AppTarget> NewlyExhausted);

public sealed class TimeLimitTracker(AppState state, TimeProvider clock, IForegroundTracker foreground)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    private DateOnly lastPrunedDate;

    public void RecordActiveTime(int elapsedSeconds = 1)
    {
        EnsurePruned();
        var active = foreground.GetActiveExecutablePath();
        if (string.IsNullOrWhiteSpace(active)) return;
        var limit = state.TimeLimits.FirstOrDefault(l => l.Enabled && string.Equals(l.Path, active, StringComparison.OrdinalIgnoreCase));
        if (limit is null) return;
        var usage = GetOrCreateTodayUsage(limit.Path);
        usage.UsedSeconds += elapsedSeconds;
    }

    public TimeLimitEvaluation Evaluate()
    {
        EnsurePruned();
        var blocked = new List<AppTarget>();
        var warnings = new List<TimeLimitWarning>();
        var exhausted = new List<AppTarget>();
        foreach (var limit in state.TimeLimits.Where(l => l.Enabled))
        {
            var usage = GetOrCreateTodayUsage(limit.Path);
            var totalAllowed = (limit.DailyMinutes + usage.BonusMinutes) * 60;
            var remaining = Math.Max(0, totalAllowed - usage.UsedSeconds);
            ReconcileFlags(usage, remaining);
            if (remaining == 0)
            {
                blocked.Add(new(limit.Name, limit.Path));
                if (!usage.ExhaustedEmitted)
                {
                    exhausted.Add(new(limit.Name, limit.Path));
                    usage.ExhaustedEmitted = true;
                }
                continue;
            }
            var crossed = Defaults.LimitWarningMinutes.Where(m => remaining <= m * 60).Order().ToList();
            if (crossed.Count == 0) continue;
            var urgent = crossed[0];
            if (!usage.EmittedWarnings.Contains(urgent)) warnings.Add(new(new(limit.Name, limit.Path), urgent));
            foreach (var m in crossed)
                if (!usage.EmittedWarnings.Contains(m)) usage.EmittedWarnings.Add(m);
        }
        return new(blocked, warnings, exhausted);
    }

    public void GrantBonusMinutes(string path, int minutes)
    {
        var usage = GetOrCreateTodayUsage(path);
        usage.BonusMinutes += minutes;
        var limit = state.TimeLimits.FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));
        if (limit is null) return;
        var remaining = Math.Max(0, (limit.DailyMinutes + usage.BonusMinutes) * 60 - usage.UsedSeconds);
        ReconcileFlags(usage, remaining);
    }

    private static void ReconcileFlags(AppDailyUsage usage, int remaining)
    {
        usage.EmittedWarnings ??= [];
        usage.EmittedWarnings.RemoveAll(m => remaining > m * 60);
        if (remaining > 0) usage.ExhaustedEmitted = false;
    }

    public TimeLimitStatus? GetStatus(string path)
    {
        var limit = state.TimeLimits.FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));
        if (limit is null) return null;
        var usage = state.DailyUsages.FirstOrDefault(u => u.Date == Today && string.Equals(u.Path, path, StringComparison.OrdinalIgnoreCase));
        var used = usage?.UsedSeconds ?? 0;
        var bonus = usage?.BonusMinutes ?? 0;
        var total = (limit.DailyMinutes + bonus) * 60;
        var remaining = Math.Max(0, total - used);
        return new(limit, used, total, remaining, remaining == 0);
    }

    public void PruneOldUsages(int retentionDays = 14)
    {
        var cutoff = Today.AddDays(-retentionDays);
        state.DailyUsages.RemoveAll(u => u.Date < cutoff);
    }

    private AppDailyUsage GetOrCreateTodayUsage(string path)
    {
        EnsurePruned();
        var usage = state.DailyUsages.FirstOrDefault(u => u.Date == Today && string.Equals(u.Path, path, StringComparison.OrdinalIgnoreCase));
        if (usage is null)
        {
            usage = new() { Date = Today, Path = path };
            state.DailyUsages.Add(usage);
        }
        return usage;
    }

    private void EnsurePruned()
    {
        if (lastPrunedDate != Today) { PruneOldUsages(); lastPrunedDate = Today; }
    }
}
