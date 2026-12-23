using Claudexor.Client;

namespace Claudexor.Windows.Presentation;

public sealed record UsageRow(string Label, string Value, double? Percent, string Detail);

internal static class SubscriptionUsage
{
    public static IEnumerable<UsageRow> Sidebar(QuotaResponse? quota, IEnumerable<AccountEntry> accounts)
    {
        var profiles = accounts.Select(a => a.Profile).Where(p => p.Enabled && p.CredentialKind == "config_dir_login").ToArray();
        foreach (var profile in profiles)
        {
            var name = char.ToUpperInvariant(profile.HarnessId[0]) + profile.HarnessId[1..];
            if (profiles.Count(p => p.HarnessId == profile.HarnessId) > 1) name += " · " + profile.DisplayName;
            var windows = ForAccount(quota, profile)
                .OrderByDescending(s => s.Freshness == "fresh").ThenByDescending(s => s.ObservedAt)
                .SelectMany(s => s.Constraints.Where(w => w.UsedRatio.HasValue).Select(w => (s, w)))
                .DistinctBy(pair => pair.w.Id).ToArray();
            if (windows.Length == 0)
                yield return new(name, "Usage unknown", null, "Open Accounts and recheck subscription usage.");
            foreach (var (snapshot, window) in windows)
            {
                var label = window.Label ?? window.Id;
                if (label.StartsWith(profile.HarnessId + " ", StringComparison.OrdinalIgnoreCase))
                    label = label[(profile.HarnessId.Length + 1)..];
                var stale = snapshot.Freshness == "fresh" ? "" : "Last known · ";
                var percent = window.UsedRatio!.Value * 100;
                yield return new($"{name} · {label}", $"{stale}{percent:0}% used", percent,
                    $"{profile.DisplayName} · {snapshot.ObservedAt.ToLocalTime():MMM d, HH:mm}\n{WindowText(window)}");
            }
        }
    }

    public static IEnumerable<QuotaSnapshot> ForAccount(QuotaResponse? response, AccountProfile profile) =>
        (response?.Snapshots ?? []).Where(s => s.Subject.Harness == profile.HarnessId &&
            s.Subject.SubjectId == profile.ProfileId && s.Subject.CredentialRoute == "vendor_native");

    public static string WindowText(QuotaWindow window)
    {
        var usage = window.UsedRatio is { } ratio ? $"{ratio:P0} used · {1 - ratio:P0} remaining" : "Usage unknown";
        var reset = window.ResetsAt is { } time ? $" · resets {time.ToLocalTime():MMM d, HH:mm}" : " · reset time unknown";
        var cooldown = window.CooldownUntil is { } until && until > DateTimeOffset.UtcNow ? $" · cooldown until {until.ToLocalTime():MMM d, HH:mm}" : "";
        var scope = (window.AppliesToModels ?? []).Concat((window.AppliesToModelPrefixes ?? []).Select(p => p + " family")).ToArray();
        return window.Label + (scope.Length > 0 ? " (" + string.Join(", ", scope) + ")" : "") + ": " + usage + reset + cooldown;
    }
}
