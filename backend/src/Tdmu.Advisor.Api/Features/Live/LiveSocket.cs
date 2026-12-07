using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tdmu.Advisor.Api.Features.Live;

public abstract record ClientFrame;

/// <summary>Khung nhị phân: PCM16 little-endian 16 kHz mono.</summary>
public record ClientAudio(byte[] Pcm) : ClientFrame;

/// <summary>Khung chữ. JSON hỏng hoặc không phải object được trả về thành object rỗng (không có <c>type</c>).</summary>
public record ClientJson(JsonObject Json) : ClientFrame;

/// <summary>Client đóng, socket đứt, hoặc server vừa đóng 1009 vì khung quá lớn.</summary>
public record ClientClosed : ClientFrame;

/// <summary>
/// Bọc WebSocket của <c>/ws/live</c>: mọi lần gửi đi qua một khóa (một luồng gửi duy nhất), nhận do một luồng duy nhất gọi.
/// Khung nhị phân quá <see cref="MaxBinaryBytes"/> hoặc chữ quá <see cref="MaxTextBytes"/> thì tự đóng 1009.
/// Lỗi do socket đã đóng/đứt được nuốt: gửi khi đã đóng là no-op, nhận trả về <see cref="ClientClosed"/>.
/// </summary>
public sealed class LiveSocket(WebSocket ws)
{
    public const int MaxBinaryBytes = 32 * 1024;
    public const int MaxTextBytes = 8 * 1024;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly byte[] _chunk = new byte[4 * 1024];
    private volatile bool _closed;

    public WebSocketState State => ws.State;

    public Task SendJsonAsync(JsonObject m, CancellationToken ct) =>
        SendAsync(JsonSerializer.SerializeToUtf8Bytes(m), WebSocketMessageType.Text, ct);

    public Task SendAudioAsync(ReadOnlyMemory<byte> pcm, CancellationToken ct) =>
        SendAsync(pcm, WebSocketMessageType.Binary, ct);

    private async Task SendAsync(ReadOnlyMemory<byte> data, WebSocketMessageType type, CancellationToken ct)
    {
        await _send.WaitAsync(ct);
        try
        {
            if (_closed || !CanSend) return;
            await ws.SendAsync(data, type, true, ct);
        }
        catch (Exception ex) when (IsBenign(ex) && !ct.IsCancellationRequested) { /* client đã đi */ }
        finally { _send.Release(); }
    }

    private bool CanSend => ws.State is WebSocketState.Open or WebSocketState.CloseReceived;

    public async Task<ClientFrame> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(_chunk.AsMemory(), ct);
                if (r.MessageType == WebSocketMessageType.Close) return new ClientClosed();
                var limit = r.MessageType == WebSocketMessageType.Binary ? MaxBinaryBytes : MaxTextBytes;
                if (buffer.WrittenCount + r.Count > limit)
                {
                    await CloseAsync(WebSocketCloseStatus.MessageTooBig, "Khung quá lớn");
                    return new ClientClosed();
                }
                buffer.Write(_chunk.AsSpan(0, r.Count));
                if (!r.EndOfMessage) continue;

                if (r.MessageType == WebSocketMessageType.Binary) return new ClientAudio(buffer.WrittenSpan.ToArray());
                try
                {
                    return new ClientJson(JsonNode.Parse(buffer.WrittenSpan) as JsonObject ?? new JsonObject());
                }
                catch (JsonException)
                {
                    return new ClientJson(new JsonObject());
                }
            }
        }
        catch (Exception ex) when (IsBenign(ex) && !ct.IsCancellationRequested)
        {
            return new ClientClosed();
        }
    }

    /// <summary>Gửi khung đóng (không chờ client đáp lại). Gọi nhiều lần an toàn; không ném.</summary>
    public async Task CloseAsync(WebSocketCloseStatus s, string reason)
    {
        if (_closed) return;
        using var cts = new CancellationTokenSource(CloseTimeout);
        try
        {
            await _send.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException) { ws.Abort(); _closed = true; return; }
        try
        {
            if (_closed) return;
            _closed = true;
            if (CanSend) await ws.CloseOutputAsync(s, reason, cts.Token);
        }
        catch (Exception ex) when (IsBenign(ex)) { /* đã đứt */ }
        finally { _send.Release(); }
    }

    private static bool IsBenign(Exception ex) =>
        ex is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException;
}
