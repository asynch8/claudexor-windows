using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Claudexor.Client;

namespace Claudexor.Windows;

/// <summary>Daemon-owned login flow from AccountsPopover and GatewayClient+Setup.</summary>
public sealed partial class AccountsWindow : Window
{
    private readonly GatewayClient client;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly StackPanel accounts = new(), jobs = new();
    private readonly TextBlock status = Ui.Caption("Loading accounts…"), loginStatus = Ui.Caption("");
    private readonly TextBox name = new() { ToolTip = "Account name", MinWidth = 150 }, id = new() { ToolTip = "Unique account ID", MinWidth = 150 };
    private readonly ComboBox harness = Ui.Choice(["Codex", "Claude", "Cursor", "Antigravity"], "Codex");
    private readonly Button add = new() { Content = "Add & log in" }, refresh = new() { Content = "Refresh accounts" };
    private readonly StackPanel disclosure = new();
    private readonly PasswordBox input = new();
    private readonly Button submit = new() { Content = "Submit one-time code" }, open = new() { Content = "Open sign-in page" }, cancel = new() { Content = "Cancel login" }, extend = new() { Content = "Extend login wait" }, reconcile = new() { Content = "Reconcile login" };
    private LoginJob? current;
    private string? verificationUrl;
    private bool inputSubmitted;
    private AccountEntry[] knownAccounts = [];
    private readonly Action<AccountEntry[]> updated;
    private readonly string? family;
    private HarnessSnapshot? readiness;
    private LoginJob[] knownJobs = [];
    private bool accountsLoaded;
    private QuotaResponse? quota;
    internal QuotaResponse? CurrentQuota => quota;
    private string quotaError = "";
    private readonly TextBlock prerequisites = Ui.Caption("Checking installation and login support…");

