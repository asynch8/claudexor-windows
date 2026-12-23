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
        return string.Join(Environment.NewLine, passed) + $"\n{passed.Count} execution checks passed.\n";

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Execution check failed: " + name);
            passed.Add("PASS " + name);
        }
        static HttpResponseMessage Response(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class ExecutionHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => callback(request, ct);
    }
}
