using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;
using Claudexor.Client;

namespace Claudexor.Windows;

public partial class MainWindow
{
    // In-process acceptance checks use an injected HTTP handler: never a daemon or agent.
    internal static async Task<string> RunExecutionChecksAsync()
    {
        var passed = new List<string>();
        var cleanup = System.Text.Json.JsonSerializer.SerializeToElement(new { state = "failed", error = "Codex app-server process termination could not be confirmed" });
        Check(ShowCleanupWarning(cleanup, "STOCK_OK") && !ShowCleanupWarning(cleanup, " "), "Only show the Codex cleanup warning alongside a real reply");
        Check(!ShowCleanupWarning(System.Text.Json.JsonSerializer.SerializeToElement(new { state = "failed", error = "Authentication failed" }), "Partial answer"), "Other failures keep the failed receipt");
        var turns = 0; var stops = 0;
        var finished = false;
        var eventResponse = new TaskCompletionSource<HttpResponseMessage>();
        var window = new MainWindow();
        window.gateway = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new ExecutionHandler((request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/v2/runs/run-1/events")
            {
                Check(request.Headers.GetValues("Last-Event-ID").Single() == "17", "Live subscription starts after the snapshot cursor");
                return eventResponse.Task.WaitAsync(ct);
            }
            var body = path switch
            {
                "/v2/credential-profiles" => """{"profiles":[{"profile":{"profile_id":"personal","harness_id":"codex","display_name":"Personal","credential_kind":"config_dir_login","enabled":true},"status":{"availability":"available","verification":"passed"}}]}""",
                "/v2/quota" when request.Method == HttpMethod.Get => """{"snapshots":[{"subject":{"harness":"codex","credential_route":"vendor_native","subject_id":"personal"},"constraints":[{"id":"primary","label":"codex primary","used_ratio":0.23}],"freshness":"fresh","observed_at":"2026-12-23T00:00:00Z"}]}""",
                "/v2/threads" => """{"id":"thread-1","state":"active"}""",
                "/v2/threads/thread-1/turns" => Start(),
                "/v2/threads/thread-1" => """{"thread":{"id":"thread-1","mode":"ask","access":"readonly"},"turns":[{"prompt":"Explain","runId":"run-1","run":{"state":"STATE","spendUsd":null}}]}""".Replace("STATE", finished ? "cancelled" : "running"),
                "/v2/runs/run-1" => finished
                    ? """{"summary":{"state":"cancelled"},"lastSeq":17,"primaryOutput":{"text":"Final fixture answer"},"timeline":[{"title":"Read source","detail":"Run fixture"}]}"""
                    : """{"summary":{"state":"running"},"lastSeq":17,"primaryOutput":null,"timeline":[{"title":"Read source","detail":"Run fixture"},{"textKind":"message","textDelta":true,"detail":"Fixture ans"},{"textKind":"message","textDelta":true,"detail":"wer"}]}""",
                "/v2/runs/run-1/control" => Stop(),
                _ => throw new InvalidOperationException("Unexpected fixture route: " + path)
            };
            return Task.FromResult(Response(body));
            string Start() { turns++; return """{"runId":"run-1","jobId":"job-1","runDir":"/fixture"}"""; }
            string Stop() { stops++; return """{"accepted":true}"""; }
        }));
        try
        {
            window.Model.Ready = true; window.Model.Prompt = "Explain";
            window.Model.FilterProject = "/another-project";
            await window.SubmitTurnAsync();
            Check(turns == 1 && window.Model.Threads.Count == 1 && window.Model.PromptEmpty, "First live send creates one thread, submits once and clears the accepted draft");
            // Let asynchronous JSON reads and the UI synchronization context complete.
            await Task.Delay(100);
            Check(window.Model.VisibleThreads.IsEmpty && window.Model.Selected is not null, "A filtered-out new thread opens without resetting sidebar filters");
            Check(window.Model.Turns.Single().Answer == "Fixture answer" && window.Model.Turns.Single().Receipt.Contains("Cost unknown"), "Live conversation assembles timeline fragments when primary output is absent");
            Check(window.Model.CanStop, "A running engine turn exposes Stop");
            var beforeRefresh = window.navigationVersion;
            window.Model.Prompt = "Keep this draft";
            window.Model.FilterProject = null;
            window.ThreadList.SelectedItem = window.Model.Selected;
            Check(window.navigationVersion == beforeRefresh && window.Model.Prompt == "Keep this draft", "Revealing an already loaded thread preserves navigation and draft state");
            var displayedTurn = window.Model.Turns.Single(); displayedTurn.Expanded = true;
            window.Stop_Click(window, new RoutedEventArgs());
            await Task.Delay(100);
            Check(stops == 1, "Stop dispatches the upstream run control request");
            finished = true;
            eventResponse.SetResult(new(HttpStatusCode.OK) { Content = new StringContent("event: end\ndata: {}\n\n", Encoding.UTF8, "text/event-stream") });
            for (var retry = 0; retry < 100 && window.Model.CanStop; retry++) await Task.Delay(30);
            Check(!window.Model.CanStop && window.Model.Turns.Single().Answer == "Final fixture answer", "Terminal SSE triggers a full final snapshot and clears Stop");
            Check(!displayedTurn.CleanupWarning, "Cancellation is not a cleanup failure");
            for (var retry = 0; retry < 50 && window.Model.AccountUsage.Count == 0; retry++) await Task.Delay(20);
            Check(window.Model.AccountUsage.Single().Value == "23% used", "Terminal turn refreshes the subscription sidebar via cached quota");
            Check(window.Model.Turns.Single().Activity.Contains("Read source"), "Engine timeline activity appears in the receipt");
            Check(ReferenceEquals(displayedTurn, window.Model.Turns.Single()) && displayedTurn.Expanded, "Live refresh preserves the turn card and expanded receipt");
        }
        finally { window.Close(); }

