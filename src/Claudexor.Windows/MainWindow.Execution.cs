using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Claudexor.Client;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public partial class MainWindow
{
    // Mirrors ControlRunState in packages/schema/src/control.ts.
    private static bool IsRunActive(string? state) => state is "queued" or "running";

    private async Task SubmitTurnAsync()
    {
        if (!Model.CanSend || gateway is not { } client) return;
        if (Model.Access == "Unsupported access") { Model.Status = "This thread uses an unsupported access profile. Select a supported access level before sending."; return; }
        var selected = Model.Selected;
        var version = navigationVersion;
        var prompt = Model.Prompt.Trim();
        var mode = Model.Mode.ToLowerInvariant();
        var harness = Model.Harness == "Auto" ? null : Model.Harness.ToLowerInvariant();
        if (harness == "antigravity") harness = "agy";
        var profileId = Model.AccountId;
        var access = Model.Access switch { "Read-only" => "readonly", "Full access" => "full", _ => "workspace_write" };
        Dictionary<string, object> turn;
        try { turn = TurnOptions.Build(prompt, mode, harness, access, optionValues); }
        catch (GatewayException ex) { Model.Status = ex.Message; return; }
        // The submitted attachments are fixed here; later composer edits never join this turn.
        var chips = Model.Attachments.ToArray();
        var attachments = chips.Select(c => c.Attachment).ToArray();
        var project = projects.GetValueOrDefault(Model.Project);
        if (selected is null && Model.HasProject && project is null)
        { Model.Status = "Choose a registered project before sending."; return; }
        Model.Submitting = true;
        var sent = false; var uploading = false;
        try
        {
            if (attachments.Length > 0)
            {
                // Upload before creating a thread, so a failed upload leaves no empty conversation. The target
                // thread was fixed above; switching threads meanwhile cannot redirect the turn.
                Model.Status = attachments.Length == 1 ? "Uploading attachment…" : $"Uploading {attachments.Length} attachments…";
                uploading = true;
                var references = await client.UploadResourcesAsync(attachments, lifetime.Token);
                uploading = false;
                if (!ReferenceEquals(gateway, client))
                { Model.Status = "The engine connection changed during upload. Send again to upload to the current engine."; return; }
                if (Model.Status.StartsWith("Uploading", StringComparison.Ordinal)) Model.Status = "";
                // Options may have changed (or now belong to another thread); keep the turn captured at Send.
                TurnOptions.AddAttachments(turn, references);
            }
            if (selected is null)
            {
                var body = new Dictionary<string, object>
                {
                    ["scope"] = project is null ? new { kind = "none" } : (object)new { kind = "project", root = project.Root, context = "auto" },
                    ["mode"] = mode,
                    ["access"] = access,
                    ["workspace"] = optionValues.GetValueOrDefault("workspace") == "Isolated" ? "isolated" : "in_place"
                };
                if (harness is not null) body["primaryHarness"] = harness;
                if (profileId is not null) body["credentialProfileId"] = profileId;
                var created = await client.CreateThreadAsync(body, lifetime.Token);
                var id = Text(created, "id") ?? throw new GatewayException("The engine did not return a thread ID.");
                var row = new ThreadRow(id, Text(created, "title") ?? prompt[..Math.Min(48, prompt.Length)], FolderName(project?.Root), root: project?.Root)
                { CreatedAt = Timestamp(created, "createdAt"), UpdatedAt = Timestamp(created, "updatedAt") };
                // Retain the created thread even if navigation changed during the request.
                Model.Threads.Insert(0, row);
                if (navigationVersion != version || Model.Selected is not null || !ReferenceEquals(gateway, client))
                { Model.Status = "Thread created. Open it to send your draft."; return; }
                selected = row;
                var currentDraft = Model.Prompt;
                var currentAttachments = Model.Attachments.ToArray();
                Model.Selected = row; Model.Prompt = currentDraft;
                foreach (var chip in currentAttachments) Model.Attachments.Add(chip);
                ThreadList.SelectedItem = row;
                if (!Model.VisibleThreads.Contains(row)) _ = LoadThreadAsync(row);
                NoThreads.Visibility = Visibility.Collapsed;
            }
            if (!ReferenceEquals(gateway, client)) return;
            sent = true;
            var result = await client.SendTurnAsync(selected.Id, turn, lifetime.Token);
            if (!ReferenceEquals(Model.Selected, selected) || !ReferenceEquals(gateway, client)) return;
            if (Model.Prompt.Trim() == prompt) Model.Prompt = "";
            foreach (var chip in chips) Model.Attachments.Remove(chip);
            Model.ActiveRunId = Text(result, "runId");
            Model.Status = Model.ActiveRunId is null ? "Turn queued. Waiting for the engine to start it…" : "Turn submitted.";
            ConversationScroll.ScrollToBottom();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            if (uploading) Model.Status = "Attachment upload failed; the draft and attachments were kept. " + (ex is GatewayException ? ex.Message : "Check the engine connection and send again.");
            else Model.Status = ex is GatewayException ? ex.Message : sent
                ? "The submission response was lost. Check the conversation before sending again; the engine may have accepted this turn."
                : "Could not create the thread. Check the connection and try again.";
        }
        finally { Model.Submitting = false; }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!Model.CanStop || gateway is not { } client || Model.ActiveRunId is not { } id) return;
        try
        {
            await client.CancelRunAsync(id, lifetime.Token);
            if (Model.ActiveRunId == id) Model.Status = "Stop requested. Waiting for the engine to finish cancelling…";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        { Model.Status = "Stop could not be confirmed. " + (ex is GatewayException ? ex.Message : "Check the engine connection."); }
    }
}
