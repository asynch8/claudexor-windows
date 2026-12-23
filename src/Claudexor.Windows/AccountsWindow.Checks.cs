using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using Claudexor.Client;

namespace Claudexor.Windows;

public sealed partial class AccountsWindow
{
    internal static async Task<string> RunChecksAsync()
    {
        var checks = new List<string>(); var starts = 0; var inputs = 0; var count = 0; var quotaRefreshes = 0;
        var profile = new AccountProfile("work", "claude", "Work", "config_dir_login", true);
        string Job() => """{"jobId":"login-1","harness":"claude","profileId":"work","action":"login","state":"STATE","phase":"PHASE","message":"Daemon login status"}""".Replace("STATE", inputs > 0 ? "succeeded" : "waiting_for_input").Replace("PHASE", inputs > 0 ? "completed" : "awaiting_user");
        int doctorReads = 0, profileReads = 0;
        using var client = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new AccountHandler(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/v2/harnesses") doctorReads++;
            if (path == "/v2/credential-profiles") profileReads++;
            string body;
            if (path == "/v2/quota")
            {
                if (request.Method == HttpMethod.Post) quotaRefreshes++;
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"snapshots":[{"subject":{"harness":"claude","credential_route":"vendor_native","subject_id":"work","plan_label":"Pro"},"constraints":[{"id":"weekly","label":"Weekly","used_ratio":0.37,"resets_at":"2026-10-15T12:00:00Z"},{"id":"session","label":"Session","used_ratio":null,"resets_at":null}],"source":"claude_oauth_usage","freshness":"stale","observed_at":"2026-10-09T12:00:00Z"},{"subject":{"harness":"claude","credential_route":"vendor_native","subject_id":"other"},"constraints":[{"id":"weekly","label":"Weekly","used_ratio":0.99}],"source":"claude_oauth_usage","freshness":"fresh","observed_at":"2026-10-09T12:00:00Z"}]}""", Encoding.UTF8, "application/json") };
            }
            if (path == "/v2/harnesses") return new(HttpStatusCode.OK) { Content = new StringContent("""{"harnesses":[{"id":"claude","status":"unavailable","readiness":[{"kind":"binary","id":"installed","title":"Installed","status":"pass","detail":"Claude installed"}],"setupLogin":{"mode":"in_app"}}]}""", Encoding.UTF8, "application/json") };
            if (path == "/v2/credential-profiles") body = """{"profiles":[{"profile":{"profile_id":"work","harness_id":"claude","display_name":"Work","credential_kind":"config_dir_login","enabled":true},"status":{"availability":"available","verification":"passed","verification_source":"vendor"}}]}""";
            else if (path == "/v2/setup/jobs" && request.Method == HttpMethod.Get) body = "{\"jobs\":[" + (starts > 0 ? Job() : "") + "]}";
            else if (path == "/v2/setup/jobs") { starts++; body = Job(); }
            else if (path.EndsWith("/input"))
            {
                using var submitted = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Check(submitted.RootElement.GetProperty("value").GetString() == "one-time-fixture", "One-time input uses the setup input contract");
                inputs++; body = Job();
            }
            else if (path.EndsWith("/snapshot")) body = "{\"job\":" + Job() + ",\"deviceCode\":{\"flow\":\"oauth_url_input\",\"verificationUrl\":\"https://example.invalid/login\",\"userCode\":\"\"}}";
            else throw new InvalidOperationException("Unexpected account fixture request");
            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        var window = new AccountsWindow(client, entries => count = entries.Length);
        try
        {
            await client.ReadAccountsAsync(); // Sidebar connection
            await window.LoadAccountsAsync();
            await window.LoadAccountsAsync();
            Check(doctorReads == 0 && profileReads == 1 && quotaRefreshes == 0 && !window.add.IsEnabled, "Opening Accounts repeatedly skips doctor, profile probes and quota refresh");
            await window.RefreshAsync(true);
            Check(doctorReads == 1 && profileReads == 2 && quotaRefreshes == 1, "Recheck explicitly refreshes doctor, accounts and quota");
            await window.LoadAccountsAsync();
            Check(doctorReads == 1 && window.readiness is not null, "Reopening Accounts reuses the connection's readiness snapshot");
            Check(count == 1 && window.accounts.Children.Count == 1, "Accounts render daemon registry rows");
            var ownedQuota = Presentation.SubscriptionUsage.ForAccount(window.quota, profile).ToArray();
            var sidebar = Presentation.SubscriptionUsage.Sidebar(window.quota, window.knownAccounts).Single();
            Check(sidebar.Value.Contains("37% used") && sidebar.Value.Contains("Last known"), "Sidebar shows stale usage for the matching profile only");
            Check(Presentation.SubscriptionUsage.Sidebar(null, window.knownAccounts).Single().Percent is null, "Unknown quota does not show an empty usage bar");
            Check(ownedQuota.Length == 1 && ownedQuota[0].Constraints[0].UsedRatio == 0.37, "Quota windows match the exact credential profile, excluding another account");
            var usageText = Presentation.SubscriptionUsage.WindowText(ownedQuota[0].Constraints[0]);
            Check(usageText.Contains("37") && usageText.Contains("63") && usageText.Contains("resets"), "Subscription usage displays used, remaining and reset time separately from cash");
            Check(Presentation.SubscriptionUsage.WindowText(ownedQuota[0].Constraints[1]).Contains("Usage unknown"), "Missing quota usage is not displayed as zero");
            Check(!Presentation.SubscriptionUsage.ForAccount(window.quota, profile with { ProfileId = "absent" }).Any(), "Missing account quota never falls back to another account");
            await window.RefreshQuotaAsync(true); Check(quotaRefreshes == 2, "Explicit quota refresh uses POST /v2/quota");
            var quotaPanel = new System.Windows.Controls.StackPanel(); window.AddSubscriptionUsage(quotaPanel, profile);
            Check(quotaPanel.Children.OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text.Contains("Last known · stale")), "Stale quota readings are disclosed in the account UI");
            var quotaSurface = Ui.Card(quotaPanel);
            quotaSurface.Measure(new Size(580, 280)); quotaSurface.Arrange(new Rect(0, 0, 580, 280)); quotaSurface.UpdateLayout();
            var quotaImage = new System.Windows.Media.Imaging.RenderTargetBitmap(580, 280, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); quotaImage.Render(quotaSurface);
            var quotaEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); quotaEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(quotaImage));
            System.IO.Directory.CreateDirectory("artifacts");
            using (var file = System.IO.File.Create("artifacts/subscription-usage.png")) quotaEncoder.Save(file);
            Check(!window.add.IsEnabled, "An unreported Codex installation disables account creation before login");
            window.add.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (var i = 0; i < 100 && window.operations.CurrentCount == 0; i++) await Task.Delay(20);
            Check(starts == 0 && window.status.Text.Contains("Recheck Harnesses"), "Even a forced setup action rejects missing readiness before starting login");
            window.harness.SelectedItem = "Claude";
            Check(window.add.IsEnabled, "An installed but signed-out harness can add an account");
            await window.LoginAsync(profile); Check(starts == 1 && window.open.IsEnabled && window.submit.IsEnabled, "Claude login displays the sign-in page and one-time input");
            var surface = (FrameworkElement)window.Content;
            surface.Measure(new Size(620, 1000)); surface.Arrange(new Rect(0, 0, 620, 1000)); surface.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(620, 1000, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            System.IO.Directory.CreateDirectory("artifacts");
            using (var file = System.IO.File.Create("artifacts/accounts-login.png")) encoder.Save(file);
            await window.LoginAsync(profile); Check(starts == 1, "Managing an active login resumes it without a duplicate job");
            window.SetDisclosure(new("oauth_url_input", "file:///bad", "")); Check(!window.open.IsEnabled, "Login links cannot launch local files or non-HTTPS schemes");
            await window.SnapshotAsync();
            window.input.Password = "one-time-fixture";
            window.submit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (var i = 0; i < 100 && window.current?.Active == true; i++) await Task.Delay(20);
            Check(inputs == 1 && window.input.Password.Length == 0, "Submitted login input is cleared from the UI");
            Check(window.current?.State == "succeeded" && window.open.Visibility == Visibility.Collapsed, "Terminal login hides transient disclosures and reports daemon success");
        }
        finally { window.Close(); }
        var stored = false; var probed = false; var bootstrap = false;
        using var sheetClient = new GatewayClient("http://127.0.0.1:3210", "fixture-token", new AccountHandler(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = "{}";
            if (path == "/v2/quota") return new(HttpStatusCode.OK) { Content = new StringContent("{\"snapshots\":[]}", Encoding.UTF8, "application/json") };
            if (path == "/v2/harnesses") body = """{"harnesses":[{"id":"claude","status":"unavailable","readiness":[{"kind":"binary","id":"installed","title":"Installed","status":"pass","detail":"Claude Code at C:\\Tools\\claude.exe"},{"kind":"auth","id":"native","title":"Native session","status":"fail","detail":"Not logged in"},{"kind":"auth","id":"key","title":"Stored key","status":"skip","detail":"Not configured (optional API-key fallback)"}],"setupLogin":{"mode":"in_app"}}]}""";
            else if (path == "/v2/credential-profiles")
            {
                Check(request.Method == HttpMethod.Get, "Bootstrap sign-in does not create a named registry account");
                body = "{\"profiles\":[]}";
            }
            else if (path == "/v2/secrets")
            {
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                stored = json.RootElement.GetProperty("name").GetString() == "anthropic" && json.RootElement.GetProperty("value").GetString() == "fixture-key";
                body = "{\"name\":\"anthropic\",\"stored\":true}";
            }
            else if (path.EndsWith("/auth-readiness"))
            {
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                probed = stored && json.RootElement.GetProperty("authRequest").GetString() == "api_key" && json.RootElement.GetProperty("source").GetString() == "api_key_env";
            }
            else if (path == "/v2/setup/jobs" && request.Method == HttpMethod.Get) body = "{\"jobs\":[]}";
            else if (path == "/v2/setup/jobs")
            {
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                bootstrap = !json.RootElement.TryGetProperty("profileId", out _) && json.RootElement.GetProperty("harness").GetString() == "claude";
                body = """{"jobId":"bootstrap","harness":"claude","profileId":"claude-default","action":"login","state":"running","phase":"launching","message":"Starting native login"}""";
            }
            else if (path.EndsWith("/snapshot")) body = """{"job":{"jobId":"bootstrap","harness":"claude","profileId":"claude-default","action":"login","state":"running","phase":"launching","message":"Starting native login"}}""";
            else throw new InvalidOperationException("Unexpected auth sheet request");
            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        var sheet = new AccountsWindow(sheetClient, _ => { }, "claude");
        try
        {
            await sheet.RefreshAsync();
            Check(sheet.signIn.Visibility == Visibility.Visible && sheet.signIn.IsEnabled && sheet.readinessPanel.Children.Count > 0, "Family setup displays readiness and an empty-family Sign in action");
            Check(!sheet.storeKey.IsEnabled && sheet.loginPanel.Visibility == Visibility.Collapsed, "Idle setup hides login controls and disables empty key storage");
            var surface = (FrameworkElement)sheet.Content;
            surface.Measure(new Size(640, 820)); surface.Arrange(new Rect(0, 0, 640, 820)); surface.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 820, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); bitmap.Render(surface);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var file = System.IO.File.Create("artifacts/auth-sheet.png")) encoder.Save(file);
            sheet.secret.Password = "fixture-key"; sheet.storeKey.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (var i = 0; i < 100 && sheet.operations.CurrentCount == 0; i++) await Task.Delay(20);
            Check(stored && probed && sheet.secret.Password.Length == 0, "Store Key uses the managed secret slot, clears the field and probes exact API-key readiness");
            sheet.signIn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (var i = 0; i < 100 && sheet.operations.CurrentCount == 0; i++) await Task.Delay(20);
            Check(bootstrap && sheet.current?.ProfileId == "claude-default" && !sheet.add.IsEnabled, "Sign in adopts the daemon-resolved default profile and blocks duplicate creation during login");
        }
        finally { sheet.Close(); }
        return string.Join(Environment.NewLine, checks) + $"\n{checks.Count} account UI checks passed.\n";
        void Check(bool condition, string title) { if (!condition) throw new InvalidOperationException(title); checks.Add("PASS " + title); }
    }
    private sealed class AccountHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct); }
}
