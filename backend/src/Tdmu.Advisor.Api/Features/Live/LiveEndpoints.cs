using System.Net.WebSockets;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Tdmu.Advisor.Api.Features.Agent.Chat;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.KnowledgeBase;
using Tdmu.Advisor.Api.Features.KnowledgeBase.Query;
using Tdmu.Advisor.Api.Infrastructure.Auth;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary><c>/ws/live</c>: bắt tay (origin, start, đồng ý, quyền nháp, bản xuất bản, giới hạn), kết nối Gemini Live rồi giao cho <see cref="LiveSessionRunner"/>.</summary>
public static class LiveEndpoints
{
    public const string Path = "/ws/live";
    public const string RateLimitPolicy = "live";
    public const string Kenh = "live";
    public const string AllowedOriginsKey = Infrastructure.Http.CorsSetup.AllowedOriginsKey;
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    public const string InvalidRequestText = "Yêu cầu không hợp lệ";
    public const string ConsentRequiredText = "Bạn cần đồng ý cho phép xử lý âm thanh để trò chuyện bằng giọng nói";
    public const string DraftForbiddenText = "Chỉ cán bộ quản trị được hỏi thử trên bản nháp";
    public const string ContextHeader = "\n\n## Ngữ cảnh hội thoại trước\n";

