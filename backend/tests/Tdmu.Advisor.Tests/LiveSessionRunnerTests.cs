using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class LiveSessionRunnerTests(ApiFactory f)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Một khung server gửi: <see cref="Json"/> cho khung chữ, <see cref="Binary"/> cho audio, <see cref="Close"/> khi đóng.</summary>
    private record Frame(JsonObject? Json, byte[]? Binary, WebSocketCloseStatus? Close)
    {
        public string? Type => (string?)Json?["type"];
    }

    private async Task<(WebSocket Ws, Guid ConversationId, FakeLiveSession Session)> StartAsync()
    {
        await KbSeed.SeedReleaseAsync(f);
        var client = f.Server.CreateWebSocketClient();
        WebSocket ws;
        using (var cts = new CancellationTokenSource(Wait))
            ws = await client.ConnectAsync(new Uri("ws://localhost/ws/live"), cts.Token);
        await SendJsonAsync(ws, new JsonObject { ["type"] = "start", ["consent"] = true });
        var ready = await ReceiveAsync(ws);
        Assert.Equal("ready", ready.Type);
        return (ws, Guid.Parse((string)ready.Json!["conversationId"]!), f.Live.Last);
    }

    private static async Task SendJsonAsync(WebSocket ws, JsonObject o)
    {
        using var cts = new CancellationTokenSource(Wait);
        await ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, cts.Token);
    }

    private static async Task<Frame> ReceiveAsync(WebSocket ws)
    {
        using var cts = new CancellationTokenSource(Wait);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) return new Frame(null, null, r.CloseStatus);
            ms.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            return r.MessageType == WebSocketMessageType.Text
                ? new Frame((JsonObject)JsonNode.Parse(ms.ToArray())!, null, null)
                : new Frame(null, ms.ToArray(), null);
        }
    }

    /// <summary>Đọc các khung tới khi gặp khung chữ <paramref name="type"/> (kể cả khung đó).</summary>
    private static async Task<List<Frame>> ReceiveUntilAsync(WebSocket ws, string type)
    {
        var frames = new List<Frame>();
        while (true)
        {
            var fr = await ReceiveAsync(ws);
            if (fr.Close is not null) throw new InvalidOperationException($"Socket đóng ({fr.Close}) trước khi nhận {type}");
            frames.Add(fr);
            if (fr.Type == type) return frames;
        }
    }

    /// <summary>Đọc tới khung đóng (kể cả khung đó).</summary>
    private static async Task<List<Frame>> ReceiveUntilCloseAsync(WebSocket ws)
    {
        var frames = new List<Frame>();
        while (true)
        {
            var fr = await ReceiveAsync(ws);
            frames.Add(fr);
            if (fr.Close is not null) return frames;
        }
    }

    /// <summary>Gửi stop, chờ đóng 1000 và chờ server dọn xong phiên (trả chỗ), để không lấn sang test sau.</summary>
    private async Task<List<Frame>> StopAsync(WebSocket ws)
    {
        await SendJsonAsync(ws, new JsonObject { ["type"] = "stop" });
        var frames = await ReceiveUntilCloseAsync(ws);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        await DrainAsync();
        return frames;
    }

    /// <summary>Chờ server trả chỗ và dispose phiên Gemini; endpoint dispose sau khi chốt live_session, nên test sau
    /// reset DB không đè lên lần chốt đó.</summary>
    private async Task DrainAsync()
    {
        await f.Live.Last.WaitUntilAsync(x => x.Disposed, Wait);
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        var deadline = DateTime.UtcNow + Wait;
        while (gate.Active != 0)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Server chưa trả chỗ phiên Live");
            await Task.Delay(20);
        }
    }

    private async Task<List<Message>> MessagesAsync(Guid conversationId)
    {
        using var s = f.Services.CreateScope();
        return await s.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<Message>().AsNoTracking()
            .Where(m => m.ConversationId == conversationId).OrderBy(m => m.TaoLuc).ThenBy(m => m.VaiTro == "assistant")
            .ToListAsync();
    }

    private static LiveToolCall DiemChuanCall(string id = "c1") =>
        new([new LiveFunctionCall(id, "tra_diem_chuan", new JsonObject { ["nganh"] = "Công nghệ thông tin" })]);

    [Fact]
    public async Task Client_audio_frames_reach_gemini_in_order()
    {
        var (ws, _, session) = await StartAsync();
        for (byte i = 1; i <= 3; i++)
        {
            var frame = new byte[1280];
            frame[0] = i;
            await ws.SendAsync(frame, WebSocketMessageType.Binary, true, CancellationToken.None);
        }
        await session.WaitUntilAsync(x => x.Audio.Count == 3, Wait);
        Assert.Equal(new byte[] { 1, 2, 3 }, session.Audio.Select(a => a[0]).ToArray());
        Assert.All(session.Audio, a => Assert.Equal(1280, a.Length));
        await StopAsync(ws);
    }

    [Fact]
    public async Task Gemini_audio_is_forwarded_as_binary()
    {
        var (ws, _, session) = await StartAsync();
        session.Emit(new LiveAudio([1, 2, 3, 4]));
        var fr = await ReceiveAsync(ws);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, fr.Binary);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Tool_call_runs_registry_and_sends_response_with_id()
    {
        var (ws, _, session) = await StartAsync();
        session.Emit(DiemChuanCall());

        var start = await ReceiveAsync(ws);
        Assert.Equal("tool_status", start.Type);
        Assert.Equal("tra_diem_chuan", (string?)start.Json!["name"]);
        Assert.Equal("start", (string?)start.Json["state"]);
        var end = await ReceiveAsync(ws);
        Assert.Equal("tool_status", end.Type);
        Assert.Equal("end", (string?)end.Json!["state"]);

        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        var response = session.ToolResponses[0];
        Assert.Equal("c1", response.Id);
        Assert.Equal("tra_diem_chuan", response.Name);
        Assert.Equal("ok", (string?)response.Response["ket_qua"]);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Turn_complete_after_tool_call_without_output_does_not_end_turn()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(DiemChuanCall());
        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        session.Emit(new LiveTurnComplete());
        session.Emit(new LiveOutputTranscript("Điểm chuẩn ngành Công nghệ thông tin năm 2026 là 21,5."));
        session.Emit(new LiveAudio([9, 9]));
        session.Emit(new LiveTurnComplete());

        var frames = await ReceiveUntilAsync(ws, "turn_end");
        frames.AddRange(await StopAsync(ws));
        Assert.Single(frames, x => x.Type == "turn_end");

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Contains("Điểm chuẩn", assistant.NoiDung);
        Assert.Equal("live", assistant.Kenh);
        Assert.False(assistant.CoLoi);
        var call = assistant.ToolCalls!.AsArray()[0]!;
        Assert.Equal("tra_diem_chuan", (string?)call["name"]);
        Assert.Equal("Công nghệ thông tin", (string?)call["args"]!["nganh"]);
        Assert.Equal("ok", (string?)call["ket_qua"]);
        Assert.Equal(assistant.Id, Guid.Parse((string)frames.Single(x => x.Type == "turn_end").Json!["messageId"]!));
    }

    [Fact]
    public async Task Turn_saves_user_and_assistant_with_live_channel_and_masked_pii()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveInputTranscript("số tôi "));
        session.Emit(new LiveInputTranscript("0912345678"));
        session.Emit(new LiveOutputTranscript("Mình đã ghi nhận."));
        session.Emit(new LiveTurnComplete());

        var frames = await ReceiveUntilAsync(ws, "turn_end");
        Assert.Equal(["số tôi ", "0912345678"], frames.Where(x => x.Type == "transcript_in").Select(x => (string)x.Json!["text"]!));
        Assert.Equal(["Mình đã ghi nhận."], frames.Where(x => x.Type == "transcript_out").Select(x => (string)x.Json!["text"]!));

        var msgs = await MessagesAsync(convId);
        Assert.Equal(2, msgs.Count);
        var user = Assert.Single(msgs, m => m.VaiTro == "user");
        Assert.Equal("số tôi [SĐT]", user.NoiDung);
        Assert.Equal("live", user.Kenh);
        var assistant = Assert.Single(msgs, m => m.VaiTro == "assistant");
        Assert.Equal("Mình đã ghi nhận.", assistant.NoiDung);
        Assert.Equal("live", assistant.Kenh);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Citations_sent_before_turn_end_when_tools_returned_sources()
    {
        var (ws, _, session) = await StartAsync();
        session.Emit(DiemChuanCall());
        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        session.Emit(new LiveOutputTranscript("Điểm chuẩn là 21,5."));
        session.Emit(new LiveTurnComplete());

        var frames = await ReceiveUntilAsync(ws, "turn_end");
        var citations = frames.FindIndex(x => x.Type == "citations");
        Assert.True(citations >= 0, "thiếu khung citations");
        Assert.Equal(frames.Count - 2, citations);
        var item = Assert.Single(frames[citations].Json!["items"]!.AsArray())!;
        Assert.Equal("Thông báo điểm chuẩn 2026", (string?)item["ten"]);
        Assert.Equal("https://x.test/dc", (string?)item["url"]);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Latency_recorded_from_last_input_transcript()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveInputTranscript("Điểm chuẩn "));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromMilliseconds(500));
        session.Emit(new LiveInputTranscript("ngành CNTT?"));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromMilliseconds(250));
        session.Emit(DiemChuanCall());
        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        f.Clock.Advance(TimeSpan.FromMilliseconds(1000));
        session.Emit(new LiveAudio([1, 2]));
        session.Emit(new LiveTurnComplete());
        await ReceiveUntilAsync(ws, "turn_end");

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal(250, (long)assistant.LatencyMs!["tool_call"]!);
        Assert.Equal(1250, (long)assistant.LatencyMs["first_audio"]!);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Latency_is_null_when_a_mark_is_missing()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Xin chào."));
        session.Emit(new LiveTurnComplete());
        await ReceiveUntilAsync(ws, "turn_end");

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Null(assistant.LatencyMs!["tool_call"]);
        Assert.Null(assistant.LatencyMs["first_audio"]);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Interrupted_turn_saves_partial_transcript()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Học phí năm nay "));
        session.Emit(new LiveInterrupted());
        session.Emit(new LiveTurnComplete());

        var frames = await ReceiveUntilAsync(ws, "turn_end");
        var interrupted = frames.FindIndex(x => x.Type == "interrupted");
        Assert.True(interrupted >= 0 && interrupted < frames.Count - 1, "phải nhận interrupted trước turn_end");
        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Học phí năm nay", assistant.NoiDung);
        Assert.False(assistant.CoLoi);

        // Lượt sau vẫn chạy bình thường.
        session.Emit(new LiveOutputTranscript("Lượt mới."));
        session.Emit(new LiveTurnComplete());
        await ReceiveUntilAsync(ws, "turn_end");
        Assert.Equal(2, (await MessagesAsync(convId)).Count(m => m.VaiTro == "assistant"));
        await StopAsync(ws);
    }

    [Fact]
    public async Task Resumption_handle_is_forwarded_to_client()
    {
        var (ws, _, session) = await StartAsync();
        session.Emit(new LiveResumptionHandle("h-1"));
        var fr = await ReceiveAsync(ws);
        Assert.Equal("resume_handle", fr.Type);
        Assert.Equal("h-1", (string?)fr.Json!["handle"]);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Stop_message_ends_session_with_close_1000()
    {
        var (ws, _, session) = await StartAsync();
        await SendJsonAsync(ws, new JsonObject { ["type"] = "ping" }); // JSON khác bị bỏ qua
        await StopAsync(ws);
        await session.WaitUntilAsync(x => x.Disposed, Wait);
    }

    [Fact]
    public async Task Stop_mid_turn_saves_partial_turn_without_error_flag()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveInputTranscript("Cho mình hỏi"));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        await StopAsync(ws);

        var msgs = await MessagesAsync(convId);
        var user = Assert.Single(msgs);
        Assert.Equal("user", user.VaiTro);
        Assert.Equal("Cho mình hỏi", user.NoiDung);
        Assert.False(user.CoLoi);
    }

    [Fact]
    public async Task Abrupt_client_abort_saves_partial_turn_without_error_flag()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Học phí "));
        Assert.Equal("transcript_out", (await ReceiveAsync(ws)).Type);
        ws.Abort();
        await DrainAsync();

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Học phí", assistant.NoiDung);
        Assert.False(assistant.CoLoi);
    }

    [Fact]
    public async Task Spoken_preamble_before_tool_call_does_not_end_turn_early()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Để mình tra cứu. "));
        session.Emit(DiemChuanCall());
        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        session.Emit(new LiveTurnComplete());
        session.Emit(new LiveOutputTranscript("Điểm chuẩn là 21,5."));
        session.Emit(new LiveTurnComplete());

        var frames = await ReceiveUntilAsync(ws, "turn_end");
        Assert.Contains(frames, x => x.Type == "citations");
        frames.AddRange(await StopAsync(ws));
        Assert.Single(frames, x => x.Type == "turn_end");

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Để mình tra cứu. Điểm chuẩn là 21,5.", assistant.NoiDung);
        Assert.Equal("tra_diem_chuan", (string?)assistant.ToolCalls!.AsArray()[0]!["name"]);
    }

    [Fact]
    public async Task Late_input_transcript_does_not_move_speech_end_after_output_started()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveInputTranscript("Học phí "));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromMilliseconds(400));
        session.Emit(new LiveAudio([1, 2]));
        Assert.NotNull((await ReceiveAsync(ws)).Binary);
        f.Clock.Advance(TimeSpan.FromMilliseconds(200));
        session.Emit(new LiveInputTranscript("bao nhiêu?"));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        session.Emit(new LiveTurnComplete());
        await ReceiveUntilAsync(ws, "turn_end");

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal(400, (long)assistant.LatencyMs!["first_audio"]!);
        var user = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "user");
        Assert.Equal("Học phí bao nhiêu?", user.NoiDung);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Interrupted_tool_turn_completes_and_next_turn_is_separate()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(DiemChuanCall());
        await session.WaitUntilAsync(x => x.ToolResponses.Count == 1, Wait);
        session.Emit(new LiveInterrupted());
        session.Emit(new LiveTurnComplete());
        var first = await ReceiveUntilAsync(ws, "turn_end");
        Assert.Contains(first, x => x.Type == "interrupted");

        session.Emit(new LiveOutputTranscript("Lượt mới."));
        session.Emit(new LiveTurnComplete());
        await ReceiveUntilAsync(ws, "turn_end");

        var assistants = (await MessagesAsync(convId)).Where(m => m.VaiTro == "assistant").ToList();
        Assert.Equal(2, assistants.Count);
        Assert.Equal("tra_diem_chuan", (string?)assistants[0].ToolCalls!.AsArray()[0]!["name"]);
        Assert.Equal("Lượt mới.", assistants[1].NoiDung);
        Assert.Empty(assistants[1].ToolCalls!.AsArray());
        await StopAsync(ws);
    }

    [Fact]
    public async Task Gemini_failure_saves_partial_turn_and_falls_back_to_chat()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Điểm chuẩn "));
        Assert.Equal("transcript_out", (await ReceiveAsync(ws)).Type);
        session.Fail(new GeminiUnavailableException(503));

        var frames = await ReceiveUntilCloseAsync(ws);
        Assert.Equal("fallback_to_chat", frames[^2].Type);
        Assert.Equal("gemini_loi", (string?)frames[^2].Json!["reason"]);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        await DrainAsync();

        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Điểm chuẩn", assistant.NoiDung);
        Assert.True(assistant.CoLoi);
    }

    /// <summary>Tua đồng hồ từng bước nhỏ (cho qua thời gian chờ trước khi nối lại Gemini) tới khi <paramref name="done"/> đúng.
    /// Bước nhỏ để không chạm hạn im lặng của client.</summary>
    private async Task AdvanceUntilAsync(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(what);
            f.Clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(10);
        }
    }

    private Task WaitForOpenedAsync(int count) =>
        AdvanceUntilAsync(() => f.Live.Opened.Count >= count, $"Chưa mở đủ {count} phiên Gemini");

    private static FakeLiveSession ClosedSession()
    {
        var s = new FakeLiveSession();
        s.Complete();
        return s;
    }

    private async Task<LiveSessionRecord> LiveRecordAsync(Guid conversationId)
    {
        using var s = f.Services.CreateScope();
        return await s.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<LiveSessionRecord>().AsNoTracking()
            .SingleAsync(r => r.ConversationId == conversationId);
    }

    [Fact]
    public async Task Session_time_cap_sends_het_thoi_gian_and_closes()
    {
        // Tua 10 phút một lần sẽ chạm hạn im lặng của client trước: tắt hạn đó trong test này.
        var options = f.Services.GetRequiredService<IOptions<LiveOptions>>().Value;
        var idle = options.ClientIdleSeconds;
        options.ClientIdleSeconds = 0;
        try
        {
            await TimeCapAsync();
        }
        finally
        {
            options.ClientIdleSeconds = idle;
        }
    }

    private async Task TimeCapAsync()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveInputTranscript("Cho mình hỏi"));
        Assert.Equal("transcript_in", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromMinutes(10));

        var frames = await ReceiveUntilCloseAsync(ws);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        var error = frames[^2];
        Assert.Equal("error", error.Type);
        Assert.Equal("het_thoi_gian", (string?)error.Json!["code"]);
        Assert.Equal("Phiên nói đã đạt thời lượng tối đa 10 phút. Bạn có thể bắt đầu phiên mới hoặc chuyển sang Chat.",
            (string?)error.Json["title"]);
        await DrainAsync();

        var user = Assert.Single(await MessagesAsync(convId));
        Assert.Equal("Cho mình hỏi", user.NoiDung);
        Assert.False(user.CoLoi);
    }

    [Fact]
    public async Task GoAway_reconnects_gemini_with_latest_handle_transparently()
    {
        var (ws, _, first) = await StartAsync();
        first.Emit(new LiveResumptionHandle("h1"));
        first.Emit(new LiveResumptionHandle("h2"));
        first.Emit(new LiveGoAway(TimeSpan.FromSeconds(30)));
        var frames = new List<Frame> { await ReceiveAsync(ws), await ReceiveAsync(ws) };
        await WaitForOpenedAsync(2);

        Assert.Equal("h2", f.Live.Connects[^1].ResumeHandle);
        var second = f.Live.Last;
        Assert.NotSame(first, second);
        Assert.Equal(first.Config!.Model, second.Config!.Model);
        Assert.Equal(first.Config.SystemInstruction, second.Config.SystemInstruction);
        await first.WaitUntilAsync(x => x.Disposed, Wait);

        await ws.SendAsync(new byte[1280], WebSocketMessageType.Binary, true, CancellationToken.None);
        await second.WaitUntilAsync(x => x.Audio.Count == 1, Wait);
        second.Emit(new LiveOutputTranscript("Tiếp tục."));
        frames.Add(await ReceiveAsync(ws));
        Assert.Equal("transcript_out", frames[^1].Type);

        frames.AddRange(await StopAsync(ws));
        Assert.DoesNotContain(frames, x => x.Type == "fallback_to_chat");
        Assert.Empty(first.Audio);
    }

    [Fact]
    public async Task Gemini_drop_without_handle_sends_fallback_to_chat()
    {
        var (ws, _, session) = await StartAsync();
        session.Complete();

        var frames = await ReceiveUntilCloseAsync(ws);
        Assert.Equal("fallback_to_chat", frames[^2].Type);
        Assert.Equal("gemini_loi", (string?)frames[^2].Json!["reason"]);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        await DrainAsync();
        Assert.Single(f.Live.Connects);
    }

    [Fact]
    public async Task Failed_reconnect_saves_partial_turn_and_falls_back_to_chat()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveResumptionHandle("h1"));
        session.Emit(new LiveOutputTranscript("Học phí "));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        Assert.Equal("transcript_out", (await ReceiveAsync(ws)).Type);
        f.Live.FailConnect = new GeminiUnavailableException(503);
        session.Fail(new GeminiUnavailableException(503));

        var receive = ReceiveUntilCloseAsync(ws);
        await AdvanceUntilAsync(() => receive.IsCompleted, "Chưa nhận khung đóng"); // qua thời gian chờ trước khi nối lại
        var frames = await receive;
        Assert.Equal("fallback_to_chat", frames[^2].Type);
        Assert.Equal("gemini_loi", (string?)frames[^2].Json!["reason"]);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        await DrainAsync();

        Assert.Equal(2, f.Live.Connects.Count);
        Assert.Equal("h1", f.Live.Connects[1].ResumeHandle);
        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Học phí", assistant.NoiDung);
        Assert.True(assistant.CoLoi);
    }

    [Fact]
    public async Task Each_successful_reconnect_allows_one_more_on_next_drop()
    {
        var (ws, convId, first) = await StartAsync();
        first.Emit(new LiveResumptionHandle("h1"));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        first.Fail(new GeminiUnavailableException(null));
        await WaitForOpenedAsync(2);

        var second = f.Live.Last;
        second.Emit(new LiveResumptionHandle("h2"));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        second.Complete();
        await WaitForOpenedAsync(3);
        Assert.Equal(["h1", "h2"], f.Live.Connects.Skip(1).Select(c => c.ResumeHandle));

        var third = f.Live.Last;
        third.Emit(new LiveOutputTranscript("Vẫn ở đây."));
        third.Emit(new LiveTurnComplete());
        var frames = await ReceiveUntilAsync(ws, "turn_end");
        frames.AddRange(await StopAsync(ws));
        Assert.DoesNotContain(frames, x => x.Type == "fallback_to_chat");
        Assert.True(first.Disposed && second.Disposed);
        Assert.False(Assert.Single(await MessagesAsync(convId)).CoLoi);
    }

    [Fact]
    public async Task Silent_client_ends_session_after_idle_timeout()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Xin chào "));
        // Runner đã chuyển khung đầu tiên: hạn im lặng đã được hẹn giờ.
        Assert.Equal("transcript_out", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(100);
        Assert.False(session.Disposed);

        f.Clock.Advance(TimeSpan.FromSeconds(1));
        await DrainAsync();
        Assert.NotNull((await LiveRecordAsync(convId)).KetThuc);
        var assistant = Assert.Single(await MessagesAsync(convId), m => m.VaiTro == "assistant");
        Assert.Equal("Xin chào", assistant.NoiDung);
        Assert.False(assistant.CoLoi);
    }

    [Fact]
    public async Task Client_frame_resets_idle_timeout()
    {
        var (ws, convId, session) = await StartAsync();
        session.Emit(new LiveOutputTranscript("Xin chào"));
        Assert.Equal("transcript_out", (await ReceiveAsync(ws)).Type);
        f.Clock.Advance(TimeSpan.FromSeconds(10));
        await ws.SendAsync(new byte[1280], WebSocketMessageType.Binary, true, CancellationToken.None);
        await session.WaitUntilAsync(x => x.Audio.Count == 1, Wait);

        f.Clock.Advance(TimeSpan.FromSeconds(10)); // 20 giây từ đầu, 10 giây từ khung audio
        await Task.Delay(100);
        Assert.False(session.Disposed);

        f.Clock.Advance(TimeSpan.FromSeconds(5));
        await DrainAsync();
        Assert.NotNull((await LiveRecordAsync(convId)).KetThuc);
    }

    [Fact]
    public async Task Reconnect_waits_backoff_before_connecting()
    {
        var (ws, _, first) = await StartAsync();
        first.Emit(new LiveResumptionHandle("h1"));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        first.Complete();
        await Task.Delay(200); // runner đã thấy Gemini mất và đang chờ
        f.Clock.Advance(TimeSpan.FromMilliseconds(249));
        await Task.Delay(100);
        Assert.Single(f.Live.Connects);

        f.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await WaitForOpenedAsync(2);
        await StopAsync(ws);
    }

    [Fact]
    public async Task Reconnects_without_events_give_up_after_three_attempts()
    {
        var (ws, convId, first) = await StartAsync();
        for (var i = 0; i < 5; i++) f.Live.Sessions.Enqueue(ClosedSession);
        first.Emit(new LiveResumptionHandle("h1"));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        first.Complete();

        var receive = ReceiveUntilCloseAsync(ws);
        await AdvanceUntilAsync(() => receive.IsCompleted, "Chưa nhận khung đóng");
        var frames = await receive;
        Assert.Equal("fallback_to_chat", frames[^2].Type);
        Assert.Equal("gemini_loi", (string?)frames[^2].Json!["reason"]);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, frames[^1].Close);
        await DrainAsync();

        Assert.Equal(4, f.Live.Connects.Count); // phiên đầu + 3 lần nối lại
        Assert.All(f.Live.Connects.Skip(1), c => Assert.Equal("h1", c.ResumeHandle));
        Assert.All(f.Live.Opened, x => Assert.True(x.Disposed));
        Assert.NotNull((await LiveRecordAsync(convId)).KetThuc);
    }

    [Fact]
    public async Task Event_from_new_session_resets_reconnect_attempts()
    {
        var (ws, _, first) = await StartAsync();
        f.Live.Sessions.Enqueue(ClosedSession);
        f.Live.Sessions.Enqueue(ClosedSession);
        f.Live.Sessions.Enqueue(() =>
        {
            var s = new FakeLiveSession();
            s.Emit(new LiveResumptionHandle("h2"));
            s.Complete();
            return s;
        });
        for (var i = 0; i < 3; i++) f.Live.Sessions.Enqueue(ClosedSession);
        first.Emit(new LiveResumptionHandle("h1"));
        Assert.Equal("resume_handle", (await ReceiveAsync(ws)).Type);
        first.Complete();

        var receive = ReceiveUntilCloseAsync(ws);
        await AdvanceUntilAsync(() => receive.IsCompleted, "Chưa nhận khung đóng");
        var frames = await receive;
        Assert.Equal("fallback_to_chat", frames[^2].Type);
        await DrainAsync();
        // 2 phiên rỗng, 1 phiên có sự kiện (đếm lại từ đầu), rồi thêm 3 phiên rỗng.
        Assert.Equal(7, f.Live.Connects.Count);
        Assert.Equal(["h1", "h1", "h1", "h2", "h2", "h2"], f.Live.Connects.Skip(1).Select(c => c.ResumeHandle));
    }
}
