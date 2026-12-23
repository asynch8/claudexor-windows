using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Claudexor.Client;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public sealed partial class AccountsWindow
{
    private async Task RefreshQuotaAsync(bool fresh)
    {
        try { quota = await client.ReadQuotaAsync(fresh, lifetime.Token); quotaError = ""; }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException)
        {
            lifetime.Token.ThrowIfCancellationRequested();
            quota = null; quotaError = "Subscription usage unavailable. Recheck to retry.";
        }
    }

    private void AddSubscriptionUsage(StackPanel row, AccountProfile profile)
    {
        if (profile.CredentialKind != "config_dir_login") return;
        var snapshots = SubscriptionUsage.ForAccount(quota, profile).ToArray();
        row.Children.Add(Ui.Label("Subscription usage", 12, true));
        if (snapshots.Length == 0)
            row.Children.Add(Ui.Caption(quotaError.Length > 0 ? quotaError : "Quota unknown for this account."));
        foreach (var snapshot in snapshots)
        {
            var freshness = snapshot.Freshness == "fresh" ? "Updated" : "Last known · " + snapshot.Freshness;
            row.Children.Add(Ui.Caption($"{snapshot.Subject.PlanLabel ?? "Subscription"} · {freshness} {snapshot.ObservedAt.ToLocalTime():MMM d, HH:mm}"));
            if (snapshot.Constraints.Length == 0) row.Children.Add(Ui.Caption("No quota windows reported."));
            foreach (var window in snapshot.Constraints)
            {
                row.Children.Add(Ui.Caption(SubscriptionUsage.WindowText(window)));
                if (window.UsedRatio is { } used)
                {
                    var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = used * 100, Height = 4, Margin = new Thickness(0, 0, 0, 10), ToolTip = SubscriptionUsage.WindowText(window) };
                    bar.SetResourceReference(ForegroundProperty, "Accent"); row.Children.Add(bar);
                }
            }
        }
        foreach (var absence in (quota?.Absences ?? []).Where(a => a.Subject?.Harness == profile.HarnessId && a.Subject.SubjectId == profile.ProfileId && a.Subject.CredentialRoute == "vendor_native"))
            row.Children.Add(Ui.Caption("Quota update: " + (absence.Detail ?? absence.Reason.Replace('_', ' '))));
        foreach (var skipped in (quota?.RefreshSkipped ?? []).Where(s => s.Subject is { } subject
            ? subject.Harness == profile.HarnessId && subject.SubjectId == profile.ProfileId
            : s.Vendor == profile.HarnessId))
            row.Children.Add(Ui.Caption($"Refresh paused until {skipped.NotBefore.ToLocalTime():MMM d, HH:mm}; showing last-known usage."));
    }
}
