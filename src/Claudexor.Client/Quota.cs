using System.Text.Json.Serialization;

namespace Claudexor.Client;

public sealed record QuotaSubject(string Harness,
    [property: JsonPropertyName("credential_route")] string CredentialRoute,
    [property: JsonPropertyName("subject_id")] string? SubjectId,
    [property: JsonPropertyName("plan_label")] string? PlanLabel);
public sealed record QuotaWindow(string Id, string Label,
    [property: JsonPropertyName("used_ratio")] double? UsedRatio,
    [property: JsonPropertyName("resets_at")] DateTimeOffset? ResetsAt,
    [property: JsonPropertyName("cooldown_until")] DateTimeOffset? CooldownUntil,
    [property: JsonPropertyName("applies_to_models")] string[]? AppliesToModels = null,
    [property: JsonPropertyName("applies_to_model_prefixes")] string[]? AppliesToModelPrefixes = null);
public sealed record QuotaSnapshot(QuotaSubject Subject, QuotaWindow[] Constraints, string Source, string Freshness,
    [property: JsonPropertyName("observed_at")] DateTimeOffset ObservedAt);
public sealed record QuotaAbsence(QuotaSubject Subject, string Reason, string? Detail);
public sealed record QuotaRefreshSkipped(string Vendor, QuotaSubject? Subject,
    [property: JsonPropertyName("not_before")] DateTimeOffset NotBefore);
public sealed record QuotaResponse(QuotaSnapshot[] Snapshots, QuotaAbsence[]? Absences,
    [property: JsonPropertyName("refresh_skipped")] QuotaRefreshSkipped[]? RefreshSkipped = null);

public sealed partial class GatewayClient
{
    public async Task<QuotaResponse> ReadQuotaAsync(bool refresh = false, CancellationToken ct = default)
    {
        var response = await SendAsync<QuotaResponse>(refresh ? HttpMethod.Post : HttpMethod.Get, "v2/quota", null, ct);
        if (response.Snapshots is null || response.Snapshots.Any(s => s?.Subject is null || s.Constraints is null ||
            s.Constraints.Any(w => w is null || (w.UsedRatio is { } ratio && (!double.IsFinite(ratio) || ratio < 0 || ratio > 1)))))
            throw new GatewayException("The daemon returned invalid quota data.");
        return response;
    }
}
