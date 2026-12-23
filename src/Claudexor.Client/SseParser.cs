using System.Text;

namespace Claudexor.Client;

public sealed record SseFrame(string? Id, string Event, string Data);

/// <summary>Incremental translation of ClaudexorKit/SSEParser.swift, with bounded frames.</summary>
public sealed class SseParser
{
    private readonly List<byte> line = [];
    private readonly List<string> data = [];
    private string name = "message";
    private string? id, lastId;
    private int frameBytes;
    public const int MaximumFrameBytes = 2 * 1024 * 1024;

    public IReadOnlyList<SseFrame> Feed(ReadOnlySpan<byte> bytes)
    {
        var frames = new List<SseFrame>();
        foreach (var value in bytes)
        {
            if (++frameBytes > MaximumFrameBytes) throw new GatewayException("The engine sent an oversized event frame.");
            if (value != 10) { line.Add(value); continue; }
            if (line.Count > 0 && line[^1] == 13) line.RemoveAt(line.Count - 1);
            var text = Encoding.UTF8.GetString(line.ToArray()); line.Clear();
            if (text.Length == 0)
            {
                if (data.Count > 0) frames.Add(new(id ?? lastId, name, string.Join('\n', data)));
                data.Clear(); name = "message"; id = null; frameBytes = 0; continue;
            }
            if (text[0] == ':') continue;
            var colon = text.IndexOf(':');
            var field = colon < 0 ? text : text[..colon];
            var content = colon < 0 ? "" : text[(colon + 1)..];
            if (content.StartsWith(' ')) content = content[1..];
            switch (field)
            {
                case "id" when !content.Contains('\0'): id = lastId = content; break;
                case "event": name = content; break;
                case "data": data.Add(content); break;
            }
        }
        return frames;
    }
}
