using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Claudexor.Client;

namespace Claudexor.Windows;

public sealed class HarnessesView : StackPanel
{
    private readonly GatewayClient? client;
    private readonly Action<string> manage;
    private readonly StackPanel rows = new();
    private readonly TextBlock error = Ui.Caption("");
    private readonly Button retry = new() { Content = "Retry", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CancellationTokenSource lifetime = new();
    private bool busy;

    public HarnessesView(GatewayClient? client, string endpoint, Action<string> manage)
    {
        this.client = client; this.manage = manage;
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new Controls.Symbol { Kind = "cpu", Width = 15, Height = 15, Margin = new Thickness(0, 0, 10, 8) }; icon.SetResourceReference(Controls.Symbol.StrokeProperty, "Accent");
        heading.Children.Add(icon); heading.Children.Add(Ui.Label("Harness Doctor & Auth", 14, true)); Children.Add(heading);
        Children.Add(Ui.Caption("Claudexor mirrors native harness auth first, with API-key fallback through stored secret refs."));
        Children.Add(error); Children.Add(retry);
        Children.Add(Ui.Row("Control API", Ui.Caption(string.IsNullOrEmpty(endpoint) ? "—" : endpoint)));
        Children.Add(rows);
        retry.Click += async (_, _) => await RefreshAsync(true);
        Loaded += async (_, _) => await RefreshAsync(false);
        Unloaded += (_, _) => lifetime.Cancel();
        error.Text = client is null ? "Connect to the engine to load harness readiness." : "Loading accounts and readiness…";
        retry.IsEnabled = client is not null;
    }

    private async Task RefreshAsync(bool fresh)
    {
        if (client is null || busy || lifetime.IsCancellationRequested) return;
        busy = true; rows.IsEnabled = retry.IsEnabled = false;
        try { var snapshot = await client.ReadHarnessesAsync(fresh, lifetime.Token); lifetime.Token.ThrowIfCancellationRequested(); Render(snapshot); error.Text = ""; retry.Visibility = Visibility.Collapsed; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        { error.Text = "Could not refresh accounts and readiness\n" + (ex is GatewayException ? ex.Message : "Check the daemon connection and retry."); retry.Visibility = Visibility.Visible; }
        finally { busy = false; rows.IsEnabled = retry.IsEnabled = true; }
    }

    internal void Render(HarnessSnapshot snapshot)
    {
        error.Text = client is null ? "UI preview · sample readiness" : ""; retry.Visibility = Visibility.Collapsed;
        rows.Children.Clear();
        var git = snapshot.Git;
        rows.Children.Add(CheckRow("Workspace Git  " + (git?.Status ?? "Unknown"), git?.Version ?? git?.Detail ?? "No Git capability reported.", git?.Status == "available" ? "pass" : "skip"));
        foreach (var harness in snapshot.Harnesses)
        {
            var panel = ReadinessPanel(harness);
            var ready = harness.RoutableIntents?.Length > 0;
            var actions = new WrapPanel();
            var setup = new Button { Content = ready ? "Manage" : "Setup", Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(12, 5, 12, 5) };
            setup.IsEnabled = harness.Id is "codex" or "claude" or "cursor" or "agy";
            setup.SetResourceReference(Control.BackgroundProperty, "Selection"); setup.SetResourceReference(Control.ForegroundProperty, "Accent");
            setup.Click += (_, _) => manage(harness.Id); actions.Children.Add(setup);
            var recheck = new Button { Content = "↻  Recheck", Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(12, 5, 12, 5) };
            recheck.SetResourceReference(Control.BackgroundProperty, "RaisedHi");
            recheck.Click += async (_, _) => await RefreshAsync(true); actions.Children.Add(recheck);
            var copy = new Button { Content = "Copy raw", Margin = new Thickness(0, 8, 0, 0) };
            copy.Click += (_, _) => { try { Clipboard.SetText(JsonSerializer.Serialize(harness, new JsonSerializerOptions { WriteIndented = true })); } catch (System.Runtime.InteropServices.COMException) { error.Text = "Clipboard is busy. Try Copy raw again."; } }; actions.Children.Add(copy);
            panel.Children.Add(actions); rows.Children.Add(panel);
            if (!harness.CanStartLogin && harness.Id is "codex" or "claude" or "cursor" or "agy") panel.Children.Add(Ui.Caption(harness.LoginExplanation));
        }
    }

    internal static StackPanel ReadinessPanel(HarnessReadiness harness)
    {
            var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 8) };
            var ready = harness.RoutableIntents?.Length > 0;
            var label = harness.Id switch { "codex" => "Codex", "claude" => "Claude", "agy" => "Antigravity", "cursor" => "Cursor", "opencode" => "OpenCode", _ => harness.Id };
            var header = new DockPanel();
            var badge = Ui.Label(harness.Status, 12, true); badge.Foreground = StatusBrush(harness.Status == "ok" ? "pass" : harness.Status == "unavailable" ? "fail" : "skip");
            badge.MinWidth = 96; badge.Margin = new Thickness(0); badge.TextAlignment = TextAlignment.Center;
            var health = new Border { Child = badge, CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(12, 0, 0, 8), Background = new SolidColorBrush(((SolidColorBrush)badge.Foreground).Color) { Opacity = 0.14 } };
            DockPanel.SetDock(health, Dock.Right); header.Children.Add(health);
            var identity = new StackPanel { Orientation = Orientation.Horizontal };
            var chipContent = new StackPanel { Orientation = Orientation.Horizontal };
            chipContent.Children.Add(new Controls.HarnessMark { Family = harness.Id, Margin = new Thickness(0, 0, 6, 0) });
            var chipLabel = Ui.Label(label, 13, true); chipLabel.Margin = new Thickness(0); chipContent.Children.Add(chipLabel);
            var chip = new Border { Child = chipContent, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 8) };
            chip.SetResourceReference(Border.BorderBrushProperty, "Stroke"); chip.SetResourceReference(Border.BackgroundProperty, "Selection"); identity.Children.Add(chip);
            identity.Children.Add(new TextBlock { Text = ready ? "Ready by doctor." : "Not ready: " + harness.Status + ".", Margin = new Thickness(12, 4, 0, 8), Foreground = (Brush)Application.Current.FindResource("Secondary"), FontSize = 12 });
            header.Children.Add(identity); panel.Children.Add(header);
            foreach (var check in (harness.Readiness ?? []).DistinctBy(c => (c.Kind, c.Title, c.Status, c.Detail))) panel.Children.Add(CheckRow(check.Title, check.Detail, check.Status));
            if (harness.Readiness is not { Length: > 0 }) panel.Children.Add(Ui.Caption("No typed readiness checks reported by this engine."));
            return panel;
    }

    private static Brush StatusBrush(string status) => new SolidColorBrush(status switch { "pass" => Color.FromRgb(66, 195, 138), "fail" => Color.FromRgb(231, 97, 104), _ => Color.FromRgb(150, 155, 163) });
    private static Grid CheckRow(string title, string? detail, string status)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(24) }); row.ColumnDefinitions.Add(new());
        row.Children.Add(new TextBlock { Text = status == "pass" ? "●" : status == "fail" ? "⊗" : "⊖", Foreground = StatusBrush(status), FontSize = 14 });
        var text = new StackPanel(); var heading = Ui.Label(title, 12); heading.Margin = new Thickness(0, 0, 0, 2); text.Children.Add(heading);
        if (!string.IsNullOrEmpty(detail)) text.Children.Add(new TextBlock { Text = detail.Replace('\n', ' ').Replace('\r', ' '), ToolTip = detail, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = StatusBrush("skip") });
        Grid.SetColumn(text, 1); row.Children.Add(text); return row;
    }
}
