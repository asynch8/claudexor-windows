using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Claudexor.Client;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public partial class MainWindow : Window
{
    public WorkspaceModel Model { get; }
    private GatewayClient? gateway;
    private CancellationTokenSource? connection;
    private CancellationTokenSource? loadingThread;
    private ThreadRow? loadingRow;
    private Popup? popup;
    private SettingsWindow? settings;
    private AccountsWindow? accountsWindow;
    private AccountEntry[] accountEntries = [];
    private int usageVersion;

    private void UpdateAccounts(AccountEntry[] entries, QuotaResponse? quota)
    {
        usageVersion++;
        accountEntries = entries;
        Model.AccountCount = entries.Length;
        Model.AccountUsage.Clear();
        foreach (var item in SubscriptionUsage.Sidebar(quota, entries)) Model.AccountUsage.Add(item);
    }

    private async Task RefreshUsageAsync(GatewayClient client)
    {
        var version = ++usageVersion;
        var entries = accountEntries;
        QuotaResponse? quota = null;
        try
        {
            if (entries.Length == 0) entries = (await client.ReadAccountsAsync(lifetime.Token)).Profiles;
            quota = await client.ReadQuotaAsync(ct: lifetime.Token);
        }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            // A missing quota snapshot must not block chat or imply zero usage.
        }
        if (version == usageVersion && ReferenceEquals(client, gateway) && !lifetime.IsCancellationRequested)
            UpdateAccounts(entries, quota);
    }
    private string address = "";
    private string token = "";
    private string workspaceTab = "Changes";
    private readonly Dictionary<string, string> optionValues = [];
    private readonly Dictionary<string, RegisteredProject> projects = [];
    private readonly CancellationTokenSource lifetime = new();
    private int navigationVersion;

    public MainWindow(bool preview = false)
    {
        Model = new(preview);
        InitializeComponent();
        DataContext = Model;
        ThreadList.ContextMenu = new ContextMenu();
        ThreadList.ContextMenuOpening += ThreadContextMenu;
        ArchivedList.ContextMenu = new ContextMenu();
        ArchivedList.ContextMenuOpening += ThreadContextMenu;
        if (!preview) Model.AttachmentContextSource = CurrentAttachmentContext;
        if (!preview) Loaded += async (_, _) => await ConnectAsync(null, null);
    }

    public async Task ConnectAsync(string? endpoint, string? credential)
    {
        if (Model.IsPreview) { Model.Status = "UI preview makes no engine requests. Restart without -Preview to connect to the engine."; return; }
        connection?.Cancel();
        accountsWindow?.Close(); UpdateAccounts([], null);
        navigationVersion++;
        using var cts = new CancellationTokenSource();
        connection = cts;
        loadingThread?.Cancel();
        gateway?.Dispose(); gateway = null;
        // Preparation admitted against the previous engine must not publish into the next one.
        Model.CancelAttachments();
        Model.Ready = false;
        Model.EngineStatus = "Connecting to engine";
        Model.EngineDetail = "Operational data will appear after the local engine handshake completes.";
        GatewayClient? candidate = null;
        try
        {
            if (endpoint is null) (endpoint, credential) = await LocalDaemonDiscovery.ReadAsync(cts.Token);
            candidate = new(endpoint, credential ?? "");
            var snapshot = await candidate.ConnectAsync(cts.Token);
            if (snapshot.RecoveryOnly) throw new GatewayException("The engine is recovering. Reconnect after journal recovery completes.");
            var list = await candidate.ReadThreadsAsync(cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (!list.TryGetProperty("threads", out var rows) || rows.ValueKind != JsonValueKind.Array)
                throw new GatewayException("The engine returned an invalid thread list.");
            Model.Selected = null; Model.Threads.Clear(); Model.Archived.Clear(); Model.Trash.Clear();
            foreach (var item in rows.EnumerateArray())
            {
                var id = Text(item, "id");
                if (id is null) continue;
                var root = Text(item, "repoRoot");
                var row = new ThreadRow(id, Text(item, "title") ?? "Untitled thread", FolderName(root), Text(item, "state") ?? "active", root)
                { CreatedAt = Timestamp(item, "createdAt"), UpdatedAt = Timestamp(item, "updatedAt"), TurnCount = item.TryGetProperty("runIds", out var ids) && ids.ValueKind == JsonValueKind.Array ? ids.GetArrayLength() : 0 };
                if (Text(item, "trashedAt") is not null) Model.Trash.Add(row);
                else if (row.State == "closed") Model.Archived.Add(row);
                else Model.Threads.Add(row);
            }
            Model.Projects.Clear(); Model.Projects.Add("No project");
            projects.Clear();
            foreach (var project in snapshot.Projects)
            {
                var label = project.Name + " — " + project.Root;
                projects[label] = project; Model.Projects.Add(label);
            }
            address = endpoint; token = credential ?? "";
            candidate.HarnessesChanged += OnHarnessesChanged;
            gateway = candidate; candidate = null;
            Model.Ready = true; Model.EngineStatus = "Connected";
            Model.EngineDetail = $"Engine {snapshot.Handshake.Engine?.Version ?? "unknown"} · Protocol 3 · {address}";
            Model.Status = "";
            NoThreads.Visibility = Model.Threads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            settings?.UpdateConnectionStatus();
            _ = RefreshUsageAsync(gateway);
            _ = RefreshHarnessesAsync(gateway);
        }
        catch (Exception ex) when (ex is GatewayException or IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException)
        {
            if (cts.IsCancellationRequested) return;
            Model.EngineStatus = "Engine offline";
            Model.EngineDetail = ex is GatewayException ? ex.Message : "Cannot reach the local engine. Check its address and token in Settings → Connections.";
            settings?.UpdateConnectionStatus();
        }
        finally { candidate?.Dispose(); if (ReferenceEquals(connection, cts)) connection = null; }
    }

    private void Thread_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is ThreadRow selectedRow)
            _ = LoadThreadAsync(selectedRow);
    }

    private async Task LoadThreadAsync(ThreadRow selectedRow)
    {
        if (ReferenceEquals(loadingRow, selectedRow) && loadingThread is not null && !loadingThread.IsCancellationRequested) return;
        navigationVersion++;
        Model.Selected = selectedRow;
        if (!Model.IsPreview && Model.Selected is { } selectedProject)
            Model.Project = projects.FirstOrDefault(p => p.Value.Root == selectedProject.Root).Key ?? selectedProject.Project;
        if (Model.IsPreview) { ConversationScroll.ScrollToTop(); RenderWorkspace(); return; }
        loadingThread?.Cancel();
        Model.ActiveRunId = null;
        if (Model.Selected is not { } row || gateway is not { } client) return;
        using var cts = new CancellationTokenSource(); loadingThread = cts; loadingRow = row;
        using var updates = new SemaphoreSlim(0, 1);
        var streaming = new HashSet<string>();
        var monitors = new List<Task>();
        Model.Loading = true;
        var first = true;
        try
        {
            Model.Status = "Loading conversation…";
            do
            {
            var detail = await client.ReadThreadAsync(row.Id, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Model.Selected, row)) return;
            if (detail.TryGetProperty("thread", out var currentThread))
            {
                var updated = Timestamp(currentThread, "updatedAt");
                if (row.UpdatedAt != updated) { row.UpdatedAt = updated; Model.RefreshFilters(); }
            }
            if (first && detail.TryGetProperty("thread", out var sticky))
            {
                optionValues.Clear();
                Model.Mode = Text(sticky, "mode") switch { "agent" => "Agent", "plan" => "Plan", _ => "Ask" };
                Model.Harness = Text(sticky, "primaryHarness") switch { "codex" => "Codex", "claude" => "Claude", "cursor" => "Cursor", "opencode" => "OpenCode", "agy" or "antigravity" => "Antigravity", _ => "Auto" };
                Model.AccountId = Text(sticky, "credentialProfileId");
                Model.Account = Model.AccountId ?? "Automatic";
                Model.Access = Text(sticky, "access") switch { "full" => "Full access", "readonly" => "Read-only", null or "workspace_write" => "Workspace write", _ => "Unsupported access" };
                optionValues["workspace"] = Text(sticky, "workspaceMode") == "isolated" ? "Isolated" : "In-place";
                first = false;
            }
            if (!detail.TryGetProperty("turns", out var turns) || turns.ValueKind != JsonValueKind.Array)
                throw new GatewayException("The engine returned an invalid conversation.");
            var loaded = new List<TurnRow>();
            foreach (var turn in turns.EnumerateArray())
            {
                cts.Token.ThrowIfCancellationRequested();
                var runId = Text(turn, "runId");
                var answer = "";
                var cleanupWarning = false;
                var activity = "No activity has been loaded.";
                var harness = "";
                if (runId is not null)
                {
                    try
                    {
                        var run = await client.ReadRunAsync(runId, cts.Token);
                        answer = ConversationOutput.Read(run);
                        var summary = run.TryGetProperty("summary", out var s) ? s : default;
                        cleanupWarning = ShowCleanupWarning(summary, answer);
                        harness = Text(summary, "primaryHarness") ?? "";
                        activity = $"Run: {runId}\nState: {Text(summary, "state") ?? "unknown"}";
                        if (cleanupWarning) activity += "\n" + Text(summary, "error");
                        if (run.TryGetProperty("primaryOutput", out var diagnostic) && Text(diagnostic, "kind") == "diagnostic") activity += "\n" + Text(diagnostic, "text");
                        if (Text(diagnostic, "path") == "final/retained-output.md") activity += "\n\n" + Text(diagnostic, "text");
                        if (run.TryGetProperty("timeline", out var timeline) && timeline.ValueKind == JsonValueKind.Array)
                            activity += "\n\n" + string.Join("\n\n", timeline.EnumerateArray().TakeLast(200).Select(item =>
                                (Text(item, "title") ?? Text(item, "type") ?? "Event") + (Text(item, "detail") is { } detailText ? "\n" + detailText : "")));
                        if (IsRunActive(Text(summary, "state")) && streaming.Add(runId))
                        {
                            long? cursor = run.TryGetProperty("lastSeq", out var seq) && seq.ValueKind == JsonValueKind.Number && seq.TryGetInt64(out var number) ? number : null;
                            monitors.Add(client.MonitorRunAsync(runId, cursor,
                                () => { if (!cts.IsCancellationRequested && updates.CurrentCount == 0) updates.Release(); },
                                message => { if (!cts.IsCancellationRequested && ReferenceEquals(Model.Selected, row) && (message.Length > 0 || Model.Status == "Reconnecting live events…")) Model.Status = message; }, cts.Token));
                        }
                    }
                    catch (Exception ex) when (ex is GatewayException or HttpRequestException) { answer = "Run output could not be loaded. Reopen this thread to retry."; }
                }
                if (turn.TryGetProperty("enqueueError", out var error) && Text(error, "message") is { } message) answer = message;
                var state = turn.TryGetProperty("run", out var card) ? Text(card, "state") ?? "queued" : "queued";
                if (string.IsNullOrWhiteSpace(answer) && !IsRunActive(state)) answer = "The run finished without a response. Open run details to inspect what happened.";
                var cost = card.ValueKind == JsonValueKind.Object && card.TryGetProperty("spendUsd", out var spend) && spend.ValueKind == JsonValueKind.Number && spend.TryGetDecimal(out var dollars) ? dollars.ToString("C4", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + " cash" : "Cost unknown";
                loaded.Add(new() { TurnId = Text(turn, "id") ?? runId ?? "pending-" + loaded.Count, Prompt = Text(turn, "prompt") ?? "", Answer = answer, Harness = harness, RunId = runId, CleanupWarning = cleanupWarning, Receipt = cleanupWarning ? cost : $"{state} · {cost}", Activity = activity });
            }
            cts.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Model.Selected, row)) return;
            var active = turns.EnumerateArray().LastOrDefault(t => t.TryGetProperty("run", out var r) && IsRunActive(Text(r, "state")));
            var previousRun = Model.ActiveRunId;
            Model.ActiveRunId = Text(active, "runId");
            if (previousRun != null && previousRun != Model.ActiveRunId) _ = RefreshUsageAsync(client);
            if (!row.Turns.Select(t => (t.TurnId, t.RunId, t.Prompt, t.Answer, t.Receipt, t.Activity, t.Harness)).SequenceEqual(loaded.Select(t => (t.TurnId, t.RunId, t.Prompt, t.Answer, t.Receipt, t.Activity, t.Harness))))
            {
                var followReply = ConversationScroll.ScrollableHeight - ConversationScroll.VerticalOffset < 48;
                for (var index = 0; index < loaded.Count; index++)
                {
                    var incoming = loaded[index];
                    var existing = row.Turns.FirstOrDefault(t => t.TurnId == incoming.TurnId);
                    if (existing is null) { row.Turns.Insert(index, incoming); continue; }
                    var oldIndex = row.Turns.IndexOf(existing);
                    if (oldIndex != index) row.Turns.Move(oldIndex, index);
                    existing.Answer = incoming.Answer; existing.Harness = incoming.Harness;
                    existing.CleanupWarning = incoming.CleanupWarning;
                    existing.Receipt = incoming.Receipt; existing.Activity = incoming.Activity; existing.RunId = incoming.RunId;
                }
                while (row.Turns.Count > loaded.Count) row.Turns.RemoveAt(row.Turns.Count - 1);
                row.TurnCount = loaded.Count; Model.RefreshSelection(); RenderWorkspace();
                if (followReply) _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
                {
                    if (ReferenceEquals(Model.Selected, row)) ConversationScroll.ScrollToBottom();
                }));
            }
            Model.Loading = false;
            if (Model.Status == "Loading conversation…") Model.Status = "";
            // SSE invalidates the authoritative snapshot; coalesce bursts to four refreshes/second.
            // Polling remains a fallback for queued turns and disconnected or quiet streams.
            await updates.WaitAsync(TimeSpan.FromSeconds(streaming.Count > 0 ? 10 : 2), cts.Token);
            await Task.Delay(250, cts.Token);
            } while (ReferenceEquals(Model.Selected, row));
        }
        catch (OperationCanceledException) { if (!cts.IsCancellationRequested && ReferenceEquals(Model.Selected, row)) Model.Status = "Conversation loading timed out. Reopen it to retry."; }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException)
        { if (ReferenceEquals(Model.Selected, row)) Model.Status = "Conversation could not be loaded. Reopen it or reconnect in Settings."; }
        finally
        {
            cts.Cancel();
            await Task.WhenAll(monitors);
            if (ReferenceEquals(loadingThread, cts)) { loadingThread = null; loadingRow = null; Model.Loading = false; }
        }
    }

    private static string? Text(JsonElement value, string property) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var result) && result.ValueKind == JsonValueKind.String ? result.GetString() : null;
    private static DateTimeOffset? Timestamp(JsonElement value, string property) => DateTimeOffset.TryParse(Text(value, property), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var date) ? date : null;
    private static string FolderName(string? root) => string.IsNullOrEmpty(root) ? "No project" : root.TrimEnd('/', '\\').Split('/', '\\').Last();
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void NewThread_Click(object sender, RoutedEventArgs e)
    {
        navigationVersion++; loadingThread?.Cancel(); Model.Loading = false; Model.ActiveRunId = null; optionValues.Clear();
        if (!Model.IsPreview && Model.Selected is { } previous)
            Model.Project = projects.FirstOrDefault(p => p.Value.Root == previous.Root).Key ?? "No project";
        Model.NewThread(); ThreadList.SelectedItem = null; RenderWorkspace(); Prompt.Focus();
    }
    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (Model.IsPreview) { Model.AddPreviewTurn(); ConversationScroll.ScrollToBottom(); RenderWorkspace(); return; }
        await SubmitTurnAsync();
    }
    internal static bool ShowCleanupWarning(JsonElement summary, string answer) =>
        !string.IsNullOrWhiteSpace(answer) && Text(summary, "state") == "failed"
        && Text(summary, "error") == "Codex app-server process termination could not be confirmed";

    private void Receipt_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is TurnRow turn) turn.Expanded = !turn.Expanded; }
    private void ReceiptWorkspace_Click(object sender, RoutedEventArgs e) { ShowWorkspace(true); RenderWorkspace(); }
    private void Workspace_Click(object sender, RoutedEventArgs e) => ShowWorkspace(Inspector.Visibility != Visibility.Visible);
    public void ShowWorkspace(bool show)
    {
        MinWidth = show ? 1080 : 820;
        if (show && ActualWidth > 0 && ActualWidth < 1140) Width = 1260;
        Inspector.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        InspectorWidth.Width = new GridLength(show ? 360 : 0);
        RenderWorkspace();
    }
    private void WorkspaceTab_Click(object sender, RoutedEventArgs e) { workspaceTab = (string)((Button)sender).Tag; RenderWorkspace(); }
    private void Archive_Click(object sender, RoutedEventArgs e) { ArchivedList.Visibility = ArchivedList.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; ArchiveChevron.Text = ArchivedList.Visibility == Visibility.Visible ? "⌄" : "›"; }
    private void Trash_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Trash.Count == 0) { TrashHint.Text = "Trash is empty"; TrashHint.Visibility = Visibility.Visible; return; }
        var menu = new ContextMenu { PlacementTarget = (Button)sender };
        foreach (var row in Model.Trash)
        {
            var item = new MenuItem { Header = "Restore “" + row.Title + "”", IsEnabled = Model.Ready && !Model.IsPreview };
            item.Click += async (_, _) => await MutateThreadAsync(row, "restore"); menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    private void Archived_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (ArchivedList.SelectedItem is ThreadRow row) { Model.Selected = row; Thread_SelectionChanged(sender, e); } }

    private void Menu(Button target, IEnumerable<string> values, string selected, Action<string> pick, Func<string, bool>? allowed = null)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        foreach (var value in values)
        {
            var item = new MenuItem { Header = value, IsCheckable = true, IsChecked = value == selected, IsEnabled = allowed?.Invoke(value) ?? true };
            item.Click += (_, _) => pick(value); menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    private void Appearance_Click(object sender, RoutedEventArgs e) => Menu((Button)sender, ["Light", "Dark", "System"], Appearance.Mode, Appearance.Apply);
    private void Mode_Click(object sender, RoutedEventArgs e) => Menu((Button)sender, ["Ask", "Plan", "Agent"], Model.Mode, value =>
    {
        if (value != "Ask" && !Model.HasProject)
        {
            if (Model.Selected is not null)
            {
                Model.Status = "Plan and Agent need a project. Start a new thread and choose a project.";
                return;
            }
            Model.Status = $"Choose a project for {value} mode.";
            ShowProjectMenu((Button)sender, value);
            return;
        }
        SelectTurnMode(value);
    }, _ => !Model.Loading && !Model.Submitting);
    private void SelectTurnMode(string value)
    {
        // PATCH /threads/:id does not accept mode; send it as a turn override.
        if (!Model.Loading && !Model.Submitting && (value == "Ask" || Model.HasProject)) Model.Mode = value;
    }
    private void Project_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is not null) { Model.Status = "A thread keeps its original project. Start a new thread to choose another."; return; }
        ShowProjectMenu((Button)sender);
    }
    private void ThreadFilters_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        var projectMenu = new MenuItem { Header = "Project" };
        var choices = new Dictionary<string, string?> { ["All projects"] = null, ["No project"] = "No project" };
        foreach (var project in projects.Values) choices[project.Name + " — " + project.Root] = project.Root;
        if (Model.IsPreview) foreach (var project in Model.Projects.Where(p => p != "No project")) choices[project] = project;
        foreach (var row in Model.Threads.Concat(Model.Archived).Where(r => r.Root is not null)) choices.TryAdd(row.Root!, row.Root);
        foreach (var choice in choices)
        {
            var item = new MenuItem { Header = choice.Key, IsCheckable = true, IsChecked = Model.FilterProject == choice.Value };
            item.Click += (_, _) => Model.FilterProject = choice.Value; projectMenu.Items.Add(item);
        }
        menu.Items.Add(projectMenu);
        AddChoices("Date / sort by", ["Updated", "Created"], Model.DateField, value => Model.DateField = value);
        AddChoices("Date range", ["Any time", "Today", "Last 7 days", "Last 30 days"], Model.DateRange, value => Model.DateRange = value);
        var reset = new MenuItem { Header = "Reset filters" };
        reset.Click += (_, _) => { Model.FilterProject = null; Model.DateField = "Updated"; Model.DateRange = "Any time"; };
        menu.Items.Add(reset); menu.IsOpen = true;
        void AddChoices(string header, string[] values, string selected, Action<string> pick)
        {
            var parent = new MenuItem { Header = header };
            foreach (var value in values)
            {
                var item = new MenuItem { Header = value, IsCheckable = true, IsChecked = value == selected };
                item.Click += (_, _) => pick(value); parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
    }
    private void Harness_Click(object sender, RoutedEventArgs e) => Menu((Button)sender, ["Auto", "Codex", "Claude", "Cursor", "OpenCode", "Antigravity"], Model.Harness, async value => await ChangeThreadDefaultAsync("primaryHarness", value switch { "Auto" => null, "Antigravity" => "agy", _ => value.ToLowerInvariant() }, () => { Model.Harness = value; Model.AccountId = null; Model.Account = "Automatic"; }));
    private void Account_Click(object sender, RoutedEventArgs e)
    {
        if (Model.IsPreview) { Menu((Button)sender, ["Automatic", "default"], Model.Account, value => Model.Account = value); return; }
        var family = Model.Harness == "Antigravity" ? "agy" : Model.Harness.ToLowerInvariant();
        var choices = accountEntries.Where(a => a.Profile.HarnessId == family && a.Profile.Enabled).ToDictionary(a => a.Profile.ProfileId, a => a.Profile);
        Menu((Button)sender, new[] { "Automatic" }.Concat(choices.Keys), Model.AccountId ?? "Automatic", async value =>
            await ChangeThreadDefaultAsync("credentialProfileId", value == "Automatic" ? null : value, () => { Model.AccountId = value == "Automatic" ? null : value; Model.Account = value; }));
    }
    private void Access_Click(object sender, RoutedEventArgs e) => Menu((Button)sender, ["Read-only", "Workspace write", "Full access"], Model.Access, async value => await ChangeThreadDefaultAsync("access", value switch { "Read-only" => "readonly", "Full access" => "full", _ => "workspace_write" }, () => Model.Access = value), _ => Model.Mode == "Agent");
    private void Options_Click(object sender, RoutedEventArgs e) => OpenPopup((Button)sender, new ComposerOptions(Model, optionValues), 380);
    private void Accounts_Click(object sender, RoutedEventArgs e)
    {
        if (Model.IsPreview) OpenPopup((Button)sender, new AccountsView(Model), 400, PlacementMode.Right);
        else OpenAccounts();
    }
    internal GatewayClient? ConnectedGateway => Model.Ready && !Model.IsPreview ? gateway : null;
    public void OpenAccounts(string? family = null)
    {
        if (Model.IsPreview) { Model.Status = "Account login is unavailable in UI preview. Restart without -Preview."; return; }
        if (gateway is not { } client || !Model.Ready) { Model.Status = "Connect to the engine before setting up accounts."; return; }
        if (accountsWindow is not null) { accountsWindow.Close(); }
        accountsWindow = new AccountsWindow(client, entries => { if (ReferenceEquals(gateway, client)) UpdateAccounts(entries, accountsWindow?.CurrentQuota); }, family) { Owner = this };
        accountsWindow.Closed += (_, _) => accountsWindow = null;
        accountsWindow.Show();
    }
    private void OpenPopup(Button target, UIElement child, double width, PlacementMode placement = PlacementMode.Top)
    {
        if (popup is not null) popup.IsOpen = false;
        var border = new Border { Child = child, Width = width, Padding = new Thickness(16), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "Chrome"); border.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        popup = new Popup { PlacementTarget = target, Placement = placement, StaysOpen = false, AllowsTransparency = true, Child = border };
        // Pool and strategy choices change which lanes must accept the attachments.
        popup.Closed += (_, _) => Model.RefreshAttachments();
        popup.IsOpen = true;
    }
    public void OpenSettings()
    {
        if (settings is not null) { settings.Activate(); return; }
        settings = new SettingsWindow(this, address, token) { Owner = this };
        settings.Closed += (_, _) => settings = null;
        settings.Show();
    }
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.N) NewThread_Click(this, e);
        else if (e.Key == Key.OemComma) OpenSettings();
        else if (e.Key == Key.Enter) Send_Click(this, e);
        else return;
        e.Handled = true;
    }
    private void ThreadContextMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = ((ListBox)sender).ContextMenu!; menu.Items.Clear();
        var row = (e.OriginalSource as FrameworkElement)?.DataContext as ThreadRow ?? ((ListBox)sender).SelectedItem as ThreadRow;
        if (row is null) { e.Handled = true; return; }
        foreach (var action in new[] { "Rename…", row.State == "closed" ? "Unarchive" : "Archive", "Move to Trash" })
        {
            var item = new MenuItem { Header = action, IsEnabled = Model.Ready && !Model.IsPreview && !Model.Submitting };
            item.Click += async (_, _) => await MutateThreadAsync(row, action);
            menu.Items.Add(item);
        }
    }
    public void RenderWorkspace()
    {
        foreach (Button tab in WorkspaceTabs.Children) tab.SetResourceReference(BackgroundProperty, (string)tab.Tag == workspaceTab ? "Selection" : "Chrome");
        WorkspaceContent.Children.Clear();
        if (Model.Selected is null) { WorkspaceContent.Children.Add(Ui.Label("No thread open", 18, true)); WorkspaceContent.Children.Add(Ui.Caption("Open a thread to see its changes, artifacts, and evidence.")); return; }
        if (!Model.IsPreview) { WorkspaceContent.Children.Add(Ui.Label(workspaceTab, 16, true)); WorkspaceContent.Children.Add(Ui.Caption("This workspace view is not connected yet. Conversation output is available in the thread.")); return; }
        WorkspaceContent.Children.Add(Ui.Caption("UI preview · sample workspace"));
        if (workspaceTab == "Changes")
        {
            WorkspaceContent.Children.Add(Ui.Label("Changes", 17, true));
            WorkspaceContent.Children.Add(Ui.Caption("2 files · +28 −6 · Not reviewed"));
            WorkspaceContent.Children.Add(Ui.Card(Ui.Label("MainWindow.xaml\n\n+ Floating thread sidebar\n+ Conversation and composer\n+ Thread workspace panel", 12)));
            WorkspaceContent.Children.Add(Ui.Card(Ui.Label("Theme.xaml\n\n+ Graphite surfaces\n+ Steel-blue accent\n+ Light / Dark appearance", 12)));
        }
        else if (workspaceTab == "Artifacts") { WorkspaceContent.Children.Add(Ui.Label("Artifacts", 17, true)); WorkspaceContent.Children.Add(Ui.Caption("No artifacts in this preview conversation.")); }
        else { WorkspaceContent.Children.Add(Ui.Label("Evidence", 17, true)); WorkspaceContent.Children.Add(Ui.Card(Ui.Label("Source reference\n\nRootView.swift\nThreadsScreen.swift\nDesignTokens.swift\nThreadWorkspacePanel.swift", 12))); WorkspaceContent.Children.Add(Ui.Caption("Preview receipts are sample data. No checks or agent runs were executed.")); }
    }
    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel(); connection?.Cancel(); loadingThread?.Cancel(); gateway?.Dispose();
        if (popup is not null) popup.IsOpen = false;
        token = ""; base.OnClosed(e);
    }
}
