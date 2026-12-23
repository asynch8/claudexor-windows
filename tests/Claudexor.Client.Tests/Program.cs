using System.Net;
using System.Text;
using System.Text.Json;
using Claudexor.Client;

if (args is ["--stock-smoke"])
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    var ct = timeout.Token;
    var (address, token) = await LocalDaemonDiscovery.ReadAsync(ct);
    using var gateway = new GatewayClient(address, token);
    await gateway.ConnectAsync(ct);
    Console.WriteLine("PASS daemon discovery and handshake");
    await gateway.ReadThreadsAsync(ct);
    Console.WriteLine("PASS threads");
    await gateway.ReadAccountsAsync(ct);
    Console.WriteLine("PASS accounts");
    await gateway.ReadQuotaAsync(ct: ct);
    Console.WriteLine("PASS subscription quota");
    await gateway.ReadHarnessesAsync(ct: ct);
    Console.WriteLine("PASS harness readiness");
    return 0;
}

// Dependency-free contract tests. Exit nonzero on any failed assertion.
var tests = new (string Name, Func<Task> Run)[]
{
    ("missing CLI blocks setup before any account or login mutation", async () =>
    {
        var reads = 0;
        using var client = Client((request, _) =>
        {
            Equal(HttpMethod.Get, request.Method); Equal("/v2/harnesses?fresh=true", request.RequestUri!.PathAndQuery); reads++;
            return Task.FromResult(Json("""{"harnesses":[{"id":"codex","status":"unavailable","readiness":[{"kind":"binary","id":"installed","title":"Installed","status":"fail","detail":"Codex is not installed on the daemon host."}],"setupLogin":null}]}"""));
        });
        await Throws<GatewayException>(() => client.RequireLoginReadinessAsync("codex"), "not installed"); Equal(1, reads);
    }),
    ("login readiness distinguishes installation from authentication and rejects unsupported transport", () =>
    {
        var installed = new[] { new ReadinessCheck("binary", "installed", "Installed", "pass", "present") };
        var login = JsonSerializer.Deserialize<JsonElement>("""{"mode":"in_app"}""");
        Check(new HarnessReadiness("codex", "unavailable", [], installed, login).CanStartLogin);
        Check(!new HarnessReadiness("codex", "ok", ["ask"], [], login).CanStartLogin);
        Check(!new HarnessReadiness("codex", "ok", ["ask"], installed, null).CanStartLogin);
        Check(!new HarnessReadiness("codex", "ok", ["ask"], installed, JsonSerializer.Deserialize<JsonElement>("""{"mode":"external_terminal"}""")).CanStartLogin);
        return Task.CompletedTask;
    }),
    ("account registration and login target the exact upstream profile", async () =>
    {
        var calls = 0;
        const string entry = """{"profile":{"profile_id":"personal","harness_id":"codex","display_name":"Personal","credential_kind":"config_dir_login","enabled":true},"status":{"availability":"unavailable","verification":"not_run","verification_source":"local_store"}}""";
        using var client = Client(async (request, ct) =>
        {
            calls++;
            if (calls == 1) return Json("{\"profiles\":[" + entry + "]}");
            Check(request.Headers.Contains("Idempotency-Key"));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            if (calls == 2) { Equal("/v2/credential-profiles", request.RequestUri!.AbsolutePath); Equal("personal", body.RootElement.GetProperty("profileId").GetString()!); return Json(entry); }
            Equal("/v2/setup/jobs", request.RequestUri!.AbsolutePath);
            Equal("personal", body.RootElement.GetProperty("profileId").GetString()!);
            Equal("subscription", body.RootElement.GetProperty("authRequest").GetString()!);
            Equal("device_auth", body.RootElement.GetProperty("loginFlow").GetString()!);
            return Json("""{"jobId":"login-1","harness":"codex","profileId":"personal","action":"login","state":"queued","phase":"preparing","message":"Starting"}""");
        });
        var accounts = await client.ReadAccountsAsync(); Equal("personal", accounts.Profiles.Single().Profile.ProfileId);
        var created = await client.CreateAccountAsync("codex", "personal", "Personal");
        var job = await client.StartLoginAsync(created.Profile); Check(job.Active);
        await Throws<GatewayException>(() => client.CreateAccountAsync("codex", "../invalid", "Invalid")); Equal(3, calls);
    }),
    ("login snapshots reject mismatched jobs and suppress terminal sign-in disclosure", async () =>
    {
        using var client = Client((_, _) => Task.FromResult(Json("""{"job":{"jobId":"login-1","harness":"claude","profileId":"personal","action":"login","state":"succeeded","phase":"completed","message":"Verified"},"deviceCode":{"flow":"oauth_url_input","verificationUrl":"https://example.invalid/login","userCode":"secret"}}""")));
        var snapshot = await client.ReadLoginSnapshotAsync("login-1"); Check(snapshot.DeviceCode is null);
        await Throws<GatewayException>(() => client.ReadLoginSnapshotAsync("different"), "different login job");
    }),
    ("cancelling a run subscription ends a pending connection without retries", async () =>
    {
        var started = new TaskCompletionSource(); var calls = 0;
        using var client = Client(async (_, ct) =>
        {
            calls++; started.SetResult(); await Task.Delay(Timeout.Infinite, ct); return Events("");
        });
        using var cts = new CancellationTokenSource();
        var monitor = client.MonitorRunAsync("r", null, () => throw new Exception("Cancelled stream must not invalidate"), _ => { }, cts.Token);
        await started.Task; cts.Cancel(); await monitor;
        Equal(1, calls);
    }),
    ("SSE parsing preserves delimiters, split UTF-8, multiline data and inherited IDs", () =>
    {
        var parser = new SseParser();
        var frames = new List<SseFrame>();
        foreach (var b in Encoding.UTF8.GetBytes(": heartbeat\r\n\r\nid: 7\r\nevent: text\r\ndata: héj\r\ndata:  next\r\n\r\ndata: tail\n\n"))
            frames.AddRange(parser.Feed(new[] { b }));
        Equal(2, frames.Count); Equal("7", frames[0].Id!);
        Equal("text", frames[0].Event); Equal("héj\n next", frames[0].Data);
        Equal("7", frames[1].Id!); Equal("message", frames[1].Event);
        return Task.CompletedTask;
    }),
    ("SSE parser bounds an unterminated frame", async () =>
    {
        var parser = new SseParser();
        await Throws<GatewayException>(() => Task.FromResult(parser.Feed(new byte[SseParser.MaximumFrameBytes + 1])), "oversized");
    }),
    ("run stream validates framing and resumes with the authenticated protocol cursor", async () =>
    {
        using var client = Client((request, _) =>
        {
            Equal("/v2/runs/run%2Fone/events", request.RequestUri!.AbsolutePath);
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            Equal("9", request.Headers.GetValues("Last-Event-ID").Single());
            Equal("text/event-stream", request.Headers.Accept.Single().MediaType!);
            return Task.FromResult(Events("id: 10\nevent: harness.text\ndata: {\"text\":\"hello\"}\n\nevent: end\ndata: {}\n\n"));
        });
        var events = new List<RunEvent>();
        await foreach (var item in client.StreamRunEventsAsync("run/one", 9)) events.Add(item);
        Equal(1, events.Count); Equal(10L, events[0].Sequence); Equal("hello", events[0].Payload.GetProperty("text").GetString()!);
    }),
    ("unexpected EOF, MIME, missing cursor and malformed payload are not clean completion", async () =>
    {
        foreach (var body in new[] { "", "data: {}\n\n", "id: 1\nevent: run\ndata: not-json\n\n" })
        {
            using var client = Client((_, _) => Task.FromResult(Events(body)));
            await Throws<GatewayException>(async () => { await foreach (var _ in client.StreamRunEventsAsync("r")) { } });
        }
        using var wrongMime = Client((_, _) => Task.FromResult(Json("{}")));
        await Throws<GatewayException>(async () => { await foreach (var _ in wrongMime.StreamRunEventsAsync("r")) { } }, "text/event-stream");
    }),
    ("run monitor resumes after disconnect and deduplicates replay before terminal reconciliation", async () =>
    {
        var calls = 0; var invalidations = 0;
        using var client = Client((request, _) =>
        {
            if (++calls == 1) return Task.FromResult(Events("id: 5\nevent: run\ndata: {}\n\n"));
            Equal("5", request.Headers.GetValues("Last-Event-ID").Single());
            return Task.FromResult(Events("id: 5\nevent: run\ndata: {}\n\nid: 6\nevent: run\ndata: {}\n\nevent: end\ndata: {}\n\n"));
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await client.MonitorRunAsync("r", null, () => invalidations++, _ => { }, timeout.Token);
        Check(!timeout.IsCancellationRequested); Equal(2, calls); Equal(4, invalidations);
    }),
    ("full-access trust refusal is distinguished from authentication failure", async () =>
    {
        using var client = Client((_, _) => Task.FromResult(Json("""{"code":"trust_full_access_required","message":"fixture-token"}""", HttpStatusCode.Forbidden)));
        var error = await Throws<GatewayException>(() => client.SendTurnAsync("t", new { prompt = "x" }), "trust grant");
        Check(!error.Message.Contains("fixture-token"));
    }),
    ("turn options match upstream enums and finite budget without broadening Ask", () =>
    {
        var options = new Dictionary<string, string> { ["auth"] = "API key", ["budget"] = "0.25", ["strategy"] = "Best-of", ["Browser"] = "True", ["web"] = "Off" };
        var ask = TurnOptions.Build("Explain", "ask", null, "readonly", options);
        Equal("api_key", (string)ask["authPreference"]);
        Equal("off", (string)ask["web"]);
        Check(!ask.ContainsKey("n") && !ask.ContainsKey("browser") && !ask.ContainsKey("primaryHarness"));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(ask));
        Equal("finite", json.RootElement.GetProperty("paidBudget").GetProperty("kind").GetString()!);
        Equal(0.25, json.RootElement.GetProperty("paidBudget").GetProperty("maxUsd").GetDouble());
        var agent = TurnOptions.Build("Implement", "agent", "codex", "workspace_write", options);
        Equal(2, (int)agent["n"]); Equal(true, (bool)agent["browser"]);
        Equal("codex", (string)agent["primaryHarness"]);
        return Task.CompletedTask;
    }),
    ("invalid budgets and an empty explicit pool fail before submission", async () =>
    {
        foreach (var value in new[] { "-1", "NaN", "Infinity", "1,000", "garbage" })
            await Throws<GatewayException>(() => Task.FromResult(TurnOptions.Build("x", "ask", null, "readonly", new Dictionary<string, string> { ["budget"] = value })));
        var pool = new Dictionary<string, string> { ["pool:Auto"] = "False", ["pool:Codex"] = "False", ["pool:Claude"] = "False", ["pool:Cursor"] = "False", ["pool:OpenCode"] = "False" };
        await Throws<GatewayException>(() => Task.FromResult(TurnOptions.Build("x", "ask", null, "readonly", pool)), "at least one");
    }),
    ("create, queued send and cancellation use authenticated idempotent upstream routes", async () =>
    {
        var keys = new HashSet<string>();
        var calls = 0;
        using var client = Client(async (request, ct) =>
        {
            Equal(HttpMethod.Post, request.Method);
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            var key = request.Headers.GetValues("Idempotency-Key").Single();
            Check(Guid.TryParse(key, out _) && keys.Add(key));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            switch (++calls)
            {
                case 1:
                    Equal("/v2/threads", request.RequestUri!.AbsolutePath);
                    Equal("/remote/project", body.RootElement.GetProperty("scope").GetProperty("root").GetString()!);
                    return Json("""{"id":"thread-1","state":"active"}""");
                case 2:
                    Equal("/v2/threads/thread-1/turns", request.RequestUri!.AbsolutePath);
                    Equal("Explain", body.RootElement.GetProperty("prompt").GetString()!);
                    return Json("""{"jobId":"job-1","state":"queued"}""", HttpStatusCode.Accepted);
                default:
                    Equal("/v2/runs/run%2F1/control", request.RequestUri!.AbsolutePath);
                    Equal("cancel", body.RootElement.GetProperty("control").GetProperty("kind").GetString()!);
                    return Json("""{"accepted":true}""");
            }
        });
        await client.CreateThreadAsync(new { scope = new { kind = "project", root = "/remote/project", context = "auto" } });
        var queued = await client.SendTurnAsync("thread-1", new { prompt = "Explain", mode = "ask" });
        Equal("queued", queued.GetProperty("state").GetString()!);
        Check(!queued.TryGetProperty("runId", out _));
        await client.CancelRunAsync("run/1");
        Equal(3, calls);
    }),
    ("thread lifecycle changes preserve explicit null patches and server state", async () =>
    {
        var calls = 0;
        using var client = Client(async (request, ct) =>
        {
            if (++calls == 1)
            {
                Equal(HttpMethod.Patch, request.Method);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Equal(JsonValueKind.Null, body.RootElement.GetProperty("primaryHarness").ValueKind);
                return Json("""{"id":"t","state":"closed"}""");
            }
            Equal(HttpMethod.Post, request.Method);
            Check(request.Headers.Contains("Idempotency-Key"));
            Equal(calls == 2 ? "/v2/threads/t/trash" : "/v2/threads/t/restore", request.RequestUri!.AbsolutePath);
            return Json("""{"id":"t","state":"closed"}""");
        });
        var updated = await client.UpdateThreadAsync("t", new { primaryHarness = (string?)null });
        Equal("closed", updated.GetProperty("state").GetString()!);
        await client.TrashThreadAsync("t"); await client.RestoreThreadAsync("t");
        Equal(3, calls);
    }),
    ("project registration sends an authenticated idempotent root and validates the reply", async () =>
    {
        var calls = 0;
        using var client = Client(async (request, ct) =>
        {
            calls++;
            Equal(HttpMethod.Post, request.Method);
            Equal("/v2/projects", request.RequestUri!.AbsolutePath);
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            Check(Guid.TryParse(request.Headers.GetValues("Idempotency-Key").Single(), out _));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Equal("/home/user/my project", body.RootElement.GetProperty("root").GetString()!);
            return Json(calls == 1 ? """{"id":"p1","root":"/home/user/my project"}""" : """{"id":"","root":""}""");
        });
        await Throws<GatewayException>(() => client.RegisterProjectAsync(" "));
        Equal(0, calls);
        Equal("p1", (await client.RegisterProjectAsync(" /home/user/my project ")).Id);
        await Throws<GatewayException>(() => client.RegisterProjectAsync("/home/user/my project"), "invalid project registration");
        Equal(2, calls);
    }),
    ("health, handshake and projects use the upstream wire contract", async () =>
    {
        var paths = new List<string>();
        using var client = Client(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            paths.Add(path);
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            if (path == "/healthz")
            {
                Equal(HttpMethod.Get, request.Method);
                Check(!request.Headers.Contains("X-Claudexor-Protocol-Major"));
                return Json("""{"ok":true}""");
            }
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            if (path == "/v2/handshake")
            {
                Equal(HttpMethod.Post, request.Method);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Equal(3, body.RootElement.GetProperty("protocolMajor").GetInt32());
                Equal("claudexor-windows", body.RootElement.GetProperty("client").GetString()!);
                return Json("""{"protocolMajor":3,"compatible":true,"engine":{"version":"3.22.0","sha":"fixture","entry":"/engine.js"},"servingMode":"normal"}""");
            }
            Equal(HttpMethod.Get, request.Method);
            return Json("""{"projects":[{"id":"project-1","root":"/home/user/my-project","schemaVersion":1}]}""");
        });
        var result = await client.ConnectAsync();
        Equal("/healthz,/v2/handshake,/v2/projects", string.Join(',', paths));
        Equal("3.22.0", result.Handshake.Engine!.Version!);
        Equal("my-project", result.Projects.Single().Name);
    }),
    ("recovery-only does not request product routes", async () =>
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(++calls == 1
            ? Json("""{"ok":true}""")
            : Json("""{"protocolMajor":3,"compatible":true,"servingMode":"recovery_only"}""")));
        var result = await client.ConnectAsync();
        Check(result.RecoveryOnly);
        Equal(2, calls);
        Equal(0, result.Projects.Count);
    }),
    ("wrong protocol prevents project loading", async () =>
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(++calls == 1
            ? Json("""{"ok":true}""") : Json("""{"protocolMajor":4,"compatible":true}""")));
        await Throws<GatewayException>(() => client.ConnectAsync(), "incompatible");
        Equal(2, calls);
    }),
    ("negative compatibility prevents project loading", async () =>
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(++calls == 1
            ? Json("""{"ok":true}""") : Json("""{"protocolMajor":3,"compatible":false}""")));
        await Throws<GatewayException>(() => client.ConnectAsync(), "incompatible");
        Equal(2, calls);
    }),
    ("authentication failures do not echo a response body", async () =>
    {
        using var client = Client((_, _) => Task.FromResult(Json("fixture-token", HttpStatusCode.Unauthorized)));
        var error = await Throws<GatewayException>(() => client.ConnectAsync(), "Authentication failed");
        Check(!error.Message.Contains("fixture-token"));
    }),
    ("malformed JSON reports a protocol error", async () =>
    {
        using var client = Client((_, _) => Task.FromResult(Json("<html>wrong service</html>")));
        await Throws<GatewayException>(() => client.ConnectAsync(), "unexpected response");
    }),
    ("missing project array is not reported as an empty list", async () =>
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(Json(++calls switch
        {
            1 => """{"ok":true}""",
            2 => """{"protocolMajor":3,"compatible":true}""",
            _ => "{}"
        })));
        await Throws<GatewayException>(() => client.ConnectAsync(), "invalid project list");
    }),
    ("cancellation interrupts a pending request", async () =>
    {
        using var cts = new CancellationTokenSource();
        using var client = Client(async (_, ct) =>
        {
            cts.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return Json("{}");
        });
        await Throws<OperationCanceledException>(() => client.ConnectAsync(cts.Token));
    }),
    ("addresses are restricted to loopback origins", async () =>
    {
        foreach (var value in new[] { "https://example.com", "http://127.0.0.1/v2", "file:///tmp/test",
            "http://user:pass@localhost", "http://localhost?token=secret", "http://localhost/#fragment" })
            await Throws<GatewayException>(() => Task.FromResult(GatewayClient.ValidateAddress(value)));
        foreach (var value in new[] { "http://127.0.0.1:1234", "http://localhost:4567/", "http://[::1]:1234" })
            Check(GatewayClient.ValidateAddress(value).IsLoopback);
    }),
    ("local discovery uses the configured root and sibling token", async () =>
    {
        var previous = Environment.GetEnvironmentVariable("CLAUDEXOR_CONFIG_DIR");
        var directory = Path.Combine(Path.GetTempPath(), "claudexor-client-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Environment.SetEnvironmentVariable("CLAUDEXOR_CONFIG_DIR", directory);
            await Throws<GatewayException>(() => LocalDaemonDiscovery.ReadAsync(), "No local daemon");
            Directory.CreateDirectory(Path.Combine(directory, "daemon"));
            var pointer = Path.Combine(directory, "daemon", "control-api.json");
            await File.WriteAllTextAsync(pointer, """{"host":"127.0.0.1","port":3210,"tokenPath":"ignore-me"}""");
            await File.WriteAllTextAsync(Path.Combine(directory, "daemon", "token"), "fixture-token\n");
            var result = await LocalDaemonDiscovery.ReadAsync();
            Equal("http://127.0.0.1:3210/", result.Address);
            Equal("fixture-token", result.Token);
            await File.WriteAllTextAsync(pointer, "{}");
            await Throws<GatewayException>(() => LocalDaemonDiscovery.ReadAsync(), "invalid");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDEXOR_CONFIG_DIR", previous);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }),
    ("thread browsing preserves the protocol and encodes resource identities", async () =>
    {
        var paths = new List<string>();
        using var client = Client((request, _) =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            Equal(HttpMethod.Get, request.Method);
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            return Task.FromResult(Json("{}"));
        });
        await client.ReadThreadsAsync();
        await client.ReadThreadAsync("thread/with?reserved");
        await client.ReadRunAsync("run#one");
        Equal("/v2/threads,/v2/threads/thread%2Fwith%3Freserved,/v2/runs/run%23one", string.Join(',', paths));
    }),
    ("attachment manifests project finite declarations and drop malformed ones", () =>
    {
        var inputs = AttachmentInput.Parse(Manifest("""
            {"kind":"image","mime_types":["image/png",""],"max_bytes":5242880,"max_count":20,"transport":"base64_stream"},
            {"kind":"file","mime_types":["text/plain"],"max_bytes":1048576,"max_count":10,"transport":"text_inline"},
            {"kind":"audio","mime_types":["audio/wav"],"max_bytes":1,"max_count":1,"transport":"file_path"},
            {"kind":"image","mime_types":["image/png"],"max_bytes":0,"max_count":1,"transport":"file_path"},
            {"kind":"image","mime_types":["image/png"],"max_bytes":1.5,"max_count":1,"transport":"file_path"},
            {"kind":"image","mime_types":["image/png"],"max_bytes":10,"max_count":1,"transport":""},
            {"kind":"image","mime_types":[],"max_bytes":10,"max_count":1,"transport":"file_path"},
            {"kind":"image","max_bytes":10,"max_count":1,"transport":"file_path"}
            """));
        Equal(2, inputs.Length);
        Equal("image/png", inputs[0].MimeTypes.Single()); Equal(5242880L, inputs[0].MaxBytes); Equal(10, inputs[1].MaxCount);
        Equal(0, AttachmentInput.Parse(null).Length);
        Equal(0, AttachmentInput.Parse(JsonSerializer.Deserialize<JsonElement>("""{"capability_profile":{}}""")).Length);
        return Task.CompletedTask;
    }),
    ("attachment lanes keep explicit pools and drop unavailable Auto candidates", () =>
    {
        var snapshot = new HarnessSnapshot([
            new("codex", "ok", ["explain", "implement"], [], null, Manifest(ImageInput)),
            new("claude", "ok", ["explain"], [], null, Manifest(ImageInput)),
            new("cursor", "ok", ["implement"], [], null, Manifest(""))], null);
        Equal("codex,cursor", string.Join(',', AttachmentAdmission.Lanes(snapshot, "implement", null).Select(l => l.Id)));
        var explicitLanes = AttachmentAdmission.Lanes(snapshot, "implement", ["claude", "opencode"]);
        Equal("claude,opencode", string.Join(',', explicitLanes.Select(l => l.Id)));
        Check(explicitLanes.All(l => l.Id == "claude" ? l.Inputs.Length == 1 : l.Inputs.Length == 0));
        Check(AttachmentAdmission.FilesAllowed(AttachmentAdmission.Lanes(snapshot, "implement", null), false));
        Check(!AttachmentAdmission.FilesAllowed(explicitLanes, true));
        Check(!AttachmentAdmission.FilesAllowed([], false));
        Equal("create_from_scratch", AttachmentAdmission.RequiredIntent("agent", "Create"));
        Equal("explain", AttachmentAdmission.RequiredIntent("ask", "Create"));
        return Task.CompletedTask;
    }),
    ("attachment admission refuses explicit pools, degrades Auto and types size and count limits", () =>
    {
        var image = new AttachmentLane("codex", AttachmentInput.Parse(Manifest(ImageInput)));
        var none = new AttachmentLane("cursor", []);
        var png = new AttachmentDescriptor("image", "image/png", "a.png", 100);
        var mixedExplicit = AttachmentAdmission.Resolve(true, [png], [image, none]);
        Check(!mixedExplicit.CanSend && mixedExplicit.Message!.Contains("cursor") && mixedExplicit.AdmittedLaneIds.Length == 0);
        var mixedAuto = AttachmentAdmission.Resolve(false, [png], [image, none, image]);
        Equal("degraded", mixedAuto.Outcome); Equal("codex", mixedAuto.AdmittedLaneIds.Single()); Check(mixedAuto.Message!.Contains("omit"));
        Check(!AttachmentAdmission.Resolve(false, [png], []).CanSend);
        Equal("admitted", AttachmentAdmission.Resolve(false, [], []).Outcome);
        var oversized = AttachmentAdmission.Resolve(false, [png with { SizeBytes = 20 * 1024 * 1024 + 1 }], [image]);
        Check(!oversized.CanSend && oversized.RefusalMessage.Contains("limits image/png to 20 MB"));
        var counted = AttachmentAdmission.Resolve(false, [.. Enumerable.Repeat(png, 21)], [image]);
        Check(!counted.CanSend && counted.RefusalMessage.Contains("at most 20"));
        var pdf = AttachmentAdmission.Resolve(false, [new("file", "application/pdf", "a.pdf", 1)], [image]);
        Check(!pdf.CanSend && pdf.RefusalMessage.Contains("does not accept file application/pdf"));
        return Task.CompletedTask;
    }),
    ("attachment staging admits metadata before reading and accumulates selected files", () =>
    {
        var lanes = new[] { new AttachmentLane("codex", [new("image", ["image/png"], 10, 2, "file_path")]) };
        var reads = new List<string>();
        Stream Open(string path) => new ProbeStream(path switch { "big.png" => 11, _ => 4 }, () => reads.Add(path));
        var result = AttachmentStager.Stage([AttachmentSource.File("big.png"), AttachmentSource.File("note.pdf"), AttachmentSource.File("a.png"), AttachmentSource.File("b.png"), AttachmentSource.File("c.png")],
            [], false, lanes, open: Open);
        Equal("a.png,b.png", string.Join(',', result.Attachments.Select(a => a.Name)));
        Equal("a.png,b.png", string.Join(',', reads));
        Check(result.Notice!.Contains("big.png") && result.Notice.Contains("note.pdf") && result.Notice.Contains("c.png: codex accepts at most 2"));
        var existing = AttachmentStager.Stage([AttachmentSource.File("a.png")], [new("image", "image/png", "old.png", 1), new("image", "image/png", "old2.png", 1)], false, lanes, open: Open);
        Check(existing.Attachments.Length == 0 && existing.Notice!.Contains("at most 2"));
        var pasted = AttachmentStager.Stage([AttachmentSource.PastedImage([1, 2, 3])], [], false, lanes, open: _ => throw new Exception("Pasted bytes are not reopened."));
        Equal(3, pasted.Attachments.Single().Data.Length);
        return Task.CompletedTask;
    }),
    ("attachment staging rejects files that change under the read, folders and missing files", () =>
    {
        var lanes = new[] { new AttachmentLane("claude", [new("file", ["text/plain"], 100, 5, "text_inline")]) };
        var grown = AttachmentStager.Stage([AttachmentSource.File("grown.txt")], [], false, lanes, open: _ => new ProbeStream(4, null, actual: 5));
        var shrunk = AttachmentStager.Stage([AttachmentSource.File("shrunk.txt")], [], false, lanes, open: _ => new ProbeStream(4, null, actual: 3));
        Check(grown.Attachments.Length == 0 && grown.Notice!.Contains("changed while it was being read"));
        Check(shrunk.Attachments.Length == 0 && shrunk.Notice!.Contains("changed while it was being read"));
        var directory = Path.Combine(Path.GetTempPath(), "claudexor-attach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, "notes.txt");
            File.WriteAllText(file, "hello");
            var real = AttachmentStager.Stage([AttachmentSource.File(file), AttachmentSource.File(directory), AttachmentSource.File(Path.Combine(directory, "missing.txt"))], [], false, lanes);
            Equal("hello", Encoding.UTF8.GetString(real.Attachments.Single().Data));
            Check(real.Notice!.Contains("folders cannot be attached") && real.Notice.Contains("missing.txt: it no longer exists"));
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Check(AttachmentStager.Stage([AttachmentSource.File(file)], [], false, lanes).Notice!.Contains("another program is writing"));
        }
        finally { Directory.Delete(directory, true); }
        var parallel = AttachmentStager.Revalidate(new([new("file", "text/plain", "late.txt", [1])], []), [.. Enumerable.Repeat(new AttachmentDescriptor("file", "text/plain", "x", 1), 5)], false, lanes);
        Check(parallel.Attachments.Length == 0 && parallel.Notice!.Contains("late.txt"));
        return Task.CompletedTask;
    }),
    ("attachment upload creates, writes exact bytes and finalizes against SHA-256", async () =>
    {
        var steps = new List<string>();
        byte[] payload = [0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF];
        var expected = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload));
        using var client = Client(async (request, ct) =>
        {
            Equal("Bearer fixture-token", request.Headers.Authorization!.ToString());
            Equal("3", request.Headers.GetValues("X-Claudexor-Protocol-Major").Single());
            var path = request.RequestUri!.AbsolutePath;
            steps.Add(request.Method + " " + path);
            switch (path)
            {
                case "/v2/uploads":
                    Check(Guid.TryParse(request.Headers.GetValues("Idempotency-Key").Single(), out _));
                    using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                    {
                        Equal("image", body.RootElement.GetProperty("kind").GetString()!);
                        Equal("image/png", body.RootElement.GetProperty("mime").GetString()!);
                        Equal("shot.png", body.RootElement.GetProperty("name").GetString()!);
                        Equal(6, body.RootElement.GetProperty("sizeBytes").GetInt32());
                    }
                    return Json("""{"uploadId":"upl/1","state":"open","receivedBytes":0,"expectedBytes":6}""", HttpStatusCode.Created);
                case "/v2/uploads/upl%2F1/bytes":
                    Equal(HttpMethod.Put, request.Method);
                    Equal("application/octet-stream", request.Content!.Headers.ContentType!.MediaType!);
                    Check((await request.Content.ReadAsByteArrayAsync(ct)).SequenceEqual(payload));
                    return Json("""{"uploadId":"upl/1","state":"uploaded","receivedBytes":6,"expectedBytes":6}""");
                default:
                    Equal("/v2/uploads/upl%2F1/finalize", path);
                    Check(request.Headers.Contains("Idempotency-Key"));
                    using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                        Equal(expected, body.RootElement.GetProperty("expectedSha256").GetString()!);
                    return Json($$"""{"resourceId":"res-1","kind":"image","mime":"image/png","name":"shot.png","sha256":"{{expected}}","sizeBytes":6,"createdAt":"2026-12-23T00:00:00Z","deduplicated":false}""", HttpStatusCode.Created);
            }
        });
        var reference = await client.UploadResourceAsync(new("image", "image/png", "shot.png", payload));
        Equal("res-1", reference.ResourceId);
        Equal("POST /v2/uploads,PUT /v2/uploads/upl%2F1/bytes,POST /v2/uploads/upl%2F1/finalize", string.Join(',', steps));
        var turn = TurnOptions.Build("Look", "ask", null, "readonly", new Dictionary<string, string>(), [reference]);
        using var wire = JsonDocument.Parse(JsonSerializer.Serialize(turn));
        Equal("res-1", wire.RootElement.GetProperty("attachments").EnumerateArray().Single().GetProperty("resourceId").GetString()!);
        Check(!TurnOptions.Build("Look", "ask", null, "readonly", new Dictionary<string, string>(), []).ContainsKey("attachments"));
    }),
    ("attachment upload stops at the first failing step with a typed message", async () =>
    {
        var failures = new (int Step, HttpResponseMessage Response, string Message)[]
        {
            (1, Json("""{"code":"sensitive_resource_rejected","message":"fixture-token"}""", HttpStatusCode.UnprocessableEntity), "sensitive-resource policy"),
            (1, Json("""{"uploadId":"u","state":"open","receivedBytes":0,"expectedBytes":1}"""), "instead of 201"),
            (2, Json("""{"code":"upload_size_exceeded"}""", HttpStatusCode.RequestEntityTooLarge), "grew larger"),
            (2, Json("""{"uploadId":"u","state":"uploaded","receivedBytes":0,"expectedBytes":1}"""), "complete attachment"),
            (3, Json("""{"code":"resource_digest_mismatch"}""", HttpStatusCode.Conflict), "different attachment bytes"),
            (3, Json("""{"resourceId":"r","sha256":"sha256:00"}""", HttpStatusCode.Created), "invalid attachment resource"),
            (3, Json("""{"resourceId":"r"}""", HttpStatusCode.Created), "invalid attachment resource")
        };
        foreach (var (step, response, message) in failures)
        {
            var calls = 0;
            using var client = Client((_, _) => Task.FromResult(++calls == step ? response : calls switch
            {
                1 => Json("""{"uploadId":"u","state":"open","receivedBytes":0,"expectedBytes":1}""", HttpStatusCode.Created),
                2 => Json("""{"uploadId":"u","state":"uploaded","receivedBytes":1,"expectedBytes":1}"""),
                _ => throw new Exception("No request may follow a failed upload step.")
            }));
            var error = await Throws<GatewayException>(() => client.UploadResourcesAsync([new("file", "text/plain", "a.txt", [1]), new("file", "text/plain", "b.txt", [2])]), message);
            Check(!error.Message.Contains("fixture-token")); Equal(step, calls);
        }
    })
};

