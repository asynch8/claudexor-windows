using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Claudexor.Windows.Presentation;

internal static class UiSmokeChecks
{
    public static string Run(MainWindow window)
    {
        var passed = new List<string>();
        var model = window.Model;
        string Output(string json) { using var document = System.Text.Json.JsonDocument.Parse(json); return ConversationOutput.Read(document.RootElement); }
        const string retained = "# Retained output\n\n> Recorded assistant text, not a completion verdict. The run outcome and checks remain authoritative.\n\nSource: `events.jsonl`. Attempts and physical sessions are kept separate.\n\n## Attempt a01 · codex\n\nSession: `ses-test`\n\n### Assistant message · events 8–8\n\nHey! What’s on your mind?\n";
        Check(Output(System.Text.Json.JsonSerializer.Serialize(new { primaryOutput = new { path = "final/retained-output.md", kind = "report", text = retained } })) == "Hey! What’s on your mind?", "Retained output shows only assistant prose without source/session/event wrappers");
        Check(Output(System.Text.Json.JsonSerializer.Serialize(new { primaryOutput = new { path = "final/answer.md", kind = "answer", text = retained } })) == retained, "Normal assistant documents retain their original headings and content");
        Check(Output(System.Text.Json.JsonSerializer.Serialize(new { primaryOutput = new { path = "final/retained-output.md", kind = "report", text = retained }, timeline = new[] { new { textKind = "message", detail = "Typed reply" } } })) == "Typed reply", "Typed messages take precedence over retained evidence wrappers");
        const string fragments = """{"timeline":[{"textKind":"message","textDelta":true,"attemptId":"a01","detail":"No, I didn"},{"textKind":"message","textDelta":true,"attemptId":"a01","detail":"'t change anyth"},{"textKind":"message","textDelta":true,"attemptId":"a01","detail":"ing.\n\nNext paragraph."}]}""";
        Check(Output(fragments) == "No, I didn't change anything.\n\nNext paragraph.", "Message fragments join verbatim without breaking words or paragraphs");
        Check(Output("""{"primaryOutput":{"kind":"answer","text":"Canonical answer"},"timeline":[{"textKind":"message","detail":"Partial"}]}""") == "Canonical answer", "Canonical final output replaces live message text");
        Check(Output("""{"timeline":[{"textKind":"thinking","detail":"private reasoning"},{"title":"Tool result","detail":"tool output"},{"textKind":"message","detail":"Public reply"}]}""") == "Public reply", "Only typed assistant messages become conversation prose");
        Check(Output("""{"timeline":[{"textKind":"message","attemptId":"a01","detail":"First"},{"textKind":"message","attemptId":"a02","detail":"Second"}],"candidates":[{"attemptId":"a02","winner":true}]}""") == "Second", "Competing attempt output is restricted to the declared winner");
        Check(Output("""{"timeline":[{"textKind":"message","textDelta":true,"detail":"Before tool"},{"title":"Tool"},{"textKind":"message","textDelta":true,"detail":"After tool"}]}""") == "Before tool\n\nAfter tool", "Tool boundaries separate message blocks without fragment line breaks");
        Check(model.IsPreview && model.HasConversation, "Preview starts with a selected conversation");
        window.ConnectAsync("http://example.invalid", "fixture-token").GetAwaiter().GetResult();
        Check(model.Ready && model.Status.Contains("no engine requests"), "Preview cannot connect to or mix data from a real engine");
        model.Status = "";
        window.ShowWorkspace(true);
        Check(window.MinWidth >= 1080, "Inspector reserves a usable conversation width");
        window.ShowWorkspace(false);
        Check(window.MinWidth == 820, "Closing inspector restores the compact window minimum");
        var settings = new SettingsWindow(window, "http://127.0.0.1:3210", "fixture-token");
        foreach (var name in new[] { "General", "Routing", "Harnesses", "Connections", "Budget", "Secrets", "Appearance", "Connections" })
        {
            settings.SelectTab(name);
            var content = (FrameworkElement)settings.Content;
            content.Measure(new Size(820, 660)); content.Arrange(new Rect(0, 0, 820, 660)); content.UpdateLayout();
        }
        Check(true, "All seven settings tabs can be opened, including revisiting Connections");
        Appearance.Apply("Light");
        Check(((SolidColorBrush)Application.Current.Resources["Base"]).Color == Color.FromRgb(243, 244, 245), "Light appearance updates shared resources");
        Appearance.Apply("Dark");
        model.NewThread(); model.Project = "No project";
        Check(model.Mode == "Ask" && !model.HasConversation, "Projectless draft defaults to Ask with an empty conversation");
        model.Prompt = "   "; Check(!model.CanSend, "Whitespace cannot submit a preview turn");
        model.Prompt = "Preview interaction test";
        model.AddPreviewTurn();
        Check(model.HasConversation && model.Selected?.TurnCount == 1 && model.PromptEmpty, "First preview message creates a thread and clears the composer");
        Check(model.Turns[0].Answer.Contains("No agent was run"), "Preview output is explicitly disclosed");
        var liveModel = new WorkspaceModel(false) { Prompt = "Do work" };
        var now = DateTimeOffset.Now;
        var older = new ThreadRow("older", "Older", "same name", root: "/one") { CreatedAt = now.AddDays(-40), UpdatedAt = now };
        var newer = new ThreadRow("newer", "Newer", "same name", root: "/two") { CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-2) };
        liveModel.Threads.Add(older); liveModel.Threads.Add(newer);
        Check(ReferenceEquals(liveModel.VisibleThreads.GetItemAt(0), older), "Thread list sorts by last update by default");
        liveModel.DateField = "Created"; liveModel.DateRange = "Last 7 days";
        Check(liveModel.VisibleThreads.Count == 1 && ReferenceEquals(liveModel.VisibleThreads.GetItemAt(0), newer), "Creation date range excludes older threads");
        liveModel.DateRange = "Any time"; liveModel.FilterProject = "/one";
        Check(liveModel.VisibleThreads.Count == 1 && ReferenceEquals(liveModel.VisibleThreads.GetItemAt(0), older), "Project filters distinguish identical folder names by root");
        liveModel.FilterProject = "/missing";
        Check(liveModel.NoVisibleThreads, "Empty filtered results have a visible empty state");
        liveModel.FilterProject = null; liveModel.Threads.Clear();
        var resets = 0;
        ((System.Collections.Specialized.INotifyCollectionChanged)liveModel.VisibleThreads).CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resets++; };
        liveModel.Threads.Add(older); liveModel.Threads.Add(newer);
        Check(resets == 0 && !liveModel.NoVisibleThreads, "Adding threads updates the sorted view incrementally without full resets");
        liveModel.Threads.Clear();
        Check(!liveModel.CanSend, "Offline mode cannot submit a turn");
        liveModel.Ready = true;
        Check(liveModel.CanSend, "Connected mode enables turn submission");
        liveModel.Submitting = true;
        Check(!liveModel.CanSend, "An in-flight submission blocks duplicate clicks");
        liveModel.Submitting = false; liveModel.Loading = true;
        Check(!liveModel.CanSend, "Thread defaults load before another turn can be sent");
        liveModel.Loading = false; liveModel.ActiveRunId = "run-fixture";
        Check(liveModel.CanStop, "A bound live run enables Stop");
        liveModel.ActiveRunId = null;
        Check(!liveModel.CanStop, "A queued turn without a run ID cannot send a run cancellation");
        liveModel.AddPreviewTurn();
        Check(liveModel.Threads.Count == 0, "Preview helper cannot fabricate live turns");
        return string.Join(Environment.NewLine, passed) + $"\n{passed.Count} UI checks passed.\n";

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("UI check failed: " + name);
            passed.Add("PASS " + name);
        }
    }
}