        var gate = new TaskCompletionSource<HttpResponseMessage>();
        var writes = 0;
        var navigating = new MainWindow();
        navigating.gateway = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new ExecutionHandler((_, _) => { writes++; return gate.Task; }));
        try
        {
            navigating.Model.Ready = true; navigating.Model.Prompt = "Original draft";
            var pending = navigating.SubmitTurnAsync();
            await navigating.SubmitTurnAsync();
            Check(writes == 1, "A duplicate send during thread creation makes no second request");
            navigating.NewThread_Click(navigating, new RoutedEventArgs());
            navigating.Model.Prompt = "Different draft";
            gate.SetResult(Response("""{"id":"created-after-navigation","state":"active"}"""));
            await pending;
            Check(writes == 1 && navigating.Model.Selected is null && navigating.Model.Prompt == "Different draft", "Navigating during creation preserves the new draft and never submits the old turn");
        }
        finally { navigating.Close(); }

        var preferences = new MainWindow();
        var modeWrites = 0;
        preferences.gateway = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new ExecutionHandler(async (request, ct) =>
        {
            modeWrites++;
            Check(request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/v2/threads/existing/turns", "Mode selection sends no unsupported thread PATCH");
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Check(body.RootElement.GetProperty("mode").GetString() == preferences.Model.Mode.ToLowerInvariant(), "Selected Plan or Agent mode is sent as a turn override");
            return Response("""{"queued":true}""");
        }));
        try
        {
            preferences.Model.Ready = true;
            preferences.Model.Selected = new("existing", "Existing", "project", root: "/project");
            foreach (var mode in new[] { "Plan", "Agent" })
            {
                preferences.SelectTurnMode(mode);
                Check(preferences.Model.Mode == mode, "Existing thread can select " + mode);
                preferences.Model.Prompt = "Continue";
                await preferences.SubmitTurnAsync();
            }
            Check(modeWrites == 2, "Mode changes only write when a turn is sent");
        }
        finally { preferences.Close(); }

        var restore = new MainWindow();
        var restoredAt = DateTimeOffset.Now;
        restore.gateway = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new ExecutionHandler((_, _) => Task.FromResult(Response(System.Text.Json.JsonSerializer.Serialize(new { state = "active", updatedAt = restoredAt })))));
        try
        {
            var old = new Presentation.ThreadRow("restore", "Old thread", "No project") { UpdatedAt = restoredAt.AddDays(-40) };
            restore.Model.Trash.Add(old); restore.Model.DateRange = "Today";
            await restore.MutateThreadAsync(old, "restore");
            Check(old.UpdatedAt == restoredAt && restore.Model.VisibleThreads.Contains(old), "Restore adopts server timestamp before filtering the returned thread");
        }
        finally { restore.Close(); }

        var attaching = new MainWindow();
        var log = new List<string>();
        var failUpload = true;
        var uploaded = Array.Empty<byte>();
        var folder = Path.Combine(Path.GetTempPath(), "claudexor-attach-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var png = Path.Combine(folder, "pixel.png"); var pdf = Path.Combine(folder, "spec.pdf");
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="));
        File.WriteAllText(pdf, "%PDF-1.7");
        attaching.gateway = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new ExecutionHandler(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            log.Add(request.Method.Method + " " + path);
            switch (path)
            {
                case "/v2/harnesses":
                    return Response("""{"harnesses":[{"id":"codex","status":"ok","routableIntents":["explain","implement"],"readiness":[],"manifest":{"capability_profile":{"attachment_inputs":[{"kind":"image","mime_types":["image/png"],"max_bytes":20971520,"max_count":20,"transport":"file_path"}]}}},{"id":"cursor","status":"ok","routableIntents":["explain"],"readiness":[],"manifest":{"capability_profile":{"attachment_inputs":[]}}}]}""");
                case "/v2/uploads":
                    return failUpload ? Response("""{"code":"upload_unavailable"}""", HttpStatusCode.InternalServerError) : Response("""{"uploadId":"upl-1","state":"open","receivedBytes":0,"expectedBytes":1}""", HttpStatusCode.Created);
                case "/v2/uploads/upl-1/bytes":
                    uploaded = await request.Content!.ReadAsByteArrayAsync(ct);
                    // Options edited mid-upload (or by another thread's composer) must not leak into the captured turn.
                    attaching.optionValues["web"] = "Off"; attaching.optionValues["budget"] = "9";
                    return Response($$"""{"uploadId":"upl-1","state":"uploaded","receivedBytes":{{uploaded.Length}},"expectedBytes":{{uploaded.Length}}}""");
                case "/v2/uploads/upl-1/finalize":
                    var digest = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(uploaded));
                    return Response($$"""{"resourceId":"res-1","sha256":"{{digest}}"}""", HttpStatusCode.Created);
                case "/v2/threads": return Response("""{"id":"attached","state":"active"}""");
                case "/v2/threads/attached/turns":
                    using (var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                    {
                        Check(body.RootElement.GetProperty("attachments").EnumerateArray().Single().GetProperty("resourceId").GetString() == "res-1", "The turn references the finalized resource, never a path or bytes");
                        Check(body.RootElement.GetProperty("web").GetString() == "auto" && !body.RootElement.TryGetProperty("paidBudget", out _), "Adding resources keeps the turn captured at Send instead of re-reading options");
                    }
                    return Response("""{"jobId":"job-1","state":"queued"}""");
                case "/v2/threads/attached": return Response("""{"thread":{"id":"attached","mode":"ask"},"turns":[]}""");
                default: throw new InvalidOperationException("Unexpected fixture route: " + path);
            }
        }));
        try
        {
            attaching.Model.Ready = true;
            Check(!attaching.Model.CanAttach && attaching.Model.AttachHelp.Contains("not loaded"), "Attach stays disabled with a reason until harness manifests load");
            // Mirrors ConnectAsync; Settings → Harnesses then reads the snapshot directly, bypassing the composer.
            attaching.gateway!.HarnessesChanged += attaching.OnHarnessesChanged;
            var attachNotified = false;
            attaching.Model.PropertyChanged += (_, e) => attachNotified |= e.PropertyName == nameof(attaching.Model.CanAttach);
            await attaching.gateway.ReadHarnessesAsync();
            for (var retry = 0; retry < 50 && !attachNotified; retry++) await Task.Delay(20);
            Check(attachNotified && attaching.Model.CanAttach, "Any harness snapshot read (including Settings recheck) refreshes and enables Attach");

            var connection = attaching.Model.BeginAttachments(new object());
            attaching.Model.FinishAttachments(connection, new([new("image", "image/png", "stale.png", [1])], []), attaching.gateway);
            Check(!attaching.Model.HasAttachments && !attaching.Model.PreparingAttachments, "A reconnect discards results admitted against the previous engine and releases Send");

            var lease = attaching.Model.BeginAttachments(attaching.gateway);
            Check(!attaching.Model.CanSend && attaching.Model.AttachmentBlocker!.Contains("Wait"), "Preparation blocks Send");
            attaching.Model.Selected = new("elsewhere", "Elsewhere", "No project");
            attaching.Model.Selected = null;
            attaching.Model.FinishAttachments(lease, new([new("image", "image/png", "late.png", [1])], []), attaching.gateway);
            Check(!attaching.Model.HasAttachments && !attaching.Model.PreparingAttachments, "A thread switch (even back again) discards late preparation results");

            await attaching.StageAttachmentsAsync([AttachmentSource.File(png), AttachmentSource.File(pdf)]);
            var chip = attaching.Model.Attachments.Single();
            Check(chip.Name == "pixel.png" && chip.Thumbnail is not null && attaching.Model.AttachmentMessage!.Contains("spec.pdf"), "Picked image is staged with a preview; an undeclared PDF is skipped with a reason");

            attaching.optionValues["pool:Auto"] = "False"; attaching.optionValues["pool:Claude"] = "False"; attaching.optionValues["pool:OpenCode"] = "False";
            attaching.Model.RefreshAttachments();
            attaching.Model.Prompt = "Describe this image";
            Check(!attaching.Model.CanSend && attaching.Model.AttachmentBlocker!.Contains("cursor"), "An explicit pool with an incompatible lane refuses Send");
            attaching.optionValues.Clear(); attaching.Model.RefreshAttachments();
            Check(attaching.Model.CanSend, "Auto admits the image through the compatible lane");

            await attaching.SubmitTurnAsync();
            Check(!log.Contains("POST /v2/threads") && attaching.Model.Prompt == "Describe this image" && attaching.Model.HasAttachments
                && attaching.Model.Status.Contains("Attachment upload failed"), "A failed upload keeps text and attachments and creates no thread");

            failUpload = false; log.Clear();
            await attaching.SubmitTurnAsync();
            Check(string.Join(",", log.Where(entry => !entry.StartsWith("GET", StringComparison.Ordinal))) == "POST /v2/uploads,PUT /v2/uploads/upl-1/bytes,POST /v2/uploads/upl-1/finalize,POST /v2/threads,POST /v2/threads/attached/turns", "Upload completes before the thread and turn are created");
            Check(!attaching.Model.HasAttachments && attaching.Model.PromptEmpty, "An accepted turn clears its text and attachments");
        }
        finally { attaching.Close(); Directory.Delete(folder, true); }
        return string.Join(Environment.NewLine, passed) + $"\n{passed.Count} execution checks passed.\n";

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Execution check failed: " + name);
            passed.Add("PASS " + name);
        }
        static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class ExecutionHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => callback(request, ct);
    }
}
