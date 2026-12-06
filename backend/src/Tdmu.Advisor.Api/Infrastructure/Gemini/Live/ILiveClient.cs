namespace Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

/// <summary>Cửa ngõ duy nhất tới Gemini Live. Test thay bằng FakeLiveClient, không bao giờ gọi Gemini thật.</summary>
public interface ILiveClient
{
    /// <summary>Mở phiên Live. Ném <see cref="GeminiNotConfiguredException"/> khi thiếu key hoặc bị từ chối 401/403,
    /// <see cref="GeminiUnavailableException"/> cho mọi lỗi kết nối khác (kể cả quá Live:ConnectTimeoutSeconds).</summary>
    Task<ILiveSession> ConnectAsync(LiveSessionConfig config, CancellationToken ct);
}

public interface ILiveSession : IAsyncDisposable
{
    /// <summary>Gửi một frame PCM16 little-endian 16 kHz mono.</summary>
    Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct);

    /// <summary>Gửi một lượt chữ của người dùng (smoke test và eval; widget không dùng).</summary>
    Task SendTextTurnAsync(string text, CancellationToken ct);

    Task SendToolResponsesAsync(IReadOnlyList<LiveToolResponse> responses, CancellationToken ct);

    /// <summary>Sự kiện từ Gemini; kết thúc khi Gemini đóng phiên. Lỗi giữa chừng được ném thành <see cref="GeminiUnavailableException"/>.</summary>
    IAsyncEnumerable<LiveEvent> ReceiveAsync(CancellationToken ct);
}
