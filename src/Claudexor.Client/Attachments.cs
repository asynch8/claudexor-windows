using System.Text.Json;

namespace Claudexor.Client;

/// <summary>One finite manifest declaration from capability_profile.attachment_inputs.</summary>
public sealed record AttachmentInput(string Kind, string[] MimeTypes, long MaxBytes, int MaxCount, string Transport)
{
    /// <summary>Ports AppModel.attachmentInputs: malformed or infinite declarations are dropped, never widened.</summary>
    public static AttachmentInput[] Parse(JsonElement? manifest)
    {
        if (manifest is not { ValueKind: JsonValueKind.Object } root
            || !root.TryGetProperty("capability_profile", out var profile) || profile.ValueKind != JsonValueKind.Object
            || !profile.TryGetProperty("attachment_inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array)
            return [];
        var result = new List<AttachmentInput>();
        foreach (var input in inputs.EnumerateArray())
        {
            if (input.ValueKind != JsonValueKind.Object) continue;
            var kind = Text(input, "kind");
            if (kind is not ("image" or "file")) continue;
            if (!Positive(input, "max_bytes", long.MaxValue, out var maxBytes) || !Positive(input, "max_count", int.MaxValue, out var maxCount)) continue;
            if (Text(input, "transport") is not { Length: > 0 } transport) continue;
            if (!input.TryGetProperty("mime_types", out var mimes) || mimes.ValueKind != JsonValueKind.Array) continue;
            var types = mimes.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!).Where(m => m.Length > 0).ToArray();
            if (types.Length == 0) continue;
            result.Add(new(kind, types, maxBytes, (int)maxCount, transport));
        }
        return [.. result];

        static string? Text(JsonElement value, string name) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
        static bool Positive(JsonElement value, string name, long max, out long result)
        {
            result = 0;
            return value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number
                && item.TryGetInt64(out result) && result > 0 && result <= max;
        }
    }
}

public sealed record AttachmentDescriptor(string Kind, string Mime, string Name, long SizeBytes);
public sealed record AttachmentLane(string Id, AttachmentInput[] Inputs);
/// <summary>The composer's current pool. Unavailable explains why nothing can be admitted yet.</summary>
public sealed record AttachmentContext(bool ExplicitPool, AttachmentLane[] Lanes, string? Unavailable = null)
{
    public bool FilesAllowed => Unavailable is null && AttachmentAdmission.FilesAllowed(Lanes, ExplicitPool);
    public string Help => Unavailable ?? (!FilesAllowed
        ? ExplicitPool ? "Every explicitly selected harness must declare an attachment input. Change the pool first."
            : "No available harness declares attachment input support for this mode."
        : ExplicitPool ? "Attach files or images; every explicit lane must accept the selected content."
            : "Attach files or images (or paste/drop them); Auto may omit incompatible lanes before launch.");
}
public sealed record AttachmentLaneAdmission(string LaneId, bool Admitted, string? Message);
public sealed record AttachmentPoolAdmission(string Outcome, string[] AdmittedLaneIds, AttachmentLaneAdmission[] Rejected, string? Message)
{
    public bool CanSend => Outcome != "refused";
    public string RefusalMessage => Rejected.Select(r => r.Message).OfType<string>().ToArray() is { Length: > 0 } exact
        ? string.Join(" ", exact) : Message ?? "No selected harness lane accepts it.";
}

/// <summary>Ports ComposerAttachmentAdmission. The harness manifest is the only MIME, size and count authority.</summary>
public static class AttachmentAdmission
{
    // Composer families eligible for a pool; fake/raw lanes are never offered.
    public static readonly string[] PoolFamilies = ["codex", "claude", "cursor", "opencode"];

    public static string RequiredIntent(string mode, string? strategy = null) => mode switch
    {
        "ask" => "explain",
        "plan" => "plan",
        _ => strategy == "Create" ? "create_from_scratch" : "implement"
    };

