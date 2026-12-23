using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claudexor.Windows.Presentation;

internal static class ConversationOutput
{
    // ControlTimelineEvent: only consecutive, explicitly marked message deltas
    // from the same attempt may be concatenated verbatim. Never use event titles.
    public static string Read(JsonElement run)
    {
        var retained = run.TryGetProperty("primaryOutput", out var retainedPrimary) && Value(retainedPrimary, "path") == "final/retained-output.md";
        if (run.TryGetProperty("primaryOutput", out var primary) &&
            !retained && Value(primary, "kind") != "diagnostic" && Value(primary, "text") is { } canonical && !string.IsNullOrWhiteSpace(canonical)) return canonical;
        if (!run.TryGetProperty("timeline", out var timeline) || timeline.ValueKind != JsonValueKind.Array)
            return retained ? ReadRetained(Value(retainedPrimary, "text")) : "";
        var messages = timeline.EnumerateArray().Where(e => Value(e, "textKind") == "message").ToArray();
        var attempts = messages.Select(e => Value(e, "attemptId")).Distinct().ToArray();
        string? winner = null;
        if (run.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array)
            winner = candidates.EnumerateArray().Where(c => Flag(c, "winner")).Select(c => Value(c, "attemptId")).FirstOrDefault();
        // Do not merge competing agents into a single apparent answer.
        if (attempts.Length > 1 && winner is null) return "";
        var result = new StringBuilder(); bool previousDelta = false; string? previousAttempt = null;
        foreach (var item in timeline.EnumerateArray())
        {
            var attempt = Value(item, "attemptId");
            if (Value(item, "textKind") != "message" || (winner is not null && attempt != winner) || Value(item, "detail") is not { } text)
            { previousDelta = false; continue; }
            var delta = Flag(item, "textDelta");
            if (result.Length > 0 && !(delta && previousDelta && attempt == previousAttempt)) result.Append("\n\n");
            result.Append(text); previousDelta = delta; previousAttempt = attempt;
        }
        return result.Length > 0 ? result.ToString() : retained ? ReadRetained(Value(retainedPrimary, "text")) : "";
    }
    // Compatibility for retained artifacts without typed timeline messages. Only
    // unwrap the engine-owned artifact, never headings in a normal model answer.
    private static string ReadRetained(string? text)
    {
        if (text is null) return "";
        text = text.Replace("\r\n", "\n");
        if (!text.StartsWith("# Retained output\n\n> Recorded assistant text, not a completion verdict.", StringComparison.Ordinal)) return "";
        try
        {
            var sources = Regex.Matches(text, @"(?m)^## Attempt [^\n]+\n\nSession: `[^`\n]+`\n\n", RegexOptions.None, TimeSpan.FromMilliseconds(100));
            // Multiple sessions/attempts must not be presented as one answer.
            if (sources.Count != 1) return "";
            var body = text[(sources[0].Index + sources[0].Length)..];
            var files = body.IndexOf("\n\n---\n\n## Captured files · attempt ", StringComparison.Ordinal);
            if (files >= 0) body = body[..files];
            return Regex.Replace(body, @"(?m)^### (?:Observed final message|Streamed text|Assistant message) · events \d+–\d+\n\n", "", RegexOptions.None, TimeSpan.FromMilliseconds(100)).TrimEnd('\n');
        }
        catch (RegexMatchTimeoutException) { return ""; }
    }
    private static string? Value(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool Flag(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
