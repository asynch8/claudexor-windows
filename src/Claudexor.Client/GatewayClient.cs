using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Claudexor.Client;

/// <summary>The protocol-3 HTTP boundary shared with Claudexor's macOS client.</summary>
public sealed partial class GatewayClient : IDisposable
{
    public const int ProtocolMajor = 3;
    private readonly HttpClient http;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public GatewayClient(string address, string token, HttpMessageHandler? handler = null)
    {
        var uri = ValidateAddress(address);
        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
            throw new GatewayException("Enter a daemon token without whitespace.");

        http = new HttpClient(handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false
        })
        {
            BaseAddress = uri,
            // Thread enqueue can wait up to 30 seconds before returning a queued result.
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public static Uri ValidateAddress(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/")
            throw new GatewayException("Enter an HTTP address with a host and port, without a path or credentials.");

        // This first client connects to a local daemon or a local SSH/WSL forward.
        var loopback = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
        if (!loopback)
            throw new GatewayException("Use a loopback address (localhost, 127.0.0.1, or ::1). Forward remote daemons to a local port.");
        return uri;
    }

    public async Task<ConnectionSnapshot> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var health = await SendAsync<HealthResponse>(HttpMethod.Get, "healthz", null, cancellationToken);
        if (!health.Ok) throw new GatewayException("The daemon is reachable but is not healthy.");

        var handshake = await SendAsync<HandshakeResponse>(HttpMethod.Post, "v2/handshake",
            new { protocolMajor = ProtocolMajor, client = "claudexor-windows" }, cancellationToken);
        if (handshake.ProtocolMajor != ProtocolMajor || !handshake.Compatible)
            throw new GatewayException("This daemon is incompatible. The Windows client requires control protocol 3.");
        if (handshake.ServingMode == "recovery_only")
            return new(handshake, Array.Empty<RegisteredProject>());
        if (handshake.ServingMode is not (null or "normal"))
            throw new GatewayException("The daemon reported an unsupported serving mode.");

        var response = await SendAsync<ProjectListResponse>(HttpMethod.Get, "v2/projects", null, cancellationToken);
        if (response.Projects is null || response.Projects.Any(p => p is null ||
            string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Root)))
            throw new GatewayException("The daemon returned an invalid project list.");
        return new(handshake, response.Projects);
    }

    public Task<JsonElement> ReadThreadsAsync(CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Get, "v2/threads", null, ct);
    public async Task<RegisteredProject> RegisterProjectAsync(string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new GatewayException("Enter a project folder path.");
        var project = await SendAsync<RegisteredProject>(HttpMethod.Post, "v2/projects", new { root = root.Trim() }, ct);
        if (string.IsNullOrWhiteSpace(project.Id) || string.IsNullOrWhiteSpace(project.Root))
            throw new GatewayException("The daemon returned an invalid project registration. Reconnect to refresh projects before retrying.");
        return project;
    }
    public Task<JsonElement> ReadThreadAsync(string id, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Get, "v2/threads/" + Uri.EscapeDataString(id), null, ct);
    public Task<JsonElement> ReadRunAsync(string id, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Get, "v2/runs/" + Uri.EscapeDataString(id), null, ct);
    public Task<JsonElement> CreateThreadAsync(object body, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Post, "v2/threads", body, ct);
    public Task<JsonElement> SendTurnAsync(string id, object body, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Post, "v2/threads/" + Uri.EscapeDataString(id) + "/turns", body, ct);
    public Task<JsonElement> CancelRunAsync(string id, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Post, "v2/runs/" + Uri.EscapeDataString(id) + "/control", new { control = new { kind = "cancel" } }, ct);
    public Task<JsonElement> UpdateThreadAsync(string id, object patch, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Patch, "v2/threads/" + Uri.EscapeDataString(id), patch, ct);
    public Task<JsonElement> TrashThreadAsync(string id, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Post, "v2/threads/" + Uri.EscapeDataString(id) + "/trash", null, ct);
    public Task<JsonElement> RestoreThreadAsync(string id, CancellationToken ct = default) => SendAsync<JsonElement>(HttpMethod.Post, "v2/threads/" + Uri.EscapeDataString(id) + "/restore", null, ct);

    // Translate only known machine codes; never echo a reflected token or raw body.
    private static readonly Dictionary<string, string> KnownProblems = new()
    {
        ["trust_full_access_required"] = "The engine requires an explicit full-access trust grant for this project. Choose a narrower access level or manage trust through Claudexor before retrying.",
        ["sensitive_resource_rejected"] = "The engine's sensitive-resource policy rejected this attachment. Remove it or rename the file before retrying.",
        ["upload_size_exceeded"] = "The attachment grew larger than its declared size during upload. Remove it and attach it again.",
        ["upload_size_mismatch"] = "The attachment upload was incomplete. Send again to retry the upload.",
        ["resource_digest_mismatch"] = "The engine received different attachment bytes than were sent. Send again to retry the upload."
    };

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct, HttpStatusCode? expected = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (path != "healthz") request.Headers.Add("X-Claudexor-Protocol-Major", "3");
        if (method == HttpMethod.Post) request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (body is not null) request.Content = body as HttpContent ?? JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
                if (problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && KnownProblems.TryGetValue(code.GetString()!, out var known))
                    throw new GatewayException(known);
            }
            catch (JsonException) { }
            // Do not echo arbitrary response bodies: a failed service may reflect credentials.
            throw new GatewayException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Authentication failed. Check the daemon token.",
                HttpStatusCode.Forbidden => "The engine refused this operation. Check its access and trust policy.",
                HttpStatusCode.UpgradeRequired => "This daemon requires a different control protocol. This client supports protocol 3.",
                HttpStatusCode.ServiceUnavailable => "The daemon is temporarily unavailable or recovering. Try connecting again.",
                _ => $"The daemon rejected {path} (HTTP {(int)response.StatusCode})."
            });
        }
        if (expected is { } status && response.StatusCode != status)
            throw new GatewayException($"The daemon answered {path} with HTTP {(int)response.StatusCode} instead of {(int)status}.");
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                ?? throw new GatewayException("The daemon returned an empty response.");
        }
        catch (JsonException)
        {
            throw new GatewayException("The daemon returned an unexpected response format.");
        }
    }

    public void Dispose() => http.Dispose();
    private sealed record HealthResponse(bool Ok);
    private sealed record ProjectListResponse(List<RegisteredProject>? Projects);
}
