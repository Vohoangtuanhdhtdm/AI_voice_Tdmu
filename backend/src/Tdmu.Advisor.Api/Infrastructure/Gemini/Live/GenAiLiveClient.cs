using System.Globalization;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.Options;

namespace Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

/// <summary>Adapter <see cref="ILiveClient"/> trên SDK <c>Google.GenAI</c> (WebSocket BidiGenerateContent).</summary>
public sealed partial class GenAiLiveClient(
    IOptions<GeminiOptions> gemini,
    IOptions<LiveOptions> live,
    ILogger<GenAiLiveClient> log) : ILiveClient, IDisposable
{
    private const string InputMimeType = "audio/pcm;rate=16000";

    private readonly object _lock = new();
    private Client? _client;

    /// <summary>Tạo Client một lần, lười: key rỗng thì không tạo (SDK sẽ tự đọc biến môi trường GOOGLE_API_KEY).</summary>
    private Client GetClient()
    {
        var key = gemini.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(key)) throw new GeminiNotConfiguredException();
        lock (_lock) return _client ??= new Client(apiKey: key);
    }

    public async Task<ILiveSession> ConnectAsync(LiveSessionConfig config, CancellationToken ct)
    {
        var client = GetClient();
        var timeout = TimeSpan.FromSeconds(Math.Max(1, live.Value.ConnectTimeoutSeconds));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        AsyncSession session;
        try
        {
            session = await client.Live.ConnectAsync(config.Model, ToSdkConfig(config), cts.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new GeminiUnavailableException(null, new TimeoutException($"Không kết nối được Gemini Live trong {timeout.TotalSeconds:0} giây.", ex));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var mapped = MapConnectError(ex);
            log.LogWarning("Không mở được phiên Gemini Live ({Model}): {Error}", config.Model, mapped.Message);
            throw mapped;
        }
        if (session.SetupComplete is null)
        {
            await session.DisposeAsync();
            throw new GeminiUnavailableException(null, new InvalidOperationException("Gemini Live không xác nhận setup."));
        }
        return new Session(session);
    }

    public void Dispose()
    {
        lock (_lock) _client?.Dispose();
    }

    /// <summary>Chuyển cấu hình phiên sang <see cref="LiveConnectConfig"/> của SDK (hàm thuần, có test).</summary>
    public static LiveConnectConfig ToSdkConfig(LiveSessionConfig config) => new()
    {
        ResponseModalities = [Modality.Audio],
        SystemInstruction = new Content { Parts = [new Part { Text = config.SystemInstruction }] },
        InputAudioTranscription = new AudioTranscriptionConfig(),
        OutputAudioTranscription = new AudioTranscriptionConfig(),
        ContextWindowCompression = new ContextWindowCompressionConfig { SlidingWindow = new SlidingWindow() },
        SessionResumption = new SessionResumptionConfig { Handle = config.ResumeHandle },
        SpeechConfig = new SpeechConfig
        {
            VoiceConfig = new VoiceConfig { PrebuiltVoiceConfig = new PrebuiltVoiceConfig { VoiceName = config.Voice } },
        },
        Tools =
        [
            new Tool
            {
                FunctionDeclarations = config.FunctionDeclarations.Select(d => new FunctionDeclaration
                {
                    Name = (string?)d?["name"],
                    Description = (string?)d?["description"],
                    // ToolRegistry khai báo JSON Schema chữ thường: đi qua parametersJsonSchema, không qua Schema (kiểu chữ hoa).
                    ParametersJsonSchema = d?["parameters"]?.DeepClone(),
                }).ToList(),
            },
        ],
    };

    /// <summary>Chuyển một <see cref="LiveServerMessage"/> thành sự kiện, theo thứ tự: audio, transcript vào, transcript ra,
    /// tool call, resumption, go-away, rồi <see cref="LiveInterrupted"/> và <see cref="LiveTurnComplete"/> sau cùng.</summary>
    public static IEnumerable<LiveEvent> ToEvents(LiveServerMessage message)
    {
        var content = message.ServerContent;
        foreach (var part in content?.ModelTurn?.Parts ?? [])
            if (part.InlineData?.Data is { Length: > 0 } data)
                yield return new LiveAudio(data);
        if (content?.InputTranscription?.Text is { Length: > 0 } input)
            yield return new LiveInputTranscript(input);
        if (content?.OutputTranscription?.Text is { Length: > 0 } output)
            yield return new LiveOutputTranscript(output);
        if (message.ToolCall?.FunctionCalls is { Count: > 0 } calls)
            yield return new LiveToolCall(calls.Select(c => new LiveFunctionCall(c.Id, c.Name ?? "", ToJsonObject(c.Args))).ToList());
        if (message.SessionResumptionUpdate is { Resumable: true, NewHandle: { Length: > 0 } handle })
            yield return new LiveResumptionHandle(handle);
        if (message.GoAway is { } goAway)
            yield return new LiveGoAway(ParseDuration(goAway.TimeLeft));
        if (content?.Interrupted == true)
            yield return new LiveInterrupted();
        if (content?.TurnComplete == true)
            yield return new LiveTurnComplete();
    }

    private static JsonObject ToJsonObject(Dictionary<string, object>? args) =>
        args is null ? [] : JsonSerializer.SerializeToNode(args) as JsonObject ?? [];

    /// <summary>Duration của protobuf dạng JSON, ví dụ "12.5s".</summary>
    private static TimeSpan? ParseDuration(string? value) =>
        value is { Length: > 1 } && value.EndsWith('s')
        && double.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;

    /// <summary>Chuyển <see cref="JsonObject"/> sang Dictionary kiểu CLR thuần (string, long, double, bool, null, Dictionary, List).</summary>
    public static Dictionary<string, object?> ToSdkResponse(JsonObject response) =>
        response.ToDictionary(p => p.Key, p => ToClr(p.Value));

    private static object? ToClr(JsonNode? node) => node switch
    {
        null => null,
        JsonObject o => ToSdkResponse(o),
        JsonArray a => a.Select(ToClr).ToList(),
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => long.TryParse(v.ToJsonString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)
                ? (object)l
                : double.Parse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
            _ => null,
        },
        _ => null,
    };

    [GeneratedRegex(@"status code '(\d{3})'")]
    private static partial Regex HandshakeStatus();

    /// <summary>Phân loại lỗi khi mở phiên: 401/403 hoặc key sai thành <see cref="GeminiNotConfiguredException"/>,
    /// còn lại thành <see cref="GeminiUnavailableException"/> (quota/RESOURCE_EXHAUSTED = 429, UNAVAILABLE/quá tải = 503).</summary>
    public static Exception MapConnectError(Exception ex)
    {
        if (ex is GeminiNotConfiguredException or GeminiUnavailableException) return ex;
        int? status = ex switch
        {
            ApiException api => api.StatusCode,
            WebSocketException ws when HandshakeStatus().Match(ws.Message) is { Success: true } m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            _ => null,
        };
        var msg = ex.Message;
        if (status is 401 or 403 || msg.Contains("API key", StringComparison.OrdinalIgnoreCase) || msg.Contains("PERMISSION_DENIED", StringComparison.Ordinal))
            return new GeminiNotConfiguredException("Gemini từ chối API key (Gemini:ApiKey) khi mở phiên Live.");
        status ??= msg.Contains("RESOURCE_EXHAUSTED", StringComparison.Ordinal) || msg.Contains("quota", StringComparison.OrdinalIgnoreCase) ? 429
            : msg.Contains("UNAVAILABLE", StringComparison.Ordinal) || msg.Contains("overloaded", StringComparison.OrdinalIgnoreCase) ? 503
            : null;
        return new GeminiUnavailableException(status, ex);
    }

    private static Exception MapSessionError(Exception ex) => ex is GeminiUnavailableException ? ex : new GeminiUnavailableException(null, ex);

    private static bool IsSessionError(Exception ex) =>
        ex is WebSocketException or InvalidOperationException or IOException or ObjectDisposedException or JsonException;

    private sealed class Session(AsyncSession session) : ILiveSession
    {
        public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct) =>
            Wrap(() => session.SendRealtimeInputAsync(
                new LiveSendRealtimeInputParameters { Audio = new Blob { Data = pcm16k.ToArray(), MimeType = InputMimeType } }, ct));

        public Task SendTextTurnAsync(string text, CancellationToken ct) =>
            Wrap(() => session.SendClientContentAsync(new LiveSendClientContentParameters
            {
                Turns = [new Content { Role = "user", Parts = [new Part { Text = text }] }],
                TurnComplete = true,
            }, ct));

        public Task SendToolResponsesAsync(IReadOnlyList<LiveToolResponse> responses, CancellationToken ct) =>
            Wrap(() => session.SendToolResponseAsync(new LiveSendToolResponseParameters
            {
                FunctionResponses = responses.Select(r => new FunctionResponse
                {
                    Id = r.Id,
                    Name = r.Name,
                    Response = ToSdkResponse(r.Response)!,
                }).ToList(),
            }, ct));

        public async IAsyncEnumerable<LiveEvent> ReceiveAsync([EnumeratorCancellation] CancellationToken ct)
        {
            while (true)
            {
                LiveServerMessage? message;
                try
                {
                    message = await session.ReceiveAsync(ct);
                }
                catch (Exception ex) when (IsSessionError(ex))
                {
                    throw MapSessionError(ex);
                }
                if (message is null) yield break;
                foreach (var e in ToEvents(message)) yield return e;
            }
        }

        public ValueTask DisposeAsync() => session.DisposeAsync();

        private static async Task Wrap(Func<Task> send)
        {
            try { await send(); }
            catch (Exception ex) when (IsSessionError(ex)) { throw MapSessionError(ex); }
        }
    }
}
