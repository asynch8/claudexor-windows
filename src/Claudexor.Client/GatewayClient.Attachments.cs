using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Claudexor.Client;

/// <summary>The only attachment shape accepted by run/turn requests.</summary>
public sealed record ResourceAttachmentRef(string ResourceId);

public sealed partial class GatewayClient
{
    /// <summary>Ports GatewayClient+Attachments.swift: create, PUT immutable bytes, then finalize against their SHA-256.</summary>
    public async Task<ResourceAttachmentRef> UploadResourceAsync(PendingAttachment attachment, CancellationToken ct = default)
    {
        var upload = await SendAsync<UploadStatus>(HttpMethod.Post, "v2/uploads",
            new { kind = attachment.Kind, mime = attachment.Mime, name = attachment.Name, sizeBytes = attachment.Data.LongLength }, ct, HttpStatusCode.Created);
        if (string.IsNullOrWhiteSpace(upload.UploadId)) throw new GatewayException("The daemon returned an invalid upload.");
        var path = "v2/uploads/" + Uri.EscapeDataString(upload.UploadId);

        // A Windows file always travels as bytes, even when the daemon runs in WSL or behind a forward.
        var bytes = new ByteArrayContent(attachment.Data);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var written = await SendAsync<UploadStatus>(HttpMethod.Put, path + "/bytes", bytes, ct, HttpStatusCode.OK);
        if (written.ReceivedBytes != attachment.Data.LongLength)
            throw new GatewayException("The daemon did not receive the complete attachment. Send again to retry the upload.");

        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(attachment.Data));
        var resource = await SendAsync<UploadedResource>(HttpMethod.Post, path + "/finalize", new { expectedSha256 = digest }, ct, HttpStatusCode.Created);
        // ControlResource requires sha256; a missing or different digest means the bytes were not verified.
        if (string.IsNullOrWhiteSpace(resource.ResourceId) || resource.Sha256 != digest)
            throw new GatewayException("The daemon returned an invalid attachment resource.");
        return new(resource.ResourceId);
    }

    /// <summary>Uploads in order; a cancelled or failed upload leaves nothing for the turn to reference.</summary>
    public async Task<ResourceAttachmentRef[]> UploadResourcesAsync(IReadOnlyList<PendingAttachment> attachments, CancellationToken ct = default)
    {
        var references = new List<ResourceAttachmentRef>();
        foreach (var attachment in attachments) references.Add(await UploadResourceAsync(attachment, ct));
        return [.. references];
    }

    private sealed record UploadStatus(string UploadId, string? State, long ReceivedBytes);
    private sealed record UploadedResource(string ResourceId, string? Sha256);
}
