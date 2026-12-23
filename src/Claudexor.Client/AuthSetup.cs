using System.Text.Json;

namespace Claudexor.Client;

public sealed partial class GatewayClient
{
    public async Task StoreAuthKeyAsync(string name, string value, CancellationToken ct = default)
    {
        var result = await SendAsync<JsonElement>(HttpMethod.Post, "v2/secrets", new { name, value }, ct);
        if (!result.TryGetProperty("stored", out var stored) || stored.ValueKind != JsonValueKind.True ||
            !result.TryGetProperty("name", out var returnedName) || returnedName.GetString() != name)
            throw new GatewayException("The daemon did not confirm key storage. Recheck before retrying.");
    }

    public Task<JsonElement> ProbeApiKeyAsync(string harness, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "v2/harnesses/" + Uri.EscapeDataString(harness) + "/auth-readiness",
            new { authRequest = "api_key", source = harness == "codex" ? "provider_auth_file" : "api_key_env" }, ct);

    public async Task<LoginJob> StartDefaultLoginAsync(string harness, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object> { ["harness"] = harness, ["action"] = "login", ["authRequest"] = "subscription" };
        if (harness == "codex") body["loginFlow"] = "device_auth";
        var job = await SendAsync<LoginJob>(HttpMethod.Post, "v2/setup/jobs", body, ct);
        if (string.IsNullOrWhiteSpace(job.JobId) || job.Harness != harness) throw new GatewayException("The engine returned a login for a different harness.");
        return job;
    }
}
