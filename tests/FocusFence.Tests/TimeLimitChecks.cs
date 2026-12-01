using FocusFence.Core;

internal static class TimeLimitChecks
{
    public static void Run(Action<bool, string> check)
    {
        var clock = new TestClock(new(2026, 11, 23, 10, 0, 0, TimeSpan.Zero));
        var foreground = new TestForeground();
        var state = new AppState
        {
            TimeLimits =
            [
                new(@"C:\Games\roblox.exe", "Roblox", 60, true),
                new(@"C:\Games\minecraft.exe", "Minecraft", 30, false)
            ]
        };

        var tracker = new TimeLimitTracker(state, clock, foreground);

        // 1. Initial state has zero usage
        var robloxStatus = tracker.GetStatus(@"C:\Games\roblox.exe")!;
        check(robloxStatus.UsedSeconds == 0 && robloxStatus.RemainingSeconds == 3600 && !robloxStatus.IsExhausted, "Initial app usage is zero with full daily limit remaining");

        // 2. Active foreground tracking
        foreground.ActivePath = @"C:\Games\roblox.exe";
        tracker.RecordActiveTime(10);
        robloxStatus = tracker.GetStatus(@"C:\Games\roblox.exe")!;
        check(robloxStatus.UsedSeconds == 10 && robloxStatus.RemainingSeconds == 3590, "Active foreground app accumulates elapsed seconds");

        // 3. Different app in foreground does not accumulate
        foreground.ActivePath = @"C:\Windows\explorer.exe";
        tracker.RecordActiveTime(20);
        robloxStatus = tracker.GetStatus(@"C:\Games\roblox.exe")!;
        check(robloxStatus.UsedSeconds == 10, "Non-monitored foreground app does not accumulate time");

        // 4. Disabled limit does not accumulate
        foreground.ActivePath = @"C:\Games\minecraft.exe";
        tracker.RecordActiveTime(15);
        var mcStatus = tracker.GetStatus(@"C:\Games\minecraft.exe");
        check(mcStatus is null || mcStatus.UsedSeconds == 0, "Disabled limit app does not accumulate time");

        // 5. Multi-stage warnings at 10, 5, and 2 minutes remaining
        foreground.ActivePath = @"C:\Games\roblox.exe";
        foreach (var (stepSeconds, expectedMinutes) in new[] { (3000 - 10, 10), (300, 5), (180, 2) })
        {
            tracker.RecordActiveTime(stepSeconds);
            var eval = tracker.Evaluate();
            check(eval.Warnings.Any(w => w.Target.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase) && w.RemainingMinutes == expectedMinutes), $"Warning emitted at {expectedMinutes} minutes remaining");
            check(!eval.Blocked.Any(b => b.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), $"App is not yet blocked at {expectedMinutes} minutes remaining");
            check(tracker.Evaluate().Warnings.Count == 0, $"{expectedMinutes}m warning is not re-emitted on subsequent evaluation");
        }

        // 6. Expiry blocks the app
        tracker.RecordActiveTime(120); // reaches 3600s
        var evalBlocked = tracker.Evaluate();
        check(evalBlocked.Blocked.Any(b => b.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), "App is blocked once daily limit is exhausted");
        check(evalBlocked.NewlyExhausted.Any(e => e.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), "Newly exhausted notification emitted on exhaustion");
        var evalBlockedAgain = tracker.Evaluate();
        check(!evalBlockedAgain.NewlyExhausted.Any(e => e.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), "Exhausted notification is not re-emitted on subsequent evaluation");
        check(tracker.GetStatus(@"C:\Games\roblox.exe")!.IsExhausted, "App status reports exhausted");

        // 7. Parent bonus minutes unblocks the app and re-arms warnings
        tracker.GrantBonusMinutes(@"C:\Games\roblox.exe", 15);
        var evalBonus = tracker.Evaluate();
        check(!evalBonus.Blocked.Any(b => b.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), "Granting bonus minutes unblocks the app");
        check(tracker.GetStatus(@"C:\Games\roblox.exe")!.RemainingSeconds == 900, "Bonus minutes added to remaining time");
        tracker.RecordActiveTime(300); // drops to 600s remaining (10m)
        check(tracker.Evaluate().Warnings.Any(w => w.RemainingMinutes == 10), "10m warning re-arms after granting bonus minutes");

        // 7b. Short daily allowance (5m) starts with 5m warning rather than 10m
        var shortState = new AppState { TimeLimits = [new(@"C:\Games\short.exe", "Short", 5, true)] };
        var shortTracker = new TimeLimitTracker(shortState, clock, foreground);
        var shortEval = shortTracker.Evaluate();
        check(shortEval.Warnings.SingleOrDefault()?.RemainingMinutes == 5 && shortEval.Warnings.Count == 1, "Short 5m allowance emits 5m warning without false 10m warning");

        // 8. Midnight rollover resets usage for the new calendar day
        clock.Advance(TimeSpan.FromDays(1)); // Next day
        var nextDayStatus = tracker.GetStatus(@"C:\Games\roblox.exe")!;
        check(nextDayStatus.UsedSeconds == 0 && nextDayStatus.RemainingSeconds == 3600 && !nextDayStatus.IsExhausted, "Midnight rollover resets daily usage to full allowance");

        // 9. Old usage records are automatically pruned on calendar day rollover
        clock.Advance(TimeSpan.FromDays(20));
        tracker.Evaluate();
        check(state.DailyUsages.All(u => u.Date >= DateOnly.FromDateTime(clock.GetUtcNow().DateTime).AddDays(-14)), "Usage history older than 14 days is automatically pruned on rollover");

        // 10. Disabling a limit excludes it from blocking even if previously exhausted
        var robloxLimit = state.TimeLimits.First(l => l.Path == @"C:\Games\roblox.exe");
        state.TimeLimits[state.TimeLimits.IndexOf(robloxLimit)] = robloxLimit with { Enabled = false };
        var evalDisabled = tracker.Evaluate();
        check(!evalDisabled.Blocked.Any(b => b.Path.Equals(@"C:\Games\roblox.exe", StringComparison.OrdinalIgnoreCase)), "Disabled limit excludes app from blocked list");
    }

    private sealed class TestForeground : IForegroundTracker
    {
        public string? ActivePath { get; set; }
        public string? GetActiveExecutablePath() => ActivePath;
    }

    private sealed class TestClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset current = initial;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan duration) => current += duration;
    }
}
