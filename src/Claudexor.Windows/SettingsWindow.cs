using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public sealed class SettingsWindow : Window
{
    private readonly MainWindow main;
    private readonly StackPanel content = new();
    private readonly TextBox endpoint;
    private readonly PasswordBox credential;
    private readonly TextBlock connectionStatus = Ui.Caption("");
    private readonly Dictionary<string, Button> tabs = [];
    private HarnessesView? harnessSurface;
    internal void ShowHarnessPreview()
    {
        SelectTab("Harnesses");
        var login = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>("{\"mode\":\"in_app\"}");
        harnessSurface!.Render(new([
            new("codex", "unavailable", [], [new("binary", "installed", "Installed", "fail", "Codex CLI not found on the daemon host."), new("auth", "native", "Native session", "skip", "Install the vendor CLI before signing in.")], null),
            new("claude", "unavailable", [], [new("binary", "installed", "Installed", "pass", "Claude Code · fixture installation"), new("auth", "native", "Native session", "fail", "Not signed in. Use Setup to add an account."), new("auth", "key", "Stored key", "skip", "not configured (optional API-key fallback)")], login),
            new("cursor", "ok", ["ask"], [new("binary", "installed", "Installed", "pass", "Cursor CLI · fixture installation"), new("auth", "native", "Native session", "pass", "Vendor session verified by the daemon.")], login)
        ], new("available", "git version 2.x · fixture", null, null)));
    }
    public SettingsWindow(MainWindow main, string address, string token)
    {
        this.main = main; Title = "Claudexor Settings"; Width = 820; Height = 690; MinWidth = 720; MinHeight = 600;
        Style = (Style)FindResource(typeof(Window));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        endpoint = new TextBox { Text = address, ToolTip = "http://127.0.0.1:port", Margin = new Thickness(0, 6, 0, 14) };
        credential = new PasswordBox { Password = token, Margin = new Thickness(0, 6, 0, 14) };
        var root = new DockPanel(); root.SetResourceReference(Panel.BackgroundProperty, "Base"); Content = root;
        var toolbar = new UniformGrid { Columns = 7, Margin = new Thickness(20, 18, 20, 12) };
        foreach (var (label, glyph) in new[] { ("General", "settings"), ("Routing", "network"), ("Harnesses", "cpu"), ("Connections", "network"), ("Budget", "tune"), ("Secrets", "person"), ("Appearance", "moon") })
        {
            var stack = new StackPanel(); var icon = new Controls.Symbol { Kind = glyph, Width = 22, Height = 22, Margin = new Thickness(0, 0, 0, 6) }; icon.SetResourceReference(Controls.Symbol.StrokeProperty, "Accent"); stack.Children.Add(icon);
            var text = Ui.Label(label, 11); text.HorizontalAlignment = HorizontalAlignment.Center; stack.Children.Add(text);
            var button = new Button { Content = stack, Padding = new Thickness(3, 8, 3, 0) }; button.Click += (_, _) => SelectTab(label); tabs[label] = button; toolbar.Children.Add(button);
        }
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        root.Children.Add(new ScrollViewer { Content = content, Margin = new Thickness(32, 10, 32, 24), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        SelectTab("General");
    }
    public void UpdateConnectionStatus() => connectionStatus.Text = main.Model.EngineStatus + "\n" + main.Model.EngineDetail;
    public void SelectTab(string name)
    {
        foreach (var field in new FrameworkElement[] { endpoint, credential, connectionStatus })
            if (field.Parent is Panel parent) parent.Children.Remove(field);
        foreach (var (label, button) in tabs) button.SetResourceReference(BackgroundProperty, name == label ? "Selection" : "Base");
        Title = name;
        content.Children.Clear(); if (name != "Harnesses") content.Children.Add(Ui.Label(name, 20, true));
        var group = new StackPanel();
        if (name == "Connections")
        {
            group.Children.Add(Ui.Label("Local engine", 14, true)); UpdateConnectionStatus();
            group.Children.Add(connectionStatus); group.Children.Add(Ui.Label("Daemon address", 12)); group.Children.Add(endpoint);
            group.Children.Add(Ui.Label("Daemon token", 12)); group.Children.Add(credential);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var discover = new Button { Content = "Reconnect local engine", Margin = new Thickness(0, 0, 8, 0) };
            var connect = new Button { Content = "Connect", Style = (Style)FindResource("PrimaryButton") };
            discover.Click += async (_, _) => { actions.IsEnabled = false; await main.ConnectAsync(null, null); actions.IsEnabled = true; UpdateConnectionStatus(); };
            connect.Click += async (_, _) => { actions.IsEnabled = false; await main.ConnectAsync(endpoint.Text, credential.Password); actions.IsEnabled = true; UpdateConnectionStatus(); };
            actions.Children.Add(discover); actions.Children.Add(connect); group.Children.Add(actions);
            group.Children.Add(Ui.Caption("Tokens stay in memory. Remote engines can be connected through a local port forward."));
        }
        else if (name == "Appearance")
        {
            group.Children.Add(Ui.Row("Appearance", Ui.Choice(["System", "Light", "Dark"], Appearance.Mode, Appearance.Apply)));
            group.Children.Add(Ui.Caption("Claudexor's graphite surfaces and steel-blue accent, adapted for Windows. Solid surfaces preserve contrast."));
        }
        else if (name == "General")
        {
            group.Children.Add(Ui.Row("Engine status", Ui.Label(main.Model.EngineStatus, 12)));
            group.Children.Add(Ui.Caption(main.Model.EngineDetail));
            var reconnect = new Button { Content = "Reconnect", HorizontalAlignment = HorizontalAlignment.Left };
            reconnect.Click += async (_, _) => { reconnect.IsEnabled = false; await main.ConnectAsync(null, null); if (IsVisible) SelectTab("General"); };
            group.Children.Add(reconnect);
            var button = new Button { Content = "Connection settings", HorizontalAlignment = HorizontalAlignment.Left }; button.Click += (_, _) => SelectTab("Connections"); group.Children.Add(button);
            group.Children.Add(Ui.Rule()); group.Children.Add(Ui.Caption("Threads support sending, live updates, Stop, and lifecycle actions. Set up subscription accounts under Harnesses. Engine settings changes are still being ported."));
        }
        else if (name == "Harnesses")
        {
            harnessSurface = new HarnessesView(main.ConnectedGateway, endpoint.Text, family => main.OpenAccounts(family)); group.Children.Add(harnessSurface);
        }
        else if (name == "Budget")
        {
            group.Children.Add(Ui.Label("Budget", 14, true));
            group.Children.Add(new CheckBox { Content = "Unlimited paid budget", IsEnabled = false });
            group.Children.Add(Ui.Row("Max USD per run", new TextBox { Width = 120, IsEnabled = false }));
            group.Children.Add(Ui.Caption("Budget settings have not been loaded from the engine."));
            group.Children.Add(Ui.Rule()); group.Children.Add(Ui.Label("Quota", 14, true));
            group.Children.Add(Ui.Caption("No official quota snapshot is available yet. Unknown is not shown as full headroom."));
        }
        else if (name == "Routing")
        {
            group.Children.Add(Ui.Label("Agent & Routing", 14, true)); group.Children.Add(Ui.Caption("Routing settings are not connected in this port yet."));
            var goal = Ui.Choice(["Auto", "Quality", "Economy"], "Auto"); goal.IsEnabled = false; group.Children.Add(Ui.Row("Routing goal", goal));
            var paid = Ui.Choice(["Never", "When unavailable", "Allowed within cap"], "Never"); paid.IsEnabled = false; group.Children.Add(Ui.Row("Paid fallback", paid));
            var environment = Ui.Choice(["Mirror native", "Clean"], "Mirror native"); environment.IsEnabled = false; group.Children.Add(Ui.Row("Env inheritance", environment));
            var auth = Ui.Choice(["Auto", "Subscription", "API key"], "Auto"); auth.IsEnabled = false; group.Children.Add(Ui.Row("Auth preference", auth));
            var harness = Ui.Choice(["Auto", "Codex", "Claude", "Cursor", "OpenCode"], "Auto"); harness.IsEnabled = false; group.Children.Add(Ui.Row("Primary harness", harness));
        }
        else { group.Children.Add(Ui.Label("Secrets & trust", 14, true)); group.Children.Add(Ui.Caption("Secret management and project trust are not connected in this port yet.")); }
        content.Children.Add(Ui.Card(group));
    }
    protected override void OnClosed(EventArgs e) { credential.Clear(); base.OnClosed(e); }
}