var failures = 0;
foreach (var (name, run) in tests)
{
    try { await run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL {name}: {ex}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

static JsonElement Manifest(string inputs) => JsonSerializer.Deserialize<JsonElement>("{\"capability_profile\":{\"attachment_inputs\":[" + inputs + "]}}");
static GatewayClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
    => new("http://127.0.0.1:3210", "fixture-token", new StubHandler(callback));
static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
    => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
static HttpResponseMessage Events(string body)
    => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };
static void Check(bool condition) { if (!condition) throw new Exception("Assertion failed."); }
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected '{expected}', got '{actual}'.");
}
static async Task<T> Throws<T>(Func<Task> operation, string? contains = null) where T : Exception
{
    try { await operation(); }
    catch (T ex)
    {
        if (contains is not null) Check(ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase));
        return ex;
    }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static partial class Program
{
    // Upstream codex declaration: images only, 20 MB, 20 per turn.
    const string ImageInput = """{"kind":"image","mime_types":["image/png","image/jpeg","image/gif","image/webp"],"max_bytes":20971520,"max_count":20,"transport":"file_path"}""";
}

/// <summary>Reports its declared length; any read is recorded, and actual content may differ to simulate a concurrent change.</summary>
sealed class ProbeStream(long length, Action? onRead, long? actual = null) : Stream
{
    private long position;
    public override long Length => length;
    public override int Read(byte[] buffer, int offset, int count)
    {
        onRead?.Invoke(); onRead = null;
        var available = (int)Math.Min(count, (actual ?? length) - position);
        if (available <= 0) return 0;
        Array.Fill(buffer, (byte)7, offset, available); position += available; return available;
    }
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Position { get => position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => callback(request, ct);
}