    public AccountsWindow(GatewayClient client, Action<AccountEntry[]> updated, string? family = null)
    {
        this.client = client; this.updated = updated; this.family = family;
        Title = "Claudexor · Accounts"; Width = 620; Height = 760; MinWidth = 480; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Base"); SetResourceReference(ForegroundProperty, "Foreground");
        BuildAuthSheet();
        add.IsEnabled = false;
        harness.SelectionChanged += (_, _) => UpdatePrerequisites();
        SetDisclosure(null); cancel.IsEnabled = extend.IsEnabled = reconcile.IsEnabled = false;
        refresh.Click += async (_, _) => await OperateAsync(async () => { await RefreshAsync(true); inputSubmitted = false; await SnapshotAsync(); });
        add.Click += async (_, _) => await OperateAsync(async () =>
        {
            var family = harness.SelectedItem?.ToString() switch { "Claude" => "claude", "Cursor" => "cursor", "Antigravity" => "agy", _ => "codex" };
            await client.RequireLoginReadinessAsync(family, lifetime.Token);
            var activeJobs = await client.ReadLoginJobsAsync(lifetime.Token);
            if (activeJobs.Jobs.Any(j => j.Harness == family && (j.Active || j.BlocksReplacement)))
                throw new GatewayException("A login already needs attention for this harness. Resume it before adding another account.");
            var accountId = id.Text.Trim();
            if (accountId.Length == 0)
            {
                var slug = new string(name.Text.ToLowerInvariant().Replace(' ', '-').Replace('.', '-').Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_').ToArray()).TrimStart('-', '_');
                if (slug.Length == 0) slug = "acct";
                slug = slug[..Math.Min(50, slug.Length)]; accountId = slug;
                for (var suffix = 2; knownAccounts.Any(a => a.Profile.ProfileId == accountId); suffix++) accountId = slug + "-" + suffix;
            }
            var profile = await client.CreateAccountAsync(family, accountId, name.Text.Trim(), lifetime.Token);
            id.Clear(); name.Clear();
            await RefreshAsync(); await LoginAsync(profile.Profile);
        });
        open.Click += (_, _) =>
        {
            if (!Uri.TryCreate(verificationUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { status.Text = "Could not open your browser. Copy the sign-in URL shown above."; }
        };
        submit.Click += async (_, _) => await OperateAsync(async () =>
        {
            if (current is not { AwaitingUser: true } job || inputSubmitted || string.IsNullOrWhiteSpace(input.Password)) return;
            var value = input.Password; input.Clear(); inputSubmitted = true; submit.IsEnabled = false;
            try { current = await client.SubmitLoginInputAsync(job.JobId, value, lifetime.Token); }
            finally { value = ""; }
            await SnapshotAsync(); await RefreshAsync();
        });
        foreach (var (button, action) in new[] { (cancel, "cancel"), (extend, "extend"), (reconcile, "reconcile") })
            button.Click += async (_, _) => await OperateAsync(async () => { if (current is { } job) { current = await client.LoginActionAsync(job.JobId, action, lifetime.Token); await SnapshotAsync(); await RefreshAsync(); } });
        Loaded += async (_, _) => { await OperateAsync(LoadAccountsAsync); await PollAsync(); };
        Closed += (_, _) => { lifetime.Cancel(); secret.Clear(); input.Clear(); verificationUrl = null; };
    }

    private async Task OperateAsync(Func<Task> action)
    {
        if (!await operations.WaitAsync(0)) return;
        add.IsEnabled = signIn.IsEnabled = storeKey.IsEnabled = refresh.IsEnabled = accounts.IsEnabled = jobs.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        { SetDisclosure(null); status.Text = ex is GatewayException ? ex.Message : "Could not confirm the account operation. Refresh before retrying; a login or registration may already have started."; }
        finally { operations.Release(); if (!lifetime.IsCancellationRequested) { refresh.IsEnabled = accounts.IsEnabled = jobs.IsEnabled = true; UpdatePrerequisites(); } }
    }

    // Even GET /v2/harnesses can spawn CLI processes on a daemon cache miss.
    // Opening the sheet only needs the sidebar's profiles, cached quota and login jobs.
    private Task LoadAccountsAsync() => RefreshAsync(false, opening: true);
    private Task RefreshAsync() => RefreshAsync(false);

    private async Task RefreshAsync(bool freshQuota, bool opening = false)
    {
        accountsLoaded = false; readiness = null; UpdatePrerequisites();
        readiness = opening ? client.LastHarnesses : await client.ReadHarnessesAsync(true, lifetime.Token);
        UpdatePrerequisites(); RenderReadiness();
        await RefreshQuotaAsync(freshQuota);
        var response = opening && client.LastAccounts is { } cached ? cached : await client.ReadAccountsAsync(lifetime.Token);
        knownAccounts = response.Profiles; updated(response.Profiles); accounts.Children.Clear();
        var visible = response.Profiles.Where(a => family is null || a.Profile.HarnessId == family).ToArray();
        status.Text = visible.Length == 0 ? "No accounts yet — sign in, or add one below." : "";
        signIn.Visibility = visible.Length == 0 && family is "codex" or "claude" or "cursor" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var entry in response.Profiles.Where(a => family is null || a.Profile.HarnessId == family))
        {
            var profile = entry.Profile;
            var row = new StackPanel(); row.Children.Add(Ui.Label(profile.DisplayName + " · " + profile.HarnessId, 14, true));
            row.Children.Add(Ui.Caption($"{entry.Status.Availability} · {entry.Status.Verification} ({entry.Status.VerificationSource ?? "local_store"})"));
            if (!string.IsNullOrEmpty(entry.Status.Detail))
            {
                var detail = Ui.Caption(entry.Status.Detail.Replace('\n', ' ').Replace('\r', ' ')); detail.TextWrapping = TextWrapping.NoWrap; detail.TextTrimming = TextTrimming.CharacterEllipsis; detail.ToolTip = entry.Status.Detail; row.Children.Add(detail);
                if (entry.Status.Detail.Contains("/mnt/c/") && entry.Status.Detail.Contains("@openai/codex-linux"))
                    row.Children.Add(Ui.Caption("Codex is loading a Windows npm installation from Linux. Install Codex inside the daemon's Linux environment and restart that daemon with the Linux executable on PATH."));
                else if (profile.HarnessId == "codex" && entry.Status.Detail.Contains("spawn codex ENOENT"))
                    row.Children.Add(Ui.Caption("The daemon cannot launch Codex. On Windows, set CLAUDEXOR_CODEX_BIN to a native codex.exe and restart the daemon. This repository includes scripts/start-windows-daemon.ps1 -Restart."));
            }
            if (entry.Identity is { } identity) row.Children.Add(Ui.Caption(string.Join(" · ", new[] { identity.Email, identity.Plan }.Where(s => !string.IsNullOrEmpty(s)))));
            AddSubscriptionUsage(row, profile);
            var enabled = new CheckBox { Content = "Enabled for routing", IsChecked = profile.Enabled };
            enabled.Click += async (_, _) => await OperateAsync(async () => { enabled.IsChecked = profile.Enabled; await client.SetAccountEnabledAsync(profile, !profile.Enabled, lifetime.Token); await RefreshAsync(); });
            var login = new Button { Content = "Log in / Manage", HorizontalAlignment = HorizontalAlignment.Left };
            login.IsEnabled = profile.CredentialKind == "config_dir_login" && (readiness is null || readiness.Harnesses.Any(h => h.Id == profile.HarnessId && h.CanStartLogin));
            login.Click += async (_, _) => await OperateAsync(() => LoginAsync(profile));
            row.Children.Add(enabled); row.Children.Add(login); accounts.Children.Add(Ui.Card(row));
        }
        var existing = await client.ReadLoginJobsAsync(lifetime.Token);
        knownJobs = existing.Jobs;
        jobs.Children.Clear();
        foreach (var job in existing.Jobs.Where(j => (family is null || j.Harness == family) && (j.Active || j.BlocksReplacement)))
        {
            var resume = new Button { Content = $"Resume {job.Harness} · {job.ProfileId ?? "default"} · {job.State}" };
            resume.Click += async (_, _) => await OperateAsync(async () => { current = job; inputSubmitted = false; input.Clear(); await SnapshotAsync(); });
            jobs.Children.Add(resume);
        }
        accountsLoaded = true; UpdatePrerequisites();
    }

    private async Task LoginAsync(AccountProfile profile)
    {
        var existing = await client.ReadLoginJobsAsync(lifetime.Token);
        current = existing.Jobs.FirstOrDefault(j => j.Harness == profile.HarnessId && j.ProfileId == profile.ProfileId && (j.Active || j.BlocksReplacement));
        if (current is null) { await client.RequireLoginReadinessAsync(profile.HarnessId, lifetime.Token); current = await client.StartLoginAsync(profile, lifetime.Token); }
        inputSubmitted = false; input.Clear(); await SnapshotAsync();
    }

    private void UpdatePrerequisites()
    {
        var selected = harness.SelectedItem?.ToString() switch { "Claude" => "claude", "Cursor" => "cursor", "Antigravity" => "agy", _ => "codex" };
        var check = readiness?.Harnesses.FirstOrDefault(h => h.Id == selected);
        prerequisites.Text = check?.LoginExplanation ?? "Select Recheck to verify installation and login support before adding an account.";
        var pending = knownJobs.Any(j => j.Harness == selected && (j.Active || j.BlocksReplacement)) || current?.Active == true || current?.BlocksReplacement == true;
        var canLogin = accountsLoaded && check?.CanStartLogin == true && operations.CurrentCount > 0 && !pending;
        add.IsEnabled = signIn.IsEnabled = canLogin;
        add.ToolTip = signIn.ToolTip = pending ? "Resume the existing login before starting another." : check?.LoginExplanation;
        prerequisites.Visibility = check?.CanStartLogin == true ? Visibility.Collapsed : Visibility.Visible;
        storeKey.IsEnabled = operations.CurrentCount > 0 && !string.IsNullOrWhiteSpace(secret.Password);
    }

    private async Task SnapshotAsync()
    {
        if (current is null) return;
        loginPanel.Visibility = Visibility.Visible;
        var snapshot = await client.ReadLoginSnapshotAsync(current.JobId, lifetime.Token);
        var wasActive = current.Active; current = snapshot.Job;
        loginStatus.Text = $"{current.Harness} · {current.ProfileId ?? "default"}\n{current.State} · {current.Phase}\n{current.Message}";
        if (current.DeadlineAt is { } deadline) loginStatus.Text += "\nDeadline: " + deadline;
        SetDisclosure(snapshot.DeviceCode);
        cancel.IsEnabled = current.Active && current.Phase != "cancelling";
        extend.IsEnabled = current.CanExtend;
        reconcile.IsEnabled = current.Outcome?.Reason == "termination_unconfirmed" || current.State == "interrupted_unknown";
        if (wasActive && !current.Active) await RefreshAsync();
    }

    private void SetDisclosure(LoginDisclosure? code)
    {
        disclosure.Children.Clear(); verificationUrl = code?.VerificationUrl;
        open.Visibility = code is not null ? Visibility.Visible : Visibility.Collapsed;
        open.IsEnabled = Uri.TryCreate(verificationUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https" && string.IsNullOrEmpty(uri.UserInfo);
        if (code is not null)
        {
            disclosure.Children.Add(new TextBox { Text = code.VerificationUrl, IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(code.UserCode)) disclosure.Children.Add(new TextBox { Text = code.UserCode, IsReadOnly = true, FontSize = 20 });
        }
        var acceptsInput = code?.Flow == "oauth_url_input" && current?.AwaitingUser == true;
        input.Visibility = submit.Visibility = acceptsInput ? Visibility.Visible : Visibility.Collapsed;
        submit.IsEnabled = acceptsInput && !inputSubmitted;
        if (!acceptsInput) input.Clear();
    }

    private async Task PollAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                await Task.Delay(2000, lifetime.Token);
                if (current?.Active == true) await OperateAsync(SnapshotAsync);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }
}
