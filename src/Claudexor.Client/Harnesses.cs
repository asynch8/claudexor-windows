using System.Text.Json;

namespace Claudexor.Client;

public sealed record ReadinessCheck(string Kind, string Id, string Title, string Status, string? Detail);
public sealed record HarnessReadiness(string Id, string Status, string[]? RoutableIntents, ReadinessCheck[]? Readiness, JsonElement? SetupLogin, JsonElement? Manifest = null)
{
    public bool Installed => Readiness?.Any(c => c.Kind == "binary" && c.Status == "pass") == true && !Readiness.Any(c => c.Kind == "binary" && c.Status == "fail");
    public bool SupportsLogin => SetupLogin is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String && mode.GetString() == "in_app";
    public bool CanStartLogin => Installed && SupportsLogin;
    public string LoginExplanation => !Installed
        ? Readiness?.FirstOrDefault(c => c.Kind == "binary" && c.Status != "pass")?.Detail ?? "Installation has not been verified on the daemon host. Install the harness there, then Recheck."
        : !SupportsLogin ? "This daemon does not report in-app login support for this harness." : "Installed — ready to sign in.";
}
public sealed record GitReadiness(string Status, string? Version, string? Detail, string? Remediation);
public sealed record HarnessSnapshot(HarnessReadiness[] Harnesses, GitReadiness? Git);

public sealed partial class GatewayClient
{
    // Display only. Login always verifies the current daemon state before a mutation.
    public HarnessSnapshot? LastHarnesses { get; private set; }
    /// <summary>Raised after every successful read, whichever surface (composer, Settings, accounts) requested it.</summary>
    public event Action<GatewayClient>? HarnessesChanged;

    public async Task<HarnessReadiness> RequireLoginReadinessAsync(string id, CancellationToken ct = default)
    {
        var snapshot = await ReadHarnessesAsync(true, ct);
        var harness = snapshot.Harnesses.FirstOrDefault(h => h.Id == id);
        if (harness?.CanStartLogin != true) throw new GatewayException(harness?.LoginExplanation ?? "The daemon has not reported this harness. Recheck Harnesses before adding an account.");
        return harness;
    }
    public async Task<HarnessSnapshot> ReadHarnessesAsync(bool fresh = false, CancellationToken ct = default)
    {
        var snapshot = await SendAsync<HarnessSnapshot>(HttpMethod.Get, "v2/harnesses" + (fresh ? "?fresh=true" : ""), null, ct);
        if (snapshot.Harnesses is null || snapshot.Harnesses.Any(h => h is null || string.IsNullOrWhiteSpace(h.Id)))
            throw new GatewayException("The engine returned an invalid harness readiness snapshot.");
        LastHarnesses = snapshot;
        HarnessesChanged?.Invoke(this);
        return snapshot;
    }
}
