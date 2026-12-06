using System.Net.WebSockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json.Nodes;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.KnowledgeBase;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Thông tin một phiên Live đã bắt tay xong. <see cref="Gemini"/> là phiên Gemini đầu tiên; endpoint dispose nó.</summary>
public record LiveSessionContext(Guid ConversationId, KbScope Scope, string SystemInstruction, string Model, ILiveSession Gemini, Guid LiveSessionId);

/// <summary>
/// Cầu nối client ↔ Gemini cho một phiên (scoped). Hai vòng lặp chạy song song, vòng nào kết thúc thì hủy vòng kia:
/// client → Gemini chỉ chuyển audio; Gemini → client chuyển audio/transcript, chạy tool, chốt và lưu từng lượt.
/// Mọi lần ghi DB (qua <see cref="ConversationStore"/>, dùng chung DbContext của request với LiveBudget) chỉ diễn ra
/// trong vòng Gemini → client hoặc sau khi cả hai vòng đã dừng, không bao giờ đồng thời.
/// </summary>
public class LiveSessionRunner(
    ToolRegistry tools, ConversationStore store, AdvisorDbContext db, TimeProvider clock, ILogger<LiveSessionRunner> log)
{
    /// <summary>Vì sao vòng Gemini → client dừng. <see cref="Error"/> chỉ có khi <see cref="Kind"/> là Failed.</summary>
    private enum GeminiEndKind { Cancelled, Closed, Failed }

    private sealed record GeminiEnd(GeminiEndKind Kind, Exception? Error = null);

    public async Task RunAsync(LiveSocket socket, LiveSessionContext ctx, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var turn = new Turn();
        var toolContext = new ToolContext(ctx.Scope, ctx.ConversationId);
        var clientLoop = PumpClientAsync(socket, ctx.Gemini, stop.Token);
        var geminiLoop = PumpGeminiAsync(socket, ctx, turn, toolContext, stop.Token);
        Exception? failure = null;
        try
        {
            var first = await Task.WhenAny(clientLoop, geminiLoop);
            // Gemini dừng trước (lỗi hoặc tự đóng phiên): báo client trước khi hủy vòng client,
            // vì hủy lần nhận WebSocket sẽ abort socket và không gửi được gì nữa.
            if (first == geminiLoop && geminiLoop.IsCompletedSuccessfully && geminiLoop.Result.Kind != GeminiEndKind.Cancelled)
                await OnGeminiLostAsync(socket, ctx, turn, geminiLoop.Result);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        stop.Cancel();
        try
        {
            // Hai vòng tự nuốt lỗi do chính ta hủy; lỗi còn lại là lỗi thật.
            await Task.WhenAll(clientLoop, geminiLoop);
        }
        catch (Exception ex)
        {
            failure ??= ex;
        }

        // Cả hai vòng đã dừng: lưu phần dở (nếu còn) mà không tranh DbContext với ai.
        await SaveTurnAsync(ctx, turn, coLoi: failure is not null);
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    /// <summary>
    /// Gemini mất (ReceiveAsync ném lỗi đã ánh xạ, hoặc Gemini tự đóng phiên): lưu phần dở với <c>CoLoi = true</c>,
    /// báo <c>fallback_to_chat gemini_loi</c> và đóng 1000. Task 5 mở rộng chỗ này để kết nối lại bằng resume handle.
    /// </summary>
    private async Task OnGeminiLostAsync(LiveSocket socket, LiveSessionContext ctx, Turn turn, GeminiEnd end)
    {
        // Chỉ ghi thông điệp đã ánh xạ, không ghi exception gốc (URL của SDK Live có thể chứa key).
        log.LogWarning("Phiên Live {LiveSessionId} mất Gemini: {Message}", ctx.LiveSessionId,
            end.Error?.Message ?? "Gemini đóng phiên");
        await SaveTurnAsync(ctx, turn, coLoi: true);
        await socket.SendJsonAsync(LiveProtocol.FallbackToChat("gemini_loi"), CancellationToken.None);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "gemini_loi");
    }

    /// <summary>Client → Gemini: audio đi thẳng; <c>stop</c> hoặc client đóng thì dừng; JSON khác bỏ qua. Không chạm DB.</summary>
    private static async Task PumpClientAsync(LiveSocket socket, ILiveSession gemini, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                switch (await socket.ReceiveAsync(ct))
                {
                    case ClientClosed:
                        return;
                    case ClientJson { Json: var j } when (string?)j["type"] == "stop":
                        return;
                    case ClientAudio a:
                        await gemini.SendAudioAsync(a.Pcm, ct);
                        break;
                }
            }
        }
        catch (Exception ex) when (IsTeardown(ex))
        {
            // Vòng Gemini đã dừng và hủy vòng này, hoặc client ngắt ngang: kết thúc bình thường, không phải lỗi.
        }
    }

    /// <summary>Gemini → client. Là nơi duy nhất ghi DB trong lúc phiên chạy.</summary>
    private async Task<GeminiEnd> PumpGeminiAsync(LiveSocket socket, LiveSessionContext ctx, Turn turn, ToolContext toolContext, CancellationToken ct)
    {
        try
        {
            await foreach (var e in ctx.Gemini.ReceiveAsync(ct))
            {
                switch (e)
                {
                    case LiveAudio a:
                        turn.FirstAudio ??= clock.GetTimestamp();
                        turn.AwaitingToolAnswer = false;
                        await socket.SendAudioAsync(a.Pcm24k, ct);
                        break;
                    case LiveInputTranscript t:
                        // Mảnh transcript vào có thể tới trễ, sau khi trợ lý đã nói hoặc gọi tool: khi đó không dời mốc nữa.
                        if (turn.FirstAudio is null && turn.ToolCallAt is null) turn.SpeechEnd = clock.GetTimestamp();
                        turn.In.Append(t.Text);
                        await socket.SendJsonAsync(LiveProtocol.TranscriptIn(t.Text), ct);
                        break;
                    case LiveOutputTranscript t:
                        turn.Out.Append(t.Text);
                        turn.AwaitingToolAnswer = false;
                        await socket.SendJsonAsync(LiveProtocol.TranscriptOut(t.Text), ct);
                        break;
                    case LiveToolCall call:
                        await RunToolsAsync(socket, ctx.Gemini, call, turn, toolContext, ct);
                        break;
                    case LiveInterrupted:
                        turn.Interrupted = true;
                        await socket.SendJsonAsync(LiveProtocol.Interrupted(), ct);
                        break;
                    case LiveResumptionHandle h:
                        await socket.SendJsonAsync(LiveProtocol.ResumeHandle(h.Handle), ct);
                        break;
                    case LiveTurnComplete:
                        await CompleteTurnAsync(socket, ctx, turn, ct);
                        break;
                    // LiveGoAway: Task 5 (kết nối lại).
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

    private async Task RunToolsAsync(LiveSocket socket, ILiveSession gemini, LiveToolCall call, Turn turn, ToolContext toolContext, CancellationToken ct)
    {
        turn.ToolCallAt ??= clock.GetTimestamp();
        var responses = new List<LiveToolResponse>();
        foreach (var c in call.Calls)
        {
            await socket.SendJsonAsync(LiveProtocol.ToolStatus(c.Name, "start"), ct);
            var result = await tools.InvokeAsync(c.Name, (JsonObject)c.Args.DeepClone(), toolContext, ct);
            await socket.SendJsonAsync(LiveProtocol.ToolStatus(c.Name, "end"), ct);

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