    /// <summary>Auto discards unavailable candidates; an explicit pool keeps every lane and fails closed on missing truth.</summary>
    public static AttachmentLane[] Lanes(HarnessSnapshot? snapshot, string intent, IReadOnlyList<string>? explicitPool)
    {
        var lanes = new List<AttachmentLane>();
        foreach (var family in explicitPool ?? PoolFamilies)
        {
            var harness = snapshot?.Harnesses.FirstOrDefault(h => h.Id == family);
            var available = harness?.RoutableIntents?.Contains(intent) == true;
            if (explicitPool is null && !available) continue;
            lanes.Add(new(family, AttachmentInput.Parse(harness?.Manifest)));
        }
        return [.. lanes];
    }

    /// <summary>Before content is chosen: Auto needs one declaring lane, an explicit pool needs all of them.</summary>
    public static bool FilesAllowed(IReadOnlyList<AttachmentLane> lanes, bool explicitPool) =>
        lanes.Count > 0 && (explicitPool ? lanes.All(l => l.Inputs.Length > 0) : lanes.Any(l => l.Inputs.Length > 0));

    public static AttachmentLaneAdmission ResolveLane(AttachmentLane lane, IReadOnlyList<AttachmentDescriptor> attachments)
    {
        foreach (var attachment in attachments)
        {
            var matching = lane.Inputs.Where(i => i.Kind == attachment.Kind && i.MimeTypes.Contains(attachment.Mime)).ToArray();
            if (matching.Length == 0)
                return new(lane.Id, false, $"{lane.Id} does not accept {attachment.Kind} {attachment.Mime}.");
            var sized = matching.Where(i => attachment.SizeBytes <= i.MaxBytes).ToArray();
            if (sized.Length == 0)
                return new(lane.Id, false, $"{lane.Id} limits {attachment.Mime} to {FormatBytes(matching.Max(i => i.MaxBytes))}.");
            if (!sized.Any(input => attachments.Count(a => a.Kind == input.Kind && input.MimeTypes.Contains(a.Mime)) <= input.MaxCount))
                return new(lane.Id, false, $"{lane.Id} accepts at most {sized.Max(i => i.MaxCount)} matching attachment(s).");
        }
        return new(lane.Id, true, null);
    }

    public static AttachmentPoolAdmission Resolve(bool explicitPool, IReadOnlyList<AttachmentDescriptor> attachments, IReadOnlyList<AttachmentLane> lanes)
    {
        var unique = lanes.DistinctBy(l => l.Id).ToArray();
        if (attachments.Count > 0 && unique.Length == 0)
            return new("refused", [], [], "No available harness lane can receive the selected attachments.");
        var admissions = unique.Select(l => ResolveLane(l, attachments)).ToArray();
        var rejected = admissions.Where(a => !a.Admitted).ToArray();
        var admitted = admissions.Where(a => a.Admitted).Select(a => a.LaneId).ToArray();
        if (rejected.Length == 0) return new("admitted", admitted, [], null);
        var names = string.Join(", ", rejected.Select(r => r.LaneId));
        if (explicitPool || admitted.Length == 0)
            return new("refused", [], rejected, $"Attachments are incompatible with {names}. Change the explicit pool or remove them.");
        return new("degraded", admitted, rejected, $"Auto will omit attachment-incompatible lanes before launch: {names}.");
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        >= 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} bytes"
    };
}

/// <summary>Bytes admitted for one composer. Kept in memory so the source file may change afterwards.</summary>
public sealed record PendingAttachment(string Kind, string Mime, string Name, byte[] Data)
{
    public Guid Id { get; } = Guid.NewGuid();
    public AttachmentDescriptor Descriptor => new(Kind, Mime, Name, Data.LongLength);
}

/// <summary>A source whose name and type are known before any byte is read.</summary>
public sealed record AttachmentSource(string Name, string Kind, string Mime, string? Path = null, byte[]? Data = null)
{
    // Windows has no UTType; this mirrors preferred MIME types for declared harness inputs.
    private static readonly Dictionary<string, string> Mimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
        [".txt"] = "text/plain", [".log"] = "text/plain", [".md"] = "text/markdown", [".markdown"] = "text/markdown",
        [".json"] = "application/json", [".pdf"] = "application/pdf", [".csv"] = "text/csv"
    };

    public static AttachmentSource File(string path)
    {
        var mime = Mimes.GetValueOrDefault(System.IO.Path.GetExtension(path), "application/octet-stream");
        return new(System.IO.Path.GetFileName(path), mime.StartsWith("image/", StringComparison.Ordinal) ? "image" : "file", mime, path);
    }

    public static AttachmentSource PastedImage(byte[] png) => new("pasted-image.png", "image", "image/png", Data: png);
}

