using System.Text.Json.Serialization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claudexor.Client;

public sealed record AccountProfile(
    [property: JsonPropertyName("profile_id")] string ProfileId,
    [property: JsonPropertyName("harness_id")] string HarnessId,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("credential_kind")] string CredentialKind,
    bool Enabled);
public sealed record AccountStatus(string Availability, string Verification,
    [property: JsonPropertyName("verification_source")] string? VerificationSource, string? Detail);
public sealed record AccountIdentity(string? Email, string? Plan);
public sealed record AccountEntry(AccountProfile Profile, AccountStatus Status, AccountIdentity? Identity);
public sealed record AccountsResponse(AccountEntry[] Profiles);
public sealed record LoginOutcome(string Reason);
public sealed record LoginDisclosure(string Flow, string VerificationUrl, string UserCode);
public sealed record LoginJob(string JobId, string Harness, string? ProfileId, string Action, string State,
    string Phase, string Message, string? DeadlineAt, bool? DeadlineFixed, LoginOutcome? Outcome, JsonElement? TerminationReconciliation = null)
{
    public bool Active => State is "queued" or "running" or "waiting_for_input";
    public bool AwaitingUser => Active && Action == "login" && Phase == "awaiting_user";
    public bool BlocksReplacement => Outcome?.Reason == "termination_unconfirmed" && TerminationReconciliation is null;
    public bool CanExtend => Active && DeadlineAt is not null && DeadlineFixed != true && Phase is "launching" or "awaiting_user";
}
public sealed record LoginSnapshot(LoginJob Job, LoginDisclosure? DeviceCode);
public sealed record LoginJobsResponse(LoginJob[] Jobs);

public sealed partial class GatewayClient
{
    public AccountsResponse? LastAccounts { get; private set; }

    public async Task<AccountsResponse> ReadAccountsAsync(CancellationToken ct = default)
    {
        var result = await SendAsync<AccountsResponse>(HttpMethod.Get, "v2/credential-profiles", null, ct);
        if (result.Profiles is null || result.Profiles.Any(a => a?.Profile is null || a.Status is null || string.IsNullOrWhiteSpace(a.Profile.ProfileId) || string.IsNullOrWhiteSpace(a.Profile.HarnessId)))
            throw new GatewayException("The engine returned an invalid account list.");
        return LastAccounts = result;
    }
    public Task<AccountEntry> CreateAccountAsync(string harness, string id, string name, CancellationToken ct = default)
    {
        if (!Regex.IsMatch(id, "^[a-z0-9][a-z0-9_-]{0,63}$")) throw new GatewayException("Account ID must be 1–64 lowercase letters, digits, hyphens or underscores, starting with a letter or digit.");
        var body = new Dictionary<string, object> { ["harnessId"] = harness, ["profileId"] = id };
        if (!string.IsNullOrWhiteSpace(name)) body["displayName"] = name;
        return SendAsync<AccountEntry>(HttpMethod.Post, "v2/credential-profiles", body, ct);
    }
    public Task<AccountEntry> SetAccountEnabledAsync(AccountProfile profile, bool enabled, CancellationToken ct = default) =>
        SendAsync<AccountEntry>(HttpMethod.Patch, "v2/credential-profiles/" + Uri.EscapeDataString(profile.HarnessId) + "/" + Uri.EscapeDataString(profile.ProfileId), new { enabled }, ct);
    public async Task<LoginJobsResponse> ReadLoginJobsAsync(CancellationToken ct = default)
    {
        var result = await SendAsync<LoginJobsResponse>(HttpMethod.Get, "v2/setup/jobs?action=login&limit=100", null, ct);
        if (result.Jobs is null || result.Jobs.Any(j => j is null || string.IsNullOrWhiteSpace(j.JobId))) throw new GatewayException("The engine returned an invalid login job list.");
        return result;
    }
    public async Task<LoginJob> StartLoginAsync(AccountProfile profile, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object> { ["harness"] = profile.HarnessId, ["profileId"] = profile.ProfileId, ["action"] = "login", ["authRequest"] = "subscription" };
        if (profile.HarnessId == "codex") body["loginFlow"] = "device_auth";
        var job = await SendAsync<LoginJob>(HttpMethod.Post, "v2/setup/jobs", body, ct);
        if (string.IsNullOrWhiteSpace(job.JobId) || job.Harness != profile.HarnessId || job.ProfileId != profile.ProfileId)
            throw new GatewayException("The engine returned a login for a different account.");
        return job;
    }
    public async Task<LoginSnapshot> ReadLoginSnapshotAsync(string id, CancellationToken ct = default)
    {
        var snapshot = await SendAsync<LoginSnapshot>(HttpMethod.Get, LoginPath(id) + "/snapshot", null, ct);
        ValidateLogin(snapshot.Job, id);
        return snapshot.Job.AwaitingUser ? snapshot : snapshot with { DeviceCode = null };
    }
    public async Task<LoginJob> LoginActionAsync(string id, string action, CancellationToken ct = default)
    {
        if (action is not ("cancel" or "extend" or "reconcile")) throw new ArgumentException("Unsupported login action.", nameof(action));
        var job = await SendAsync<LoginJob>(HttpMethod.Post, LoginPath(id) + "/" + action, null, ct);
        ValidateLogin(job, id); return job;
    }
    public async Task<LoginJob> SubmitLoginInputAsync(string id, string value, CancellationToken ct = default)
    {
        var job = await SendAsync<LoginJob>(HttpMethod.Post, LoginPath(id) + "/input", new { value }, ct);
        ValidateLogin(job, id); return job;
    }
    private static string LoginPath(string id) => "v2/setup/jobs/" + Uri.EscapeDataString(id);
    private static void ValidateLogin(LoginJob? job, string id)
    { if (job is null || job.JobId != id) throw new GatewayException("The engine returned a different login job than requested."); }
}
