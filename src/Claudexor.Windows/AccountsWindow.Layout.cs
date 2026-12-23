using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Claudexor.Client;

namespace Claudexor.Windows;

public sealed partial class AccountsWindow
{
    private readonly StackPanel readinessPanel = new(), loginPanel = new();
    private readonly Button signIn = new() { Content = "Sign in", Visibility = Visibility.Collapsed };
    private readonly PasswordBox secret = new();
    private readonly Button storeKey = new() { Content = "Store Key", IsEnabled = false };
    private string? SecretSlot => family switch { "claude" => "anthropic", "codex" => "openai", "cursor" => "cursor", _ => null };

    // Mirrors AuthSheetHeader, AuthSheetReadinessPanel and AuthSheetAccountsPanel.
    private void BuildAuthSheet()
    {
        var label = family switch { "claude" => "Claude", "codex" => "Codex", "cursor" => "Cursor", "agy" => "Antigravity", _ => "Accounts" };
        Width = 640; Height = 800;
        var panel = new StackPanel { Margin = new Thickness(24) };
        var root = new Border { Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        root.SetResourceReference(Border.BackgroundProperty, "Chrome"); Content = root;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var done = new Button { Content = "Done", VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(14, 5, 14, 5) };
        done.SetResourceReference(BackgroundProperty, "RaisedHi"); done.Click += (_, _) => Close();
        DockPanel.SetDock(done, Dock.Right); header.Children.Add(done);
        if (family is not null)
        {
            Title = label + " Auth"; harness.SelectedItem = label; harness.IsEnabled = false;
            var mark = new Controls.HarnessMark { Family = family, Width = 28, Height = 28, Margin = new Thickness(0, 3, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(mark, Dock.Left); header.Children.Add(mark);
        }
        var titles = new StackPanel(); titles.Children.Add(Ui.Label(Title = family is null ? "Accounts" : label + " Auth", 21, true));
        titles.Children.Add(Ui.Caption("Native session first; API-key fallback only through the local secret store.")); header.Children.Add(titles); panel.Children.Add(header);
        if (family is not null) panel.Children.Add(AuthCard("⚠  Readiness", readinessPanel));
        var accountBody = new StackPanel();
        var accountHeader = new DockPanel(); refresh.Content = "↻  Recheck"; DockPanel.SetDock(refresh, Dock.Right); accountHeader.Children.Add(refresh); accountHeader.Children.Add(Ui.Label("♧  Accounts", 15, true));
        accountBody.Children.Add(accountHeader); accountBody.Children.Add(status); accountBody.Children.Add(accounts);
        AccentButton(signIn); accountBody.Children.Add(signIn);
        accountBody.Children.Add(jobs); accountBody.Children.Add(Ui.Rule()); accountBody.Children.Add(Ui.Label("Add another account", 14, true));
        if (family is null) { accountBody.Children.Add(Ui.Row("Harness", harness)); accountBody.Children.Add(Ui.Row("Account ID", id)); }
        name.ToolTip = "name (optional, e.g. Work)";
        name.Height = 30; name.Padding = new Thickness(8, 4, 8, 4); name.SetResourceReference(BackgroundProperty, "Chrome");
        var nameGrid = new Grid(); nameGrid.Children.Add(name);
        var placeholder = Ui.Caption("name (optional, e.g. Work)"); placeholder.Margin = new Thickness(10, 8, 0, 0); placeholder.IsHitTestVisible = false; nameGrid.Children.Add(placeholder);
        name.TextChanged += (_, _) => placeholder.Visibility = name.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        accountBody.Children.Add(nameGrid);
        AccentButton(add); add.HorizontalAlignment = HorizontalAlignment.Right;
        var addRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(add, Dock.Right); addRow.Children.Add(add);
        addRow.Children.Add(Ui.Caption($"A second {label} subscription — one click opens the official CLI login.")); accountBody.Children.Add(addRow); accountBody.Children.Add(prerequisites);
        panel.Children.Add(SheetCard(accountBody));
        loginPanel.Children.Add(Ui.Label("Login", 15, true)); loginPanel.Children.Add(loginStatus); loginPanel.Children.Add(disclosure);
        loginPanel.Children.Add(open); loginPanel.Children.Add(input); loginPanel.Children.Add(submit);
        var actions = new WrapPanel(); foreach (var button in new[] { cancel, extend, reconcile }) { button.Margin = new Thickness(0, 8, 8, 0); actions.Children.Add(button); }
        loginPanel.Children.Add(actions); loginPanel.Children.Add(Ui.Caption("Closing this window leaves the daemon login running. Reopen Accounts to resume it."));
        loginPanel.Visibility = Visibility.Collapsed; panel.Children.Add(loginPanel);
        if (SecretSlot is { } slot)
        {
            var keys = new StackPanel(); secret.ToolTip = slot + " key"; secret.Height = 30; secret.Padding = new Thickness(8, 4, 8, 4);
            secret.SetResourceReference(BackgroundProperty, "Chrome"); secret.SetResourceReference(ForegroundProperty, "Foreground");
            var grid = new Grid(); grid.Children.Add(secret); var hint = Ui.Caption(slot + " key"); hint.Margin = new Thickness(10, 8, 0, 0); hint.IsHitTestVisible = false; grid.Children.Add(hint); keys.Children.Add(grid);
            storeKey.HorizontalAlignment = HorizontalAlignment.Left; storeKey.Margin = new Thickness(0, 12, 0, 0); storeKey.SetResourceReference(BackgroundProperty, "RaisedHi"); keys.Children.Add(storeKey);
            secret.PasswordChanged += (_, _) => { hint.Visibility = secret.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed; UpdatePrerequisites(); };
            panel.Children.Add(AuthCard("⚿  API-key fallback", keys));
            storeKey.Click += async (_, _) => await OperateAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(secret.Password)) return;
                await client.StoreAuthKeyAsync(slot, secret.Password.Trim(), lifetime.Token); secret.Clear();
                status.Text = "Key stored. Refreshing readiness…";
                try { await client.ProbeApiKeyAsync(family!, lifetime.Token); await RefreshAsync(); status.Text = "Key stored and readiness refreshed."; }
                catch (Exception ex) when (ex is GatewayException or System.Net.Http.HttpRequestException or OperationCanceledException)
                { status.Text = "Key stored, but readiness could not be refreshed. Use Recheck before relying on it."; }
            });
        }
        signIn.Click += async (_, _) => await OperateAsync(async () =>
        {
            if (family is null) return;
            await client.RequireLoginReadinessAsync(family, lifetime.Token);
            var existing = await client.ReadLoginJobsAsync(lifetime.Token);
            current = existing.Jobs.FirstOrDefault(j => j.Harness == family && (j.Active || j.BlocksReplacement));
            current ??= await client.StartDefaultLoginAsync(family, lifetime.Token);
            inputSubmitted = false; await SnapshotAsync(); await RefreshAsync();
        });
    }

