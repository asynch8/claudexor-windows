using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Claudexor.Client;

public sealed record RunEvent(long Sequence, string Kind, JsonElement Payload);

public sealed partial class GatewayClient
{
    public async IAsyncEnumerable<RunEvent> StreamRunEventsAsync(string runId, long? lastEventId = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "v2/runs/" + Uri.EscapeDataString(runId) + "/events");
        request.Headers.Add("X-Claudexor-Protocol-Major", "3");
        request.Headers.Add("Accept", "text/event-stream");
        if (lastEventId is { } cursor)
        {
            if (cursor < 0) throw new ArgumentOutOfRangeException(nameof(lastEventId));
            request.Headers.Add("Last-Event-ID", cursor.ToString(CultureInfo.InvariantCulture));
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new GatewayException($"The engine event stream was rejected (HTTP {(int)response.StatusCode}).");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
            throw new GatewayException("The engine event response is not text/event-stream.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var parser = new SseParser();
        var buffer = new byte[8192];
        while (true)
        {
            // The engine emits 15-second heartbeats, including during quiet tool calls.
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(TimeSpan.FromSeconds(45));
            var count = await stream.ReadAsync(buffer, idle.Token);
            if (count == 0) throw new GatewayException("The engine event stream ended without a terminal end event.");
            foreach (var frame in parser.Feed(buffer.AsSpan(0, count)))
            {
                if (frame.Event == "end") yield break;
                if (frame.Event == "error") throw new GatewayException("The engine reported an event stream error.");
                if (string.IsNullOrEmpty(frame.Event) || !long.TryParse(frame.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
                    throw new GatewayException("The engine event has an invalid name or sequence.");
                JsonElement payload;
                try { payload = JsonSerializer.Deserialize<JsonElement>(frame.Data); }
                catch (JsonException) { throw new GatewayException("The engine event contains invalid JSON."); }
                yield return new(sequence, frame.Event, payload);
            }
        }
    }

    /// <summary>Source AppModel+Streams.swift: resume, deduplicate, bounded reconnects, terminal resnapshot.</summary>
    public async Task MonitorRunAsync(string runId, long? cursor, Action invalidate, Action<string> report, CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await foreach (var item in StreamRunEventsAsync(runId, cursor, ct))
                {
                    if (failures > 0) report("");
                    failures = 0;
                    if (item.Sequence > 0 && item.Sequence <= (cursor ?? 0)) continue;
                    if (item.Sequence > 0) cursor = item.Sequence;
                    invalidate();
                }
                if (failures > 0) report("");
                invalidate(); // reconcile status AND final content after the terminal frame
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is GatewayException or HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                if (ct.IsCancellationRequested) return;
                invalidate();
                if (++failures > 5) { report("Live event connection lost. Snapshot refresh remains active; reopen the thread to reconnect events."); return; }
                report("Reconnecting live events…");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(failures * 2, 10)), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        }
    }
}
