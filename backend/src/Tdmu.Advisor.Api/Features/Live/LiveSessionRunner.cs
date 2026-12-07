using System.Net.WebSockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.KnowledgeBase;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Thông tin một phiên Live đã bắt tay xong. <see cref="Gemini"/> chỉ là phiên Gemini đầu tiên: khi nối lại, runner thay
/// phiên và dispose phiên cũ; phiên đang dùng là <see cref="LiveSessionRunner.Current"/>, endpoint dispose phiên đó.</summary>
public record LiveSessionContext(Guid ConversationId, KbScope Scope, string SystemInstruction, string Model, ILiveSession Gemini, Guid LiveSessionId);

/// <summary>
/// Cầu nối client ↔ Gemini cho một phiên (scoped). Hai vòng lặp chạy song song, vòng nào kết thúc thì hủy vòng kia:
/// client → Gemini chỉ chuyển audio; Gemini → client chuyển audio/transcript, chạy tool, chốt và lưu từng lượt.
/// Mọi lần ghi DB (qua <see cref="ConversationStore"/>, dùng chung DbContext của request với LiveBudget) chỉ diễn ra
/// trong vòng Gemini → client hoặc khi vòng đó đã dừng, không bao giờ đồng thời.
/// Phiên giới hạn <c>Live:MaxSessionMinutes</c> (đo bằng <see cref="TimeProvider"/>); client im lặng (không gửi khung nào)
/// quá <c>Live:ClientIdleSeconds</c> thì kết thúc như client đã đóng, để client nửa sống không giữ chỗ, phiên Gemini và ngân sách.
/// Gemini gửi GoAway hoặc rớt luồng thì nối lại bằng resume handle mới nhất, không báo client, chờ 250 ms × lần thử trước mỗi
/// lần; tối đa <see cref="MaxReconnectsWithoutEvent"/> lần liên tiếp mà phiên mới chưa gửi sự kiện nào (sự kiện đầu tiên của
/// phiên mới đặt lại bộ đếm).
/// </summary>
public class LiveSessionRunner(
    ToolRegistry tools, ConversationStore store, AdvisorDbContext db, ILiveClient live, IOptions<LiveOptions> options,
    TimeProvider clock, ILogger<LiveSessionRunner> log)
{
    public const string TimeCapCode = "het_thoi_gian";
    public const int MaxReconnectsWithoutEvent = 3;
    public static readonly TimeSpan ReconnectBackoff = TimeSpan.FromMilliseconds(250);

    /// <summary>Vì sao vòng Gemini → client dừng. <see cref="Error"/> chỉ có khi <see cref="Kind"/> là Failed.</summary>
    private enum GeminiEndKind { Cancelled, Closed, Failed, GoAway }

    private sealed record GeminiEnd(GeminiEndKind Kind, Exception? Error = null);

    private volatile ILiveSession? _current;
    private volatile string? _latestHandle;
    /// <summary>Số lần nối lại liên tiếp mà phiên mới chưa gửi sự kiện nào. Chỉ vòng Gemini và RunAsync (khi vòng đó đã dừng) chạm.</summary>
    private int _reconnectsWithoutEvent;
    /// <summary>Timestamp (<see cref="TimeProvider"/>) của khung client gần nhất.</summary>
    private long _lastClientFrame;

    /// <summary>Phiên Gemini đang dùng (sau khi nối lại thì khác <see cref="LiveSessionContext.Gemini"/>). Các phiên bị thay đã được
    /// runner dispose; endpoint dispose phiên này sau khi chốt live_session.</summary>
    public ILiveSession? Current => _current;

    public static string TimeCapText(int minutes) =>
        $"Phiên nói đã đạt thời lượng tối đa {minutes} phút. Bạn có thể bắt đầu phiên mới hoặc chuyển sang Chat.";

    public async Task RunAsync(LiveSocket socket, LiveSessionContext ctx, CancellationToken ct)
    {
        _current = ctx.Gemini;
        var maxMinutes = options.Value.MaxSessionMinutes;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Chỉ dừng phía Gemini (nhận sự kiện, tool). Gửi xuống client vẫn dùng stop.Token: hủy một lần gửi WebSocket đang chạy
        // sẽ abort socket, và khi hết giờ thì không báo được het_thoi_gian nữa.
        using var geminiStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var turn = new Turn();
        var toolContext = new ToolContext(ctx.Scope, ctx.ConversationId);
        // Hẹn giờ tạo trước hai vòng lặp: client nhận được khung đầu tiên do runner chuyển thì giờ đã chạy.
        var cap = maxMinutes > 0
            ? Task.Delay(TimeSpan.FromMinutes(maxMinutes), clock, stop.Token)
            : Task.Delay(Timeout.Infinite, stop.Token);
        _lastClientFrame = clock.GetTimestamp();
        var watchdog = WatchClientAsync(ctx, stop, options.Value.ClientIdleSeconds);
        var clientLoop = PumpClientAsync(socket, stop.Token);
        var geminiLoop = PumpGeminiAsync(socket, ctx, ctx.Gemini, turn, toolContext, geminiStop.Token, stop.Token);
        Exception? failure = null;
        try
        {
            while (true)
            {
                var first = await Task.WhenAny(clientLoop, geminiLoop, cap);
                if (first == cap)
                {
                    if (cap.IsCompletedSuccessfully)
                    {
                        // Dừng vòng Gemini trước, để lưu lượt dở mà không tranh DbContext với nó.
                        geminiStop.Cancel();
                        await geminiLoop;
                        await OnTimeCapAsync(socket, ctx, turn, maxMinutes);
                    }
                    break;
                }
                if (first != geminiLoop || !geminiLoop.IsCompletedSuccessfully || geminiLoop.Result.Kind == GeminiEndKind.Cancelled)
                    break;
                // Gemini dừng trước (GoAway, lỗi, hoặc tự đóng phiên): nối lại, hoặc báo client trước khi hủy vòng client,
                // vì hủy lần nhận WebSocket sẽ abort socket và không gửi được gì nữa.
                var next = await OnGeminiLostAsync(socket, ctx, turn, geminiLoop.Result, stop.Token);
                if (next is null) break;
                await ReplaceSessionAsync(next);
                geminiLoop = PumpGeminiAsync(socket, ctx, next, turn, toolContext, geminiStop.Token, stop.Token);
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        stop.Cancel();
        try
        {
            // Hai vòng tự nuốt lỗi do chính ta hủy; lỗi còn lại là lỗi thật.
            await Task.WhenAll(clientLoop, geminiLoop, watchdog);
        }
        catch (Exception ex)
        {
            failure ??= ex;
        }

        // Cả hai vòng đã dừng: lưu phần dở (nếu còn) mà không tranh DbContext với ai.
        await SaveTurnAsync(ctx, turn, coLoi: failure is not null);
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    /// <summary>Hết thời lượng: chốt lượt dở (không lỗi), báo <c>error het_thoi_gian</c> và đóng 1000. Vòng Gemini đã dừng.</summary>
    private async Task OnTimeCapAsync(LiveSocket socket, LiveSessionContext ctx, Turn turn, int minutes)
    {
        log.LogInformation("Phiên Live {LiveSessionId} đạt thời lượng tối đa {Minutes} phút", ctx.LiveSessionId, minutes);
        await SaveTurnAsync(ctx, turn, coLoi: false);
        await socket.SendJsonAsync(LiveProtocol.Error(TimeCapCode, TimeCapText(minutes)), CancellationToken.None);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, TimeCapCode);
    }

    /// <summary>
    /// Client im lặng quá <paramref name="seconds"/> giây (đo bằng <see cref="TimeProvider"/>): hủy <paramref name="stop"/>, phiên
    /// kết thúc như client đã đóng (hủy lần nhận WebSocket sẽ abort socket). <paramref name="seconds"/> &lt;= 0 thì tắt.
    /// </summary>
    private async Task WatchClientAsync(LiveSessionContext ctx, CancellationTokenSource stop, int seconds)
    {
        if (seconds <= 0) return;
        var limit = TimeSpan.FromSeconds(seconds);
        try
        {
            while (true)
            {
                var idle = clock.GetElapsedTime(Interlocked.Read(ref _lastClientFrame));
                if (idle >= limit)
                {
                    log.LogInformation("Phiên Live {LiveSessionId} kết thúc: client im lặng quá {Seconds} giây", ctx.LiveSessionId, seconds);
                    stop.Cancel();
                    return;
                }
                await Task.Delay(limit - idle, clock, stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Phiên đã kết thúc vì lý do khác.
        }
    }

    /// <summary>
    /// Gemini mất (GoAway, ReceiveAsync ném lỗi đã ánh xạ, hoặc Gemini tự đóng phiên). Có resume handle và chưa quá
    /// <see cref="MaxReconnectsWithoutEvent"/> lần nối lại liên tiếp không có sự kiện thì chờ 250 ms × lần thử rồi nối lại, cùng
    /// model, và trả về phiên mới (lượt dở giữ nguyên, client không được báo); việc nối lại không chạm DB nên an toàn dù vòng
    /// client vẫn chạy. Không có handle, hết lượt thử hoặc nối lại thất bại: lưu phần dở với <c>CoLoi = true</c>,
    /// báo <c>fallback_to_chat gemini_loi</c>, đóng 1000 và trả về null.
    /// </summary>
    private async Task<ILiveSession?> OnGeminiLostAsync(LiveSocket socket, LiveSessionContext ctx, Turn turn, GeminiEnd end, CancellationToken ct)
    {
        // Chỉ ghi thông điệp đã ánh xạ, không ghi exception gốc (URL của SDK Live có thể chứa key).
        var reason = end.Kind == GeminiEndKind.GoAway ? "GoAway" : end.Error?.Message ?? "Gemini đóng phiên";
        if (_latestHandle is { } handle && _reconnectsWithoutEvent < MaxReconnectsWithoutEvent)
        {
            var attempt = ++_reconnectsWithoutEvent;
            try
            {
                await Task.Delay(ReconnectBackoff * attempt, clock, ct);
                var next = await live.ConnectAsync(
                    LiveEndpoints.SessionConfig(ctx.Model, ctx.SystemInstruction, tools, options.Value, handle), ct);
                log.LogInformation("Phiên Live {LiveSessionId} đã nối lại Gemini (lần {Attempt}) sau: {Reason}", ctx.LiveSessionId, attempt, reason);
                return next;
            }
            catch (Exception ex) when (ex is GeminiUnavailableException or GeminiNotConfiguredException
                                       || (ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                log.LogWarning("Phiên Live {LiveSessionId} không nối lại được Gemini: {Message}", ctx.LiveSessionId,
                    ex is OperationCanceledException ? "kết nối client đã đóng" : ex.Message);
            }
        }
        log.LogWarning("Phiên Live {LiveSessionId} mất Gemini: {Message}", ctx.LiveSessionId, reason);
        await SaveTurnAsync(ctx, turn, coLoi: true);
        await socket.SendJsonAsync(LiveProtocol.FallbackToChat("gemini_loi"), CancellationToken.None);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "gemini_loi");
        return null;
    }

    /// <summary>Đặt phiên mới làm phiên hiện tại (vòng client gửi audio vào đó từ frame kế tiếp) rồi đóng phiên cũ.</summary>
    private async Task ReplaceSessionAsync(ILiveSession next)
    {
        var old = _current;
        _current = next;
        if (old is null) return;
        try { await old.DisposeAsync(); }
        catch (Exception ex) { log.LogWarning("Đóng phiên Gemini Live cũ lỗi: {Type}", ex.GetType().Name); }
    }

    /// <summary>Client → Gemini: audio đi thẳng vào phiên hiện tại; <c>stop</c> hoặc client đóng thì dừng; JSON khác bỏ qua. Không chạm DB.</summary>
    private async Task PumpClientAsync(LiveSocket socket, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var frame = await socket.ReceiveAsync(ct);
                Interlocked.Exchange(ref _lastClientFrame, clock.GetTimestamp());
                switch (frame)
                {
                    case ClientClosed:
                        return;
                    case ClientJson { Json: var j } when (string?)j["type"] == "stop":
                        return;
                    case ClientAudio a:
                        try
                        {
                            await _current!.SendAudioAsync(a.Pcm, ct);
                        }
                        catch (GeminiUnavailableException) when (!ct.IsCancellationRequested)
                        {
                            // Phiên Gemini vừa rớt hoặc đang được thay: bỏ frame này; vòng Gemini lo nối lại hoặc báo client.
                        }
                        break;
                }
            }
        }
        catch (Exception ex) when (IsTeardown(ex))
        {
            // Vòng Gemini đã dừng và hủy vòng này, hoặc client ngắt ngang: kết thúc bình thường, không phải lỗi.
        }
    }

    /// <summary>Gemini → client trên một phiên Gemini. Là nơi duy nhất ghi DB trong lúc phiên chạy. <paramref name="ct"/> dừng phía
    /// Gemini (nhận sự kiện, tool); <paramref name="sendCt"/> chỉ dùng cho các lần gửi xuống client.</summary>
    private async Task<GeminiEnd> PumpGeminiAsync(LiveSocket socket, LiveSessionContext ctx, ILiveSession gemini, Turn turn,
        ToolContext toolContext, CancellationToken ct, CancellationToken sendCt)
    {
        try
        {
            await foreach (var e in gemini.ReceiveAsync(ct))
            {
                _reconnectsWithoutEvent = 0;
                switch (e)
                {
                    case LiveAudio a:
                        turn.FirstAudio ??= clock.GetTimestamp();
                        turn.AwaitingToolAnswer = false;
                        await socket.SendAudioAsync(a.Pcm24k, sendCt);
                        break;
                    case LiveInputTranscript t:
                        // Mảnh transcript vào có thể tới trễ, sau khi trợ lý đã nói hoặc gọi tool: khi đó không dời mốc nữa.
                        if (turn.FirstAudio is null && turn.ToolCallAt is null) turn.SpeechEnd = clock.GetTimestamp();
                        turn.In.Append(t.Text);
                        await socket.SendJsonAsync(LiveProtocol.TranscriptIn(t.Text), sendCt);
                        break;
                    case LiveOutputTranscript t:
                        turn.Out.Append(t.Text);
                        turn.AwaitingToolAnswer = false;
                        await socket.SendJsonAsync(LiveProtocol.TranscriptOut(t.Text), sendCt);
                        break;
                    case LiveToolCall call:
                        await RunToolsAsync(socket, gemini, call, turn, toolContext, ct, sendCt);
                        break;
                    case LiveInterrupted:
                        turn.Interrupted = true;
                        await socket.SendJsonAsync(LiveProtocol.Interrupted(), sendCt);
                        break;
                    case LiveResumptionHandle h:
                        _latestHandle = h.Handle;
                        await socket.SendJsonAsync(LiveProtocol.ResumeHandle(h.Handle), sendCt);
                        break;
                    case LiveTurnComplete:
                        await CompleteTurnAsync(socket, ctx, turn, sendCt);
                        break;
                    case LiveGoAway:
                        // Nối lại ngay bằng handle mới nhất (RunAsync), không đợi Gemini cắt.
                        return new GeminiEnd(GeminiEndKind.GoAway);
                }
            }
            return new GeminiEnd(ct.IsCancellationRequested ? GeminiEndKind.Cancelled : GeminiEndKind.Closed);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && (IsTeardown(ex) || ex is GeminiUnavailableException))
        {
            return new GeminiEnd(GeminiEndKind.Cancelled);
        }
        catch (Exception ex) when (ex is GeminiUnavailableException or GeminiNotConfiguredException)
        {
            return new GeminiEnd(GeminiEndKind.Failed, ex);
        }
    }

    private async Task RunToolsAsync(LiveSocket socket, ILiveSession gemini, LiveToolCall call, Turn turn, ToolContext toolContext,
        CancellationToken ct, CancellationToken sendCt)
    {
        turn.ToolCallAt ??= clock.GetTimestamp();
        var responses = new List<LiveToolResponse>();
        foreach (var c in call.Calls)
        {
            await socket.SendJsonAsync(LiveProtocol.ToolStatus(c.Name, "start"), sendCt);
            var result = await tools.InvokeAsync(c.Name, (JsonObject)c.Args.DeepClone(), toolContext, ct);
            await socket.SendJsonAsync(LiveProtocol.ToolStatus(c.Name, "end"), sendCt);

            // Cùng dạng với ChatOrchestrator; ConversationStore che SĐT/email trước khi lưu.
            turn.ToolCalls.Add(new JsonObject { ["name"] = c.Name, ["args"] = c.Args.DeepClone(), ["ket_qua"] = result.KetQua });
            foreach (var n in result.Nguon)
                if (!turn.Sources.Contains(n)) turn.Sources.Add(n);
            responses.Add(new LiveToolResponse(c.Id, c.Name, result.ToJson()));
        }
        await gemini.SendToolResponsesAsync(responses, ct);
        turn.AwaitingToolAnswer = true;
    }

    private async Task CompleteTurnAsync(LiveSocket socket, LiveSessionContext ctx, Turn turn, CancellationToken ct)
    {
        // Sau tool response, Gemini có thể báo turnComplete trước khi nói câu trả lời (kể cả khi đã nói một câu dẫn
        // trước lúc gọi tool): chờ lượt nói kế tiếp. Lượt bị ngắt thì chốt luôn, không gộp vào lượt sau.
        if (turn.AwaitingToolAnswer && !turn.Interrupted) return;
        if (turn.IsEmpty) return;

        var sources = turn.Sources.ToList();
        var assistant = await SaveTurnAsync(ctx, turn, coLoi: false);
        // Lượt chỉ có transcript vào (không có tin assistant) hoặc lưu lỗi: không có messageId để gửi turn_end.
        if (assistant is null) return;
        if (sources.Count > 0) await socket.SendJsonAsync(LiveProtocol.Citations(sources), ct);
        await socket.SendJsonAsync(LiveProtocol.TurnEnd(assistant.Id), ct);
    }

    /// <summary>
    /// Lưu lượt hiện tại (tin <c>user</c> nếu có transcript vào, rồi tin <c>assistant</c> nếu có đầu ra hoặc tool call)
    /// và reset bộ đệm; trả về tin <c>assistant</c> (null nếu không có). Lượt rỗng thì không lưu. Không hủy được (giống ChatOrchestrator): hủy giữa SaveChanges dễ lưu dở.
    /// Lỗi lưu được ghi log và dọn ChangeTracker, để LiveBudget.FinishAsync ở endpoint vẫn lưu được.
    /// </summary>
    private async Task<Message?> SaveTurnAsync(LiveSessionContext ctx, Turn turn, bool coLoi)
    {
        if (turn.IsEmpty) return null;
        var userText = turn.In.ToString().Trim();
        var assistantText = turn.Out.ToString().Trim();
        var toolCalls = turn.ToolCalls;
        var saveAssistant = turn.HasOutput || toolCalls.Count > 0;
        var latency = turn.Latency(clock);
        turn.Reset();
        try
        {
            if (userText.Length > 0)
                await store.AddAsync(ctx.ConversationId, "user", LiveEndpoints.Kenh, userText, null, null, false, CancellationToken.None);
            if (!saveAssistant) return null;
            return await store.AddAsync(ctx.ConversationId, "assistant", LiveEndpoints.Kenh, assistantText, toolCalls, latency, coLoi, CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Không lưu được lượt Live của hội thoại {ConversationId}", ctx.ConversationId);
            db.ChangeTracker.Clear();
            return null;
        }
    }

    private static bool IsTeardown(Exception ex) =>
        ex is OperationCanceledException or ObjectDisposedException or WebSocketException;

    /// <summary>Bộ đệm một lượt. Mốc thời gian là timestamp của <see cref="TimeProvider"/>.</summary>
    private sealed class Turn
    {
        public StringBuilder In { get; } = new();
        public StringBuilder Out { get; } = new();
        public JsonArray ToolCalls { get; private set; } = [];
        public List<NguonRef> Sources { get; } = [];
        public long? SpeechEnd { get; set; }
        public long? ToolCallAt { get; set; }
        public long? FirstAudio { get; set; }
        public bool Interrupted { get; set; }
        /// <summary>Đã gửi tool response mà Gemini chưa nói gì sau đó.</summary>
        public bool AwaitingToolAnswer { get; set; }

        public bool HasOutput => Out.Length > 0 || FirstAudio is not null;

        public bool IsEmpty => In.Length == 0 && !HasOutput && ToolCallAt is null;

        /// <summary><c>{tool_call, first_audio}</c>: số ms tính từ <see cref="SpeechEnd"/>, null nếu thiếu mốc hoặc ra số âm.</summary>
        public JsonObject Latency(TimeProvider clock) => new()
        {
            ["tool_call"] = Since(clock, ToolCallAt),
            ["first_audio"] = Since(clock, FirstAudio),
        };

        private long? Since(TimeProvider clock, long? mark)
        {
            if (SpeechEnd is not { } start || mark is not { } end) return null;
            var ms = (long)clock.GetElapsedTime(start, end).TotalMilliseconds;
            return ms < 0 ? null : ms;
        }

        public void Reset()
        {
            In.Clear();
            Out.Clear();
            ToolCalls = [];
            Sources.Clear();
            SpeechEnd = ToolCallAt = FirstAudio = null;
            Interrupted = AwaitingToolAnswer = false;
        }
    }
}