public sealed record AttachmentStagingResult(PendingAttachment[] Attachments, string[] Notices)
{
    public string? Notice => Notices.Length == 0 ? null : string.Join("\n", Notices);
}

/// <summary>Ports ComposerAttachmentStager: admission runs on metadata before any file content is allocated.</summary>
public static class AttachmentStager
{
    public static AttachmentStagingResult Stage(IEnumerable<AttachmentSource> sources, IReadOnlyList<AttachmentDescriptor> existing,
        bool explicitPool, IReadOnlyList<AttachmentLane> lanes, CancellationToken ct = default, Func<string, Stream>? open = null)
    {
        // Deny writers while open, so size, admission and bytes describe one file version.
        open ??= path => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        var attachments = new List<PendingAttachment>();
        var notices = new List<string>();
        var prospective = existing.ToList();
        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            if (source.Path is { } folder && Directory.Exists(folder)) { notices.Add($"Skipped {source.Name}: folders cannot be attached."); continue; }
            try
            {
                using var stream = source.Data is null ? open(source.Path!) : null;
                var size = source.Data?.LongLength ?? stream!.Length;
                var descriptor = new AttachmentDescriptor(source.Kind, source.Mime, source.Name, size);
                var admission = AttachmentAdmission.Resolve(explicitPool, [.. prospective, descriptor], lanes);
                if (!admission.CanSend) { notices.Add($"Skipped {source.Name}: {admission.RefusalMessage}"); continue; }
                var bytes = source.Data ?? ReadExactly(stream!, size, ct);
                attachments.Add(new(source.Kind, source.Mime, source.Name, bytes));
                prospective.Add(descriptor);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                var reason = ex switch
                {
                    InvalidDataException => ex.Message,
                    FileNotFoundException or DirectoryNotFoundException => "it no longer exists",
                    UnauthorizedAccessException => "it is not a readable file",
                    IOException when ex.HResult == unchecked((int)0x80070020) => "another program is writing to it",
                    _ => "the file could not be read"
                };
                notices.Add($"Skipped {source.Name}: {reason}.");
            }
        }
        return new([.. attachments], [.. notices]);
    }

    /// <summary>Concurrent operations may finish in either order: re-admit against live attachments before publishing.</summary>
    public static AttachmentStagingResult Revalidate(AttachmentStagingResult staged, IReadOnlyList<AttachmentDescriptor> existing, bool explicitPool, IReadOnlyList<AttachmentLane> lanes)
    {
        var accepted = new List<PendingAttachment>();
        var notices = staged.Notices.ToList();
        var prospective = existing.ToList();
        foreach (var attachment in staged.Attachments)
        {
            var admission = AttachmentAdmission.Resolve(explicitPool, [.. prospective, attachment.Descriptor], lanes);
            if (!admission.CanSend) { notices.Add($"Skipped {attachment.Name}: {admission.RefusalMessage}"); continue; }
            accepted.Add(attachment); prospective.Add(attachment.Descriptor);
        }
        return new([.. accepted], [.. notices]);
    }

    // Reads one byte past the admitted size so growth is detected instead of truncated.
    private static byte[] ReadExactly(Stream stream, long size, CancellationToken ct)
    {
        if (size > Array.MaxLength) throw new InvalidDataException("it is too large to attach");
        var buffer = new byte[size];
        var offset = 0;
        while (offset < size)
        {
            ct.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, offset, (int)Math.Min(64 * 1024, size - offset));
            if (read == 0) throw new InvalidDataException("the file changed while it was being read");
            offset += read;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("the file changed while it was being read");
        return buffer;
    }
}
