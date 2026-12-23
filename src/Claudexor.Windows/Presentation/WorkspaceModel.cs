using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;

namespace Claudexor.Windows.Presentation;

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; Notify(property); }
}

public sealed class ThreadRow(string id, string title, string project, string state = "active", string? root = null) : Observable
{
    public string Id { get; } = id;
    private string currentTitle = title, currentState = state;
    private int turnCount;
    public string Title { get => currentTitle; set => Set(ref currentTitle, value); }
    public string Project { get; } = project;
    public string State { get => currentState; set => Set(ref currentState, value); }
    public string? Root { get; } = root;
    public DateTimeOffset? CreatedAt { get; init; }
    private DateTimeOffset? updatedAt;
    public DateTimeOffset? UpdatedAt { get => updatedAt; set => Set(ref updatedAt, value); }
    public int TurnCount { get => turnCount; set { Set(ref turnCount, value); Notify(nameof(Subtitle)); } }
    public string Subtitle => $"{Project} · {TurnCount} turn{(TurnCount == 1 ? "" : "s")}";
    public ObservableCollection<TurnRow> Turns { get; } = [];
}

public sealed class TurnRow : Observable
{
    public string TurnId { get; init; } = "";
    public string Prompt { get; init; } = "";
    private string answer = "", harness = "Codex", receipt = "", activity = "";
    private string? runId;
    public string Answer { get => answer; set { Set(ref answer, value); Notify(nameof(HasAnswer)); } }
    public bool HasAnswer => !string.IsNullOrWhiteSpace(Answer);
    private bool cleanupWarning;
    public bool CleanupWarning { get => cleanupWarning; set => Set(ref cleanupWarning, value); }
    public string Harness { get => harness; set => Set(ref harness, value); }
    public string Receipt { get => receipt; set => Set(ref receipt, value); }
    public string Activity { get => activity; set => Set(ref activity, value); }
    public string? RunId { get => runId; set => Set(ref runId, value); }
    private bool expanded;
    public bool Expanded { get => expanded; set => Set(ref expanded, value); }
}

