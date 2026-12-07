using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Auth;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class LiveEndpointTests(ApiFactory f)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private async Task<WebSocket> ConnectAsync(string? origin = null)
    {
        var client = f.Server.CreateWebSocketClient();
        if (origin is not null) client.ConfigureRequest = r => r.Headers["Origin"] = origin;
        using var cts = new CancellationTokenSource(Wait);
        return await client.ConnectAsync(new Uri("ws://localhost/ws/live"), cts.Token);
    }

    private static async Task SendJsonAsync(WebSocket ws, JsonObject o)
    {
        using var cts = new CancellationTokenSource(Wait);
        await ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, cts.Token);
    }

    private static async Task<WebSocketReceiveResult> ReceiveRawAsync(WebSocket ws, MemoryStream into)
    {
        using var cts = new CancellationTokenSource(Wait);
        var buf = new byte[16 * 1024];
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, cts.Token);
            into.Write(buf, 0, r.Count);
            if (r.EndOfMessage || r.MessageType == WebSocketMessageType.Close) return r;
        }
    }

    /// <summary>Khung chữ kế tiếp (bỏ qua khung nhị phân); ném nếu socket bị đóng.</summary>
    private static async Task<JsonObject> ReceiveJsonAsync(WebSocket ws)
    {
        while (true)
        {
            using var ms = new MemoryStream();
            var r = await ReceiveRawAsync(ws, ms);
            if (r.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException($"Socket đóng ({r.CloseStatus}) thay vì gửi JSON");
            if (r.MessageType == WebSocketMessageType.Text)
                return (JsonObject)JsonNode.Parse(ms.ToArray())!;
        }
    }

    /// <summary>Đọc tới khung đóng, trả về mã đóng.</summary>
    private static async Task<WebSocketCloseStatus?> ReceiveCloseAsync(WebSocket ws)
    {
        while (true)
        {
            using var ms = new MemoryStream();
            var r = await ReceiveRawAsync(ws, ms);
            if (r.MessageType == WebSocketMessageType.Close) return r.CloseStatus;
        }
    }

    private static JsonObject Start(bool? consent = true, string? scope = null, string? token = null, Guid? conversationId = null, string? resumeHandle = null)
    {
        var o = new JsonObject { ["type"] = "start" };
        if (resumeHandle is not null) o["resumeHandle"] = resumeHandle;
        if (consent is not null) o["consent"] = consent;
        if (scope is not null) o["scope"] = scope;
        if (token is not null) o["accessToken"] = token;
        if (conversationId is not null) o["conversationId"] = conversationId.ToString();
        return o;
    }

    private async Task<(WebSocket Ws, JsonObject First)> StartAsync(JsonObject start, string? origin = null)
    {
        var ws = await ConnectAsync(origin);
        await SendJsonAsync(ws, start);
        return (ws, await ReceiveJsonAsync(ws));
    }

    private static void AssertError(JsonObject m, string code)
    {
        Assert.Equal("error", (string?)m["type"]);
        Assert.Equal(code, (string?)m["code"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)m["title"]));
    }

    private static void AssertFallback(JsonObject m, string reason)
    {
        Assert.Equal("fallback_to_chat", (string?)m["type"]);
        Assert.Equal(reason, (string?)m["reason"]);
    }

    private async Task WaitForAsync(Func<Task<bool>> cond)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!await cond())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Hết thời gian chờ điều kiện");
            await Task.Delay(20);
        }
    }

    /// <summary>Ngắt client rồi chờ server trả chỗ, để phiên dở không lấn sang test sau.</summary>
    private async Task AbortAndDrainAsync(WebSocket ws)
    {
        ws.Abort();
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        await WaitForAsync(() => Task.FromResult(gate.Active == 0));
    }

    [Fact]
    public async Task Missing_consent_gets_can_dong_y_and_close()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start(consent: null));
        AssertError(m, "can_dong_y");
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
        Assert.Empty(f.Live.Connects);
    }

    [Fact]
    public async Task Invalid_start_gets_yeu_cau_khong_hop_le_and_1008()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(new JsonObject { ["type"] = "start", ["consent"] = "yes" });
        AssertError(m, "yeu_cau_khong_hop_le");
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await ReceiveCloseAsync(ws));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    [InlineData("non-admin")]
    public async Task Draft_without_admin_token_is_rejected_khong_co_quyen(string? kind)
    {
        await KbSeed.SeedReleaseAsync(f, publish: false);
        var token = kind == "non-admin"
            ? f.Services.GetRequiredService<JwtTokenService>().Create(new IdentityUser { Id = "u1", Email = "u@x.vn" }, []).Token
            : kind;
        var (ws, m) = await StartAsync(Start(scope: "draft", token: token));
        AssertError(m, "khong_co_quyen");
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await ReceiveCloseAsync(ws));
        Assert.Empty(f.Live.Connects);
    }

    [Fact]
    public async Task Draft_with_admin_token_gets_ready()
    {
        var admin = await KbSeed.SeedReleaseAsync(f, publish: false);
        var token = admin.DefaultRequestHeaders.Authorization!.Parameter;
        var (ws, m) = await StartAsync(Start(scope: "draft", token: token));
        Assert.Equal("ready", (string?)m["type"]);
        var convId = Guid.Parse((string)m["conversationId"]!);
        using var s = f.Services.CreateScope();
        var conv = await s.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<Conversation>().AsNoTracking().SingleAsync(c => c.Id == convId);
        Assert.True(conv.LaHoiThu);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task No_published_release_gets_chua_xuat_ban()
    {
        await KbSeed.SeedReleaseAsync(f, publish: false);
        var (ws, m) = await StartAsync(Start());
        AssertError(m, "chua_xuat_ban");
        Assert.Equal("Hệ thống chưa có dữ liệu tuyển sinh được phát hành", (string?)m["title"]);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
    }

    [Fact]
    public async Task Foreign_origin_is_rejected_403()
    {
        await KbSeed.SeedReleaseAsync(f);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync("https://evil.example"));
        Assert.Contains("403", ex.Message);
    }

    [Theory]
    [InlineData(ApiFactory.AllowedOrigin)]
    [InlineData("http://localhost")]
    public async Task Listed_origin_is_accepted(string origin)
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start(), origin);
        Assert.Equal("ready", (string?)m["type"]);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Non_websocket_request_gets_400()
    {
        var res = await f.CreateClient().GetAsync("/ws/live");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Primary_model_failure_retries_fallback_model_then_ready()
    {
        await KbSeed.SeedReleaseAsync(f);
        f.Live.FailConnect = new GeminiUnavailableException(503);
        f.Live.FailConnectTimes = 1;
        var (ws, m) = await StartAsync(Start());
        Assert.Equal("ready", (string?)m["type"]);
        Assert.Equal("gemini-3.1-flash-live-preview", (string?)m["model"]);
        Assert.Equal(2, f.Live.Connects.Count);
        Assert.Equal("gemini-3.8-live", f.Live.Connects[0].Model);
        Assert.Equal("gemini-3.1-flash-live-preview", f.Live.Connects[1].Model);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Both_models_fail_sends_fallback_to_chat_gemini_loi()
    {
        await KbSeed.SeedReleaseAsync(f);
        f.Live.FailConnect = new GeminiNotConfiguredException();
        var (ws, m) = await StartAsync(Start());
        AssertFallback(m, "gemini_loi");
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
        Assert.Equal(2, f.Live.Connects.Count);
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        await WaitForAsync(() => Task.FromResult(gate.Active == 0));
    }

    [Fact]
    public async Task Gate_full_sends_fallback_to_chat_qua_tai()
    {
        await KbSeed.SeedReleaseAsync(f);
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        var entered = 0;
        try
        {
            while (gate.TryEnter()) entered++;
            var (ws, m) = await StartAsync(Start());
            AssertFallback(m, "qua_tai");
            Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
            Assert.Empty(f.Live.Connects);
            Assert.Equal(entered, gate.Active);
        }
        finally
        {
            for (var i = 0; i < entered; i++) gate.Exit();
        }
    }

    [Fact]
    public async Task Budget_spent_sends_fallback_to_chat_het_ngan_sach()
    {
        await KbSeed.SeedReleaseAsync(f);
        using (var s = f.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AdvisorDbContext>();
            var now = f.Clock.GetUtcNow().UtcDateTime;
            var conv = new Conversation { Id = Guid.NewGuid(), BatDau = now };
            db.Add(conv);
            db.Add(new LiveSessionRecord
            {
                Id = Guid.NewGuid(), ConversationId = conv.Id, Model = "m",
                BatDau = now.AddSeconds(-1), KetThuc = now, SoGiay = 300 * 60,
            });
            await db.SaveChangesAsync();
        }
        var (ws, m) = await StartAsync(Start());
        AssertFallback(m, "het_ngan_sach");
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
        Assert.Empty(f.Live.Connects);
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        await WaitForAsync(() => Task.FromResult(gate.Active == 0));
    }

    [Fact]
    public async Task Ready_carries_conversation_id_and_sets_consent_flag()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start());
        Assert.Equal("ready", (string?)m["type"]);
        Assert.Equal("gemini-3.8-live", (string?)m["model"]);
        var convId = Guid.Parse((string)m["conversationId"]!);
        using (var s = f.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AdvisorDbContext>();
            var conv = await db.Set<Conversation>().AsNoTracking().SingleAsync(c => c.Id == convId);
            Assert.True(conv.DongYGiongNoi);
            Assert.Equal("live", conv.KenhDauTien);
            Assert.False(conv.LaHoiThu);
            var rec = await db.Set<LiveSessionRecord>().AsNoTracking().SingleAsync(r => r.ConversationId == convId);
            Assert.Equal("gemini-3.8-live", rec.Model);
        }
        var cfg = f.Live.Connects.Single();
        Assert.Equal("Kore", cfg.Voice);
        Assert.NotEmpty(cfg.FunctionDeclarations);
        Assert.DoesNotContain("## Ngữ cảnh hội thoại trước", cfg.SystemInstruction);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Previous_turns_are_appended_to_system_instruction()
    {
        await KbSeed.SeedReleaseAsync(f);
        var convId = Guid.NewGuid();
        using (var s = f.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AdvisorDbContext>();
            db.Add(new Conversation { Id = convId, BatDau = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var store = s.ServiceProvider.GetRequiredService<ConversationStore>();
            await store.AddAsync(convId, "user", "chat", "Điểm chuẩn ngành CNTT là bao nhiêu?", null, null, false, default);
            await store.AddAsync(convId, "assistant", "chat", "Điểm chuẩn năm 2026 là 21,5.", null, null, false, default);
        }
        var (ws, m) = await StartAsync(Start(conversationId: convId));
        Assert.Equal("ready", (string?)m["type"]);
        Assert.Equal(convId, Guid.Parse((string)m["conversationId"]!));
        var instr = f.Live.Connects[0].SystemInstruction;
        Assert.Contains("\n\n## Ngữ cảnh hội thoại trước\n", instr);
        Assert.Contains("Người dùng: Điểm chuẩn ngành CNTT là bao nhiêu?", instr);
        Assert.Contains("Trợ lý: Điểm chuẩn năm 2026 là 21,5.", instr);
        Assert.True(instr.IndexOf("Người dùng: ", StringComparison.Ordinal) < instr.IndexOf("Trợ lý: ", StringComparison.Ordinal));
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Abrupt_client_abort_releases_slot_and_closes_session()
    {
        await KbSeed.SeedReleaseAsync(f);
        var gate = f.Services.GetRequiredService<LiveConcurrencyGate>();
        var (ws, m) = await StartAsync(Start());
        Assert.Equal("ready", (string?)m["type"]);
        var convId = Guid.Parse((string)m["conversationId"]!);
        var session = f.Live.Last;
        Assert.Equal(1, gate.Active);

        ws.Abort();

        await session.WaitUntilAsync(x => x.Disposed, Wait);
        await WaitForAsync(() => Task.FromResult(gate.Active == 0));
        await WaitForAsync(async () =>
        {
            using var s = f.Services.CreateScope();
            var rec = await s.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<LiveSessionRecord>()
                .AsNoTracking().SingleAsync(r => r.ConversationId == convId);
            return rec.KetThuc != null;
        });
    }

    [Fact]
    public async Task Client_audio_is_forwarded_and_stop_closes_1000()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start());
        Assert.Equal("ready", (string?)m["type"]);
        var frame = new byte[1280];
        frame[0] = 7;
        await ws.SendAsync(frame, WebSocketMessageType.Binary, true, CancellationToken.None);
        await f.Live.Last.WaitUntilAsync(x => x.AudioBytes == 1280, Wait);
        await SendJsonAsync(ws, new JsonObject { ["type"] = "stop" });
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
        await f.Live.Last.WaitUntilAsync(x => x.Disposed, Wait);
    }

    [Fact]
    public async Task Oversized_binary_frame_closes_1009()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start());
        Assert.Equal("ready", (string?)m["type"]);
        await ws.SendAsync(new byte[32 * 1024 + 1], WebSocketMessageType.Binary, true, CancellationToken.None);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, await ReceiveCloseAsync(ws));
        await f.Live.Last.WaitUntilAsync(x => x.Disposed, Wait);
        Assert.Equal(0, f.Live.Last.AudioBytes);
    }

    [Fact]
    public async Task Oversized_json_frame_closes_1009()
    {
        await KbSeed.SeedReleaseAsync(f);
        var ws = await ConnectAsync();
        var big = new JsonObject { ["type"] = "start", ["consent"] = true, ["resumeHandle"] = new string('x', 8 * 1024) };
        await SendJsonAsync(ws, big);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, await ReceiveCloseAsync(ws));
    }

    [Fact]
    public async Task Client_start_with_resume_handle_passes_it_to_connect()
    {
        await KbSeed.SeedReleaseAsync(f);
        var (ws, m) = await StartAsync(Start(resumeHandle: "h-client"));
        Assert.Equal("ready", (string?)m["type"]);
        var connect = Assert.Single(f.Live.Connects);
        Assert.Equal("h-client", connect.ResumeHandle);
        Assert.Equal("gemini-3.8-live", connect.Model);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Rejected_resume_handle_falls_back_to_fresh_session()
    {
        await KbSeed.SeedReleaseAsync(f);
        var convId = Guid.NewGuid();
        using (var s = f.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AdvisorDbContext>();
            db.Add(new Conversation { Id = convId, BatDau = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        f.Live.FailConnect = new GeminiUnavailableException(400);
        f.Live.FailConnectTimes = 1;
        var (ws, m) = await StartAsync(Start(resumeHandle: "h-cu", conversationId: convId));
        Assert.Equal("ready", (string?)m["type"]);
        Assert.Equal(convId, Guid.Parse((string)m["conversationId"]!));
        Assert.Equal("gemini-3.8-live", (string?)m["model"]);

        Assert.Equal(2, f.Live.Connects.Count);
        Assert.Equal("h-cu", f.Live.Connects[0].ResumeHandle);
        Assert.Null(f.Live.Connects[1].ResumeHandle);
        Assert.Equal("gemini-3.8-live", f.Live.Connects[1].Model);
        await AbortAndDrainAsync(ws);
    }

    [Fact]
    public async Task Rejected_resume_handle_and_failed_fresh_connect_sends_gemini_loi()
    {
        await KbSeed.SeedReleaseAsync(f);
        f.Live.FailConnect = new GeminiUnavailableException(503);
        var (ws, m) = await StartAsync(Start(resumeHandle: "h-cu"));
        AssertFallback(m, "gemini_loi");
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(ws));
        Assert.Equal(["h-cu", null, null], f.Live.Connects.Select(c => c.ResumeHandle));
        Assert.Equal(["gemini-3.8-live", "gemini-3.8-live", "gemini-3.1-flash-live-preview"], f.Live.Connects.Select(c => c.Model));
    }
}