    public static void MapLiveEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, HandleAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy).ExcludeFromDescription();
    }

    private static async Task HandleAsync(HttpContext http, ILoggerFactory loggers)
    {
        var log = loggers.CreateLogger(typeof(LiveEndpoints).FullName!);
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        if (!IsOriginAllowed(http.Request, config.GetSection(AllowedOriginsKey).Get<string[]>() ?? []))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using var ws = await http.WebSockets.AcceptWebSocketAsync();
        var socket = new LiveSocket(ws);
        var ct = http.RequestAborted;
        try
        {
            await RunAsync(http, socket, log, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // Client ngắt ngang hoặc do chính ta dọn dẹp: không phải lỗi.
            log.LogDebug("Phiên Live kết thúc do kết nối đóng ({Type})", ex.GetType().Name);
        }
        catch (Exception ex) when (ex is GeminiUnavailableException or GeminiNotConfiguredException)
        {
            // Chỉ ghi thông điệp đã ánh xạ, không ghi exception gốc của SDK (URL có thể chứa key).
            log.LogWarning("Phiên Live lỗi Gemini: {Message}", ex.Message);
            await socket.SendJsonAsync(LiveProtocol.FallbackToChat("gemini_loi"), CancellationToken.None);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "gemini_loi");
        }
        catch (Exception ex)
        {
            // Không ghi ex.Message: có thể là lỗi thô của SDK Live.
            log.LogError("Lỗi bất ngờ trong phiên Live: {Type}\n{StackTrace}", ex.GetType().FullName, ex.StackTrace);
            await socket.CloseAsync(WebSocketCloseStatus.InternalServerError, "loi");
        }
        finally
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "");
        }
    }

    private static async Task RunAsync(HttpContext http, LiveSocket socket, ILogger log, CancellationToken ct)
    {
        var sp = http.RequestServices;

        // 2. Chờ start (tối đa 10 giây). Không hủy lần nhận bằng token: hủy sẽ abort socket, không gửi được 1008.
        var receive = socket.ReceiveAsync(ct);
        var first = await Task.WhenAny(receive, Task.Delay(StartTimeout, ct));
        if (first != receive)
        {
            _ = receive.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Quá thời gian chờ start");
            return;
        }
        var frame = await receive;
        if (frame is ClientClosed) return;

        // 3. Kiểm tra start và sự đồng ý.
        var start = frame is ClientJson j ? LiveProtocol.ParseStart(j.Json) : null;
        if (start is null)
        {
            await RejectAsync(socket, LiveProtocol.Error("yeu_cau_khong_hop_le", InvalidRequestText), WebSocketCloseStatus.PolicyViolation, ct);
            return;
        }
        if (!start.Consent)
        {
            await RejectAsync(socket, LiveProtocol.Error("can_dong_y", ConsentRequiredText), WebSocketCloseStatus.NormalClosure, ct);
            return;
        }

        // 4. Bản nháp: chỉ admin (token gửi trong start vì trình duyệt không đặt được header khi mở WebSocket).
        var draft = start.Scope == KbScope.Draft;
        if (draft && !await IsAdminTokenAsync(sp, start.AccessToken))
        {
            await RejectAsync(socket, LiveProtocol.Error("khong_co_quyen", DraftForbiddenText), WebSocketCloseStatus.PolicyViolation, ct);
            return;
        }

        // 5. Bản xuất bản.
        var kb = sp.GetRequiredService<IKnowledgeQuery>();
        Guid? releaseId;
        int? nam;
        try
        {
            releaseId = await kb.ResolveReleaseAsync(start.Scope, ct);
            nam = await kb.CurrentYearAsync(start.Scope, ct);
        }
        catch (NoActiveReleaseException)
        {
            await RejectAsync(socket, LiveProtocol.Error("chua_xuat_ban", ChatEndpoints.NoReleaseText), WebSocketCloseStatus.NormalClosure, ct);
            return;
        }

        // 6. Giới hạn đồng thời và ngân sách phút.
        var gate = sp.GetRequiredService<LiveConcurrencyGate>();
        var budget = sp.GetRequiredService<LiveBudget>();
        var options = sp.GetRequiredService<IOptions<LiveOptions>>().Value;
        if (!gate.TryEnter())
        {
            await RejectAsync(socket, LiveProtocol.FallbackToChat("qua_tai"), WebSocketCloseStatus.NormalClosure, ct);
            return;
        }
        ILiveSession? gemini = null;
        LiveSessionRunner? runner = null;
        LiveSessionRecord? record = null;
        try
        {
            if (!await budget.HasMinutesLeftAsync(ct))
            {
                await RejectAsync(socket, LiveProtocol.FallbackToChat("het_ngan_sach"), WebSocketCloseStatus.NormalClosure, ct);
                return;
            }

            // 7. Hội thoại và sự đồng ý giọng nói.
            var store = sp.GetRequiredService<ConversationStore>();
            var userAgent = http.Request.Headers.UserAgent.ToString();
            var conv = await store.GetOrCreateAsync(start.ConversationId, Kenh, draft, releaseId, userAgent.Length == 0 ? null : userAgent, ct);
            await store.SetVoiceConsentAsync(conv.Id, ct);

            // 8. System instruction kèm các lượt gần nhất.
            var instruction = SystemPrompt.Build(Kenh, nam) + ContextBlock(await store.RecentAsync(conv.Id, options.ContextTurns, ct));

            // 9. Kết nối Gemini Live. Client gửi resumeHandle thì thử nối lại bằng handle đó (mô hình chính); Gemini từ chối
            //    thì mở phiên mới như bình thường, vẫn trong hội thoại này. Phiên mới thử mô hình dự phòng một lần.
            var live = sp.GetRequiredService<ILiveClient>();
            var tools = sp.GetRequiredService<ToolRegistry>();
            var model = options.Model;
            if (start.ResumeHandle is { } handle)
            {
                try
                {
                    gemini = await live.ConnectAsync(SessionConfig(model, instruction, tools, options, handle), ct);
                }
                catch (Exception ex) when (ex is GeminiUnavailableException or GeminiNotConfiguredException)
                {
                    log.LogWarning("Gemini Live không nhận resume handle của hội thoại {ConversationId}, mở phiên mới: {Message}", conv.Id, ex.Message);
                }
            }
            if (gemini is null)
                (gemini, model) = await ConnectAsync(live, options, m => SessionConfig(m, instruction, tools, options, null), conv.Id, log, ct);
            if (gemini is null)
            {
                await RejectAsync(socket, LiveProtocol.FallbackToChat("gemini_loi"), WebSocketCloseStatus.NormalClosure, ct);
                return;
            }

            // 10. Ghi phiên, báo ready, giao cho runner.
            record = await budget.StartAsync(conv.Id, model, ct);
            await socket.SendJsonAsync(LiveProtocol.Ready(conv.Id, model), ct);
            var ctx = new LiveSessionContext(conv.Id, start.Scope, instruction, model, gemini, record.Id);
            runner = sp.GetRequiredService<LiveSessionRunner>();
            await runner.RunAsync(socket, ctx, ct);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "");
        }
        finally
        {
            // 11. Luôn trả chỗ, chốt thời lượng và đóng phiên Gemini đang dùng, kể cả khi client ngắt ngang
            //     (phiên bị thay khi nối lại đã được runner đóng).
            gate.Exit();
            if (record is not null)
            {
                try { await budget.FinishAsync(record.Id, CancellationToken.None); }
                catch (Exception ex) { log.LogError(ex, "Không chốt được thời lượng phiên Live {Id}", record.Id); }
            }
            if ((runner?.Current ?? gemini) is { } current)
            {
                try { await current.DisposeAsync(); }
                catch (Exception ex) { log.LogWarning("Đóng phiên Gemini Live lỗi: {Type}", ex.GetType().Name); }
            }
        }
    }

    private static async Task RejectAsync(LiveSocket socket, System.Text.Json.Nodes.JsonObject message, WebSocketCloseStatus status, CancellationToken ct)
    {
        await socket.SendJsonAsync(message, ct);
        await socket.CloseAsync(status, (string?)message["code"] ?? (string?)message["reason"] ?? "");
    }

    /// <summary>Cấu hình phiên Gemini Live, dùng chung cho lần kết nối đầu và khi runner nối lại.</summary>
    internal static LiveSessionConfig SessionConfig(string model, string instruction, ToolRegistry tools, LiveOptions o, string? resumeHandle) =>
        new(model, instruction, tools.Declarations(), o.Voice, resumeHandle);

    private static async Task<(ILiveSession? Session, string Model)> ConnectAsync(
        ILiveClient live, LiveOptions o, Func<string, LiveSessionConfig> config, Guid conversationId, ILogger log, CancellationToken ct)
    {
        var models = new List<string> { o.Model };
        if (!string.IsNullOrWhiteSpace(o.FallbackModel) && o.FallbackModel != o.Model) models.Add(o.FallbackModel);
        foreach (var model in models)
        {
            try
            {
                return (await live.ConnectAsync(config(model), ct), model);
            }
            catch (Exception ex) when (ex is GeminiUnavailableException or GeminiNotConfiguredException)
            {
                log.LogWarning("Không kết nối được Gemini Live ({Model}) cho hội thoại {ConversationId}: {Message}", model, conversationId, ex.Message);
            }
        }
        return (null, o.Model);
    }

    internal static string ContextBlock(IReadOnlyList<Message> recent)
    {
        var lines = recent.Where(m => !string.IsNullOrWhiteSpace(m.NoiDung))
            .Select(m => (m.VaiTro == "assistant" ? "Trợ lý: " : "Người dùng: ") + m.NoiDung.Trim())
            .ToList();
        return lines.Count == 0 ? "" : ContextHeader + string.Join("\n", lines);
    }

    private static async Task<bool> IsAdminTokenAsync(IServiceProvider sp, string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        var jwt = sp.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, jwt.TokenValidationParameters);
        return result.IsValid && result.ClaimsIdentity is { } id && id.HasClaim(id.RoleClaimType, AdminSeeder.AdminRole);
    }

    /// <summary>Không có Origin (ứng dụng không phải trình duyệt), nằm trong danh sách cho phép, hoặc cùng host với request.</summary>
    internal static bool IsOriginAllowed(HttpRequest req, IReadOnlyCollection<string> allowed)
    {
        var origin = req.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin)) return true;
        var normalized = origin.TrimEnd('/');
        if (allowed.Any(a => string.Equals(a.TrimEnd('/'), normalized, StringComparison.OrdinalIgnoreCase))) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
               && req.Host.HasValue
               && string.Equals(uri.Authority, req.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