public sealed partial class WorkspaceModel : Observable
{
    public bool IsPreview { get; }
    public ObservableCollection<ThreadRow> Threads { get; } = [];
    public ObservableCollection<ThreadRow> Archived { get; } = [];
    public ObservableCollection<ThreadRow> Trash { get; } = [];
    public ObservableCollection<string> Projects { get; } = ["No project"];
    public ListCollectionView VisibleThreads { get; }
    public ListCollectionView VisibleArchived { get; }
    private string? filterProject;
    public string? FilterProject { get => filterProject; set { Set(ref filterProject, value); RefreshFilters(); } }
    private string dateField = "Updated", dateRange = "Any time";
    public string DateField { get => dateField; set { Set(ref dateField, value); RefreshFilters(); } }
    public string DateRange { get => dateRange; set { Set(ref dateRange, value); RefreshFilters(); } }
    public bool NoVisibleThreads => VisibleThreads.IsEmpty;
    public string FilterSummary => $"{FilterProject ?? "All projects"} · {DateField.ToLowerInvariant()} · {DateRange}";
    public void RefreshFilters()
    {
        foreach (var view in new[] { VisibleThreads, VisibleArchived })
        {
            var property = DateField == "Created" ? nameof(ThreadRow.CreatedAt) : nameof(ThreadRow.UpdatedAt);
            if (view.SortDescriptions.Count != 1 || view.SortDescriptions[0].PropertyName != property)
            {
                using (view.DeferRefresh())
                {
                    view.SortDescriptions.Clear();
                    view.SortDescriptions.Add(new(property, ListSortDirection.Descending));
                }
            }
            else view.Refresh();
        }
        Notify(nameof(NoVisibleThreads)); Notify(nameof(FilterSummary));
    }
    private bool MatchesThread(object item)
    {
        var row = (ThreadRow)item;
        if (FilterProject is not null && (row.Root ?? row.Project) != FilterProject) return false;
        if (DateRange == "Any time") return true;
        var date = DateField == "Created" ? row.CreatedAt : row.UpdatedAt;
        var cutoff = DateRange == "Today" ? new DateTimeOffset(DateTime.Today) : DateTimeOffset.Now.AddDays(DateRange == "Last 7 days" ? -7 : -30);
        return date >= cutoff;
    }
    private ThreadRow? selected;
    public ThreadRow? Selected
    {
        get => selected;
        set
        {
            if (ReferenceEquals(selected, value)) return;
            selected = value; Prompt = ""; ClearAttachments();
            if (value is not null) Project = value.Project;
            Notify(); Notify(nameof(Turns)); Notify(nameof(HasConversation)); Notify(nameof(IsEmpty));
            Notify(nameof(Title)); Notify(nameof(Subtitle)); Notify(nameof(Placeholder)); Notify(nameof(CanSend));
        }
    }
    public ObservableCollection<TurnRow> Turns => Selected?.Turns ?? emptyTurns;
    private readonly ObservableCollection<TurnRow> emptyTurns = [];
    public bool HasConversation => Selected?.Turns.Count > 0;
    public bool IsEmpty => !HasConversation;
    public string Title => Selected?.Title ?? "Claudexor";
    public string Subtitle => Selected is null ? "" : Selected.Subtitle + " · in-place";
    public string Placeholder => Selected is null ? "Message…  (Ctrl+Enter to send · the first message starts a thread)" : "Continue this conversation…  (Ctrl+Enter to send)";
    private string prompt = "";
    public string Prompt { get => prompt; set { Set(ref prompt, value); Notify(nameof(PromptEmpty)); Notify(nameof(CanSend)); } }
    public bool PromptEmpty => string.IsNullOrEmpty(Prompt);
    private string project = "No project";
    public string Project { get => project; set { Set(ref project, value); if (!HasProject) Mode = "Ask"; Notify(nameof(ProjectLabel)); Notify(nameof(HasProject)); } }
    public bool HasProject => Project != "No project";
    public string ProjectLabel => HasProject ? Project : "Choose project";
    private string mode = "Ask";
    public string Mode { get => mode; set { Set(ref mode, value); Notify(nameof(ComposerHint)); RefreshAttachments(); } }
    private string harness = "Auto";
    public string Harness { get => harness; set => Set(ref harness, value); }
    private string account = "Automatic";
    public string? AccountId { get; set; }
    public string Account { get => account; set => Set(ref account, value); }
    private string access = "Workspace write";
    public string Access { get => access; set => Set(ref access, value); }
    private string status = "";
    public string Status { get => status; set { Set(ref status, value); Notify(nameof(HasStatus)); } }
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public string ComposerHint => Mode == "Ask" ? "Ask never writes — switch to Agent to change access" : Mode == "Plan" ? "Plan the work before implementation" : "Turns run in-place so the next turn sees the work";
    private bool submitting;
    public bool Submitting { get => submitting; set { Set(ref submitting, value); Notify(nameof(CanSend)); Notify(nameof(CanAttach)); } }
    private string? activeRunId;
    public string? ActiveRunId { get => activeRunId; set { Set(ref activeRunId, value); Notify(nameof(CanStop)); } }
    public bool CanStop => Ready && ActiveRunId is not null && !IsPreview;
    private bool loading;
    public bool Loading { get => loading; set { Set(ref loading, value); Notify(nameof(CanSend)); } }
    public bool CanSend => (IsPreview || Ready) && !Submitting && !Loading && !string.IsNullOrWhiteSpace(Prompt) && Selected?.State != "closed" && AttachmentBlocker is null;
    public string SendHelp => IsPreview ? "Add a local preview turn (Ctrl+Enter). No engine is called." : "Send a turn to the connected engine (Ctrl+Enter).";
    private string engineStatus = "Connecting to engine";
    public string EngineStatus { get => engineStatus; set => Set(ref engineStatus, value); }
    private string engineDetail = "Operational data will appear after the local engine handshake completes.";
    public string EngineDetail { get => engineDetail; set => Set(ref engineDetail, value); }
    private bool ready;
    public bool Ready { get => ready; set { Set(ref ready, value); Notify(nameof(Offline)); Notify(nameof(CanSend)); Notify(nameof(CanStop)); Notify(nameof(CanAttach)); } }
    public bool Offline => !Ready;
    private int accountCount;
    public int AccountCount { get => accountCount; set { Set(ref accountCount, value); Notify(nameof(AccountsLabel)); } }
    public string AccountsLabel => IsPreview ? "3 accounts" : AccountCount == 1 ? "1 account" : AccountCount > 0 ? $"{AccountCount} accounts" : "Accounts";
    public ObservableCollection<UsageRow> AccountUsage { get; } = [];
    public string FooterProfile => IsPreview ? "Codex · Automatic" : "Automatic";