    private static Border SheetCard(UIElement body)
    {
        var card = Ui.Card(body); card.Padding = new Thickness(16); card.Margin = new Thickness(0, 0, 0, 16); return card;
    }
    private static Border AuthCard(string heading, UIElement body)
    {
        var panel = new StackPanel(); panel.Children.Add(Ui.Label(heading, 15, true)); panel.Children.Add(body); return SheetCard(panel);
    }
    private static void AccentButton(Button button)
    {
        button.SetResourceReference(BackgroundProperty, "AccentSolid"); button.HorizontalAlignment = HorizontalAlignment.Left; button.Padding = new Thickness(12, 5, 12, 5);
    }
    private void RenderReadiness()
    {
        readinessPanel.Children.Clear();
        var info = readiness?.Harnesses.FirstOrDefault(h => h.Id == family);
        if (info is null) { readinessPanel.Children.Add(Ui.Caption("Readiness has not been reported by the daemon.")); return; }
        readinessPanel.Children.Add(HarnessesView.ReadinessPanel(info));
        var copy = new Button { Content = "▱  Copy raw", HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += (_, _) => { try { Clipboard.SetText(JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true })); } catch (System.Runtime.InteropServices.COMException) { status.Text = "Clipboard is busy. Try again."; } };
        readinessPanel.Children.Add(copy);
    }
}