    public WorkspaceModel(bool preview)
    {
        Attachments.CollectionChanged += (_, _) => RefreshAttachments();
        VisibleThreads = new(Threads) { Filter = MatchesThread };
        VisibleArchived = new(Archived) { Filter = MatchesThread };
        RefreshFilters();
        ((System.Collections.Specialized.INotifyCollectionChanged)VisibleThreads).CollectionChanged += (_, _) => Notify(nameof(NoVisibleThreads));
        IsPreview = preview;
        if (!preview) return;
        AccountUsage.Add(new("Codex · primary", "28% used", 28, "Preview · 72% remaining"));
        AccountUsage.Add(new("Codex · secondary", "62% used", 62, "Preview · 38% remaining"));
        Ready = true; EngineStatus = "UI preview"; EngineDetail = "Local sample data · no engine requests";
        Projects.Add("claudexor"); Projects.Add("website");
        var thread = new ThreadRow("preview-port", "Port the desktop app to Windows", "claudexor") { TurnCount = 2 };
        thread.Turns.Add(new()
        {
            Prompt = "Map the desktop interface before starting the Windows port.",
            Answer = "The desktop app is organized around one conversation. The thread list floats on the left, and the composer stays with the conversation.\n\nChanges, artifacts, and evidence live together in the thread workspace. Settings holds routing, harnesses, connections, and budgets.",
            Receipt = "Codex  ·  18s  ·  Cost unknown  ·  Read-only", Harness = "Codex",
            Activity = "UI preview activity\nRead RootView.swift\nRead ThreadsScreen.swift\nRead ThreadWorkspacePanel.swift"
        });
        thread.Turns.Add(new()
        {
            Prompt = "Keep the layout and controls as close to the original app as possible.",
            Answer = "The Windows surface follows the same layout and design tokens.\n\n• Floating thread sidebar with accounts at the bottom\n• Centered conversation and persistent composer\n• Mode, project, harness, and access controls\n• A separate thread workspace for changes, artifacts, and evidence\n\nThe toolbar keeps appearance, workspace, settings, and new thread in one place.",
            Receipt = "Codex  ·  42s  ·  Cost unknown  ·  Not reviewed", Harness = "Codex",
            Activity = "UI preview activity\nInspect DesignTokens.swift\nCompare conversation and composer spacing\nCheck light and dark appearances"
        });
        Threads.Add(thread);
        Threads.Add(new("preview-routing", "Review harness routing and account selection", "claudexor") { TurnCount = 4 });
        Threads.Add(new("preview-checks", "Check the control API contract", "claudexor") { TurnCount = 3 });
        Threads.Add(new("preview-site", "Tidy up the documentation site", "website") { TurnCount = 2 });
        Threads.Add(new("preview-ask", "How does thread continuity work?", "No project") { TurnCount = 1 });
        Archived.Add(new("preview-archive", "Explore the workspace inspector", "claudexor", "closed") { TurnCount = 2 });
        Selected = thread; Mode = "Agent"; Harness = "Codex";
    }

    public void NewThread() { Selected = null; Prompt = ""; ClearAttachments(); Mode = HasProject ? "Agent" : "Ask"; Status = ""; }
    public void AddPreviewTurn()
    {
        if (!IsPreview || !CanSend) return;
        var text = Prompt.Trim();
        if (Selected is null)
        {
            var thread = new ThreadRow(Guid.NewGuid().ToString(), text.Length > 48 ? text[..48] + "…" : text, Project) { CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now };
            Threads.Insert(0, thread); Selected = thread;
        }
        Selected.Turns.Add(new() { Prompt = text, Answer = "This is a local UI preview. No agent was run. Restart without -Preview to connect to the engine and send real turns.", Harness = Harness, Receipt = "Preview  ·  No execution", Activity = "No engine request was made." });
        Selected.TurnCount = Selected.Turns.Count; Prompt = "";
        Selected.UpdatedAt = DateTimeOffset.Now; RefreshFilters();
        Notify(nameof(HasConversation)); Notify(nameof(IsEmpty)); Notify(nameof(Subtitle));
    }
    public void RefreshSelection() { Notify(nameof(Turns)); Notify(nameof(HasConversation)); Notify(nameof(IsEmpty)); Notify(nameof(Title)); Notify(nameof(Subtitle)); Notify(nameof(CanSend)); }
}
