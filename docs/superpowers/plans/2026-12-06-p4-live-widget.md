# Kế hoạch 4: Live gateway + widget (chat + nói)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Người xem website hỏi trợ lý tuyển sinh qua widget nhúng `advisor-widget.js`. Widget có hai tab: **Chat** (SSE `/api/chat` đã có) và **Nói**. Tab Nói đi qua `WS /ws/live`: server nối tới Gemini Live, dùng chung bộ tool và system prompt với kênh chat.

**Architecture:**
- **Backend:** thêm module `Features/Live` vào modular monolith.
  - Gateway WebSocket chỉ lo vận chuyển: nhận audio và JSON từ trình duyệt, chuyển sang phiên Gemini Live, gọi `ToolRegistry` khi model gọi tool, lưu transcript vào `Conversations`.
  - Gemini Live được bọc sau `ILiveClient`. Bản thật dùng SDK `Google.GenAI`; mọi test tự động dùng `FakeLiveClient`.
  - Thêm hai API công khai cho widget: tạo ticket, đánh giá 👍/👎. Thêm CORS theo danh sách domain.
- **Frontend:**
  - Package mới `frontend/packages/widget`: Preact + TypeScript, build thành một file IIFE, render trong Shadow DOM.
  - Bộ đọc SSE được tách ra package dùng chung `frontend/packages/chat-sse`, để admin và widget cùng dùng.

**Tech Stack:**
- Backend: .NET 8 (đã có); `Google.GenAI` **2.2.0** (ghim đúng bản này, có `Live.ConnectAsync`, `SendRealtimeInputAsync`, `SendToolResponseAsync`, `ReceiveAsync`; đã thử biên dịch với net8.0).
- Frontend:
  - `preact` **10.29.8**, `@preact/preset-vite` **2.10.6**, `@testing-library/preact` **3.2.6**;
  - Vite 5, Vitest 2, MSW 2, Playwright **1.63.0** (đã có trong workspace).

**Spec:** `docs/superpowers/specs/2026-11-05-tdmu-voice-advisor-design.md`, các mục:
- 2 (model Live), 3.2 (ranh giới module), 5.5 (kênh Live), 6.1 (widget);
- 8 (`dong_y_giong_noi`, `latency_ms`), 9 (lỗi Live, rớt WebSocket), 10 (CORS, giới hạn phiên Live), 13 (cấu hình `Live:*`, `Cors:AllowedOrigins`).

Việc tồn đọng: `p1-followups.md`, `p2-followups.md`, `p3-followups.md`.

## Global Constraints
- **Gemini Live:**
  - Chỉ gọi qua `ILiveClient` (Task 1). Key dùng chung `Gemini:ApiKey`.
  - Test tự động **không bao giờ** gọi Gemini thật: `ApiFactory` thay `ILiveClient` bằng `FakeLiveClient`.
  - Chỉ có một smoke test Live gọi Gemini thật, gắn `[GeminiLiveFact]` + `Category=GeminiLive`.
- **Cấu hình mặc định** (spec 13; số không có trong spec ghi rõ là quyết định của kế hoạch này):
  - `Live:Model = "gemini-3.8-live"`, `Live:FallbackModel = "gemini-3.1-flash-live-preview"`, `Live:Voice = "Kore"`;
  - `Live:MaxSessionMinutes = 10`, `Live:DailyMinuteBudget = 300`;
  - `Live:MaxConcurrentSessions = 20` (kế hoạch), `Live:ContextTurns = 6` (spec 5.5);
  - `Live:ConnectTimeoutSeconds = 10` (kế hoạch);
  - `Cors:AllowedOrigins = []` (Development: `http://localhost:5173`, `http://localhost:5174`).
- **Kiểm tra tên model:** spec 13 yêu cầu kiểm tra lại tên model trước mỗi giai đoạn. Task 1 có bước gọi `GET /v1beta/models` bằng key thật. Nếu tên đã đổi, cập nhật `appsettings.json` và spec mục 2/13 trong cùng commit.
- **Âm thanh:**
  - Vào: PCM16 little-endian, **16 kHz mono**, mỗi frame 20–100 ms. Widget gửi frame 40 ms = 640 mẫu = 1.280 byte.
  - Ra: PCM16 little-endian **24 kHz mono**.
  - Server từ chối frame nhị phân lớn hơn **32 KB** và JSON lớn hơn **8 KB** (đóng socket mã 1009).
  - **Không lưu audio** ở bất kỳ đâu (spec 1.3, 8).
- **Giao thức `/ws/live`** (JSON dùng camelCase giống SSE của `/api/chat`; mọi khung chữ có trường `type`):
  - Client → server:
    - `start {conversationId?, consent, scope?, accessToken?, resumeHandle?}`;
    - `stop {}`;
    - khung nhị phân là audio vào.
  - Server → client:
    - `ready {conversationId, model}`;
    - `resume_handle {handle}`;
    - `transcript_in {text}`, `transcript_out {text}` (từng mảnh, client tự nối);
    - `tool_status {name, state: "start"|"end"}`;
    - `citations {items: [{ten, url}]}`;
    - `interrupted {}`;
    - `turn_end {messageId}`;
    - `fallback_to_chat {reason}`, với `reason ∈ het_ngan_sach | qua_tai | gemini_loi`;
    - `error {code, title}`, với `code ∈ yeu_cau_khong_hop_le | can_dong_y | khong_co_quyen | chua_xuat_ban | het_thoi_gian`;
    - khung nhị phân là audio ra.
  - Mã đóng: `1000` khi kết thúc bình thường (stop, hết giờ, fallback); `1008` khi vi phạm (origin lạ, start sai, quá 10 giây chưa có start); `1009` khi khung quá lớn.
- **Hội thoại:**
  - Kênh Live lưu tin nhắn với `kenh = "live"`, che PII qua `ConversationStore.AddAsync` (đã có).
  - `conversation.dong_y_giong_noi = true` khi phiên Live bắt đầu.
  - Mỗi lượt lưu hai tin: `user` là transcript vào, `assistant` là transcript ra, kèm `tool_calls` và `latency_ms`.
- **Câu chữ cố định:**
  - Thông báo đồng ý (spec 6.1): `"Âm thanh của bạn được xử lý bởi Google Gemini để trả lời. Hệ thống không lưu bản ghi âm."`
  - Chân widget: `"Trợ lý AI có thể sai sót. Thông tin chính thức xem tại website của Trường."`
- **Ngôn ngữ và lỗi:**
  - Mọi chữ hiển thị và mọi `title` lỗi đều bằng tiếng Việt.
  - Câu bận dùng lại `ChatOrchestrator.BusyText`.
- **Widget:**
  - Không giữ API key; chỉ gọi `/api/chat`, `/ws/live`, `/api/tickets`, `/api/messages/{id}/danh-gia`.
  - Mọi `sessionStorage`/`localStorage` bọc try/catch, vì widget phải chạy được khi storage bị chặn.
- **Test:**
  - Backend dùng xUnit + Testcontainers (đã có); WebSocket test qua `ApiFactory.Server.CreateWebSocketClient()`.
  - Frontend dùng Vitest + Testing Library + MSW; widget dùng `@testing-library/preact`.
  - Phải xanh sau mỗi task chạm tới phần tương ứng: `dotnet test backend --filter "Category!=GeminiLive"`, `pnpm -C frontend typecheck`, `pnpm -C frontend test`.

## Review Focus
1. **Trình duyệt ngắt ngang** (đóng tab, mất mạng, không gửi `stop`): server phải giải phóng chỗ trong `LiveConcurrencyGate`, đóng phiên Gemini, ghi `live_session.ket_thuc`. Nếu không, sau 20 lần rớt sẽ không ai nói được nữa. Test ở Task 3 (`Abrupt_client_abort_releases_slot_and_closes_session`).
2. **Đóng khung widget hoặc chuyển sang tab Chat khi đang nói:** micro phải tắt ngay (track `stop()`, biểu tượng micro của trình duyệt tắt) và WebSocket phải đóng. Test ở Task 12 (`Closing_panel_stops_mic_and_socket`).
3. **Người dùng nói chen khi trợ lý đang nói:** khi có `interrupted`, hàng đợi phát phải bị xóa ngay; server vẫn lưu phần transcript ra đã có, và lượt sau chạy bình thường. Test ở Task 4 (`Interrupted_turn_saves_partial_transcript`) và Task 12 (`Interrupted_clears_playback`).
4. **Mạng chập chờn giữa phiên:** client kết nối lại với `resumeHandle`, tối đa 3 lần (chờ 1/2/4 giây). Hết số lần thì chuyển sang tab Chat, giữ nguyên `conversationId`. Test ở Task 11.
5. **Không có micro, bị từ chối quyền, hoặc trang HTTP không bảo mật:** hiện thông báo tiếng Việt cụ thể kèm nút "Chuyển sang Chat"; không mở WebSocket. Test ở Task 12 (`Mic_denied_shows_message_and_no_socket`).

---

## Cấu trúc file

```
backend/src/Tdmu.Advisor.Api/
  Infrastructure/Gemini/Live/   ILiveClient.cs · LiveModels.cs · LiveOptions.cs · GenAiLiveClient.cs
  Features/Live/                LiveSessionRecord.cs · LiveLimits.cs · LiveProtocol.cs · LiveSocket.cs
                                LiveEndpoints.cs · LiveSessionRunner.cs
  Features/Conversations/       PublicConversationEndpoints.cs (ticket, đánh giá) · ConversationStore.cs (thêm hàm)
  Infrastructure/Migrations/    *_LiveSessions.cs
backend/tests/Tdmu.Advisor.Tests/
  Infrastructure/FakeLiveClient.cs · GenAiLiveClientTests.cs · LiveLimitsTests.cs · LiveEndpointTests.cs
  LiveSessionRunnerTests.cs · PublicConversationEndpointsTests.cs · CorsTests.cs · GeminiLiveSmokeTests.cs
frontend/
  pnpm-workspace.yaml (thêm packages/*) · package.json (script chạy -r)
  packages/chat-sse/            src/index.ts · src/index.test.ts
  packages/widget/              vite.config.ts · public/demo.html · src/main.tsx · src/Widget.tsx · src/widget.css
                                src/storage.ts · src/api.ts · src/chat/* · src/audio/* · src/live/* · src/voice/* · e2e/*
```

---

### Task 1: `ILiveClient`, adapter `Google.GenAI` và `FakeLiveClient`

**Files:**
- Create: `Infrastructure/Gemini/Live/{ILiveClient,LiveModels,LiveOptions,GenAiLiveClient}.cs`
- Create: `tests/.../Infrastructure/FakeLiveClient.cs`, `tests/.../GenAiLiveClientTests.cs`, `tests/.../GeminiLiveSmokeTests.cs`
- Modify: `Tdmu.Advisor.Api.csproj` (thêm `Google.GenAI` 2.2.0), `Program.cs`, `appsettings.json`, `tests/.../Infrastructure/ApiFactory.cs`

**Interfaces:**
- Produces:
  ```csharp
  public record LiveSessionConfig(string Model, string SystemInstruction, JsonArray FunctionDeclarations, string Voice, string? ResumeHandle);
  public interface ILiveClient { Task<ILiveSession> ConnectAsync(LiveSessionConfig config, CancellationToken ct); }
  public interface ILiveSession : IAsyncDisposable
  {
      Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct);
      Task SendTextTurnAsync(string text, CancellationToken ct);           // smoke test và eval; widget không dùng
      Task SendToolResponsesAsync(IReadOnlyList<LiveToolResponse> responses, CancellationToken ct);
      IAsyncEnumerable<LiveEvent> ReceiveAsync(CancellationToken ct);       // kết thúc khi Gemini đóng phiên
  }
  public record LiveToolResponse(string? Id, string Name, JsonObject Response);
  public record LiveFunctionCall(string? Id, string Name, JsonObject Args);
  public abstract record LiveEvent;
  public record LiveAudio(byte[] Pcm24k) : LiveEvent;
  public record LiveInputTranscript(string Text) : LiveEvent;
  public record LiveOutputTranscript(string Text) : LiveEvent;
  public record LiveToolCall(IReadOnlyList<LiveFunctionCall> Calls) : LiveEvent;
  public record LiveInterrupted : LiveEvent;
  public record LiveTurnComplete : LiveEvent;
  public record LiveResumptionHandle(string Handle) : LiveEvent;
  public record LiveGoAway(TimeSpan? TimeLeft) : LiveEvent;
  public class LiveOptions { Section = "Live"; Model; FallbackModel; Voice; MaxSessionMinutes; DailyMinuteBudget; MaxConcurrentSessions; ContextTurns; ConnectTimeoutSeconds }
  ```
- Lỗi: `ConnectAsync` ném `GeminiNotConfiguredException` khi key rỗng hoặc gặp 401/403, và `GeminiUnavailableException(status)` cho mọi lỗi kết nối khác (dùng lại `Infrastructure/Gemini/GeminiExceptions.cs`). Lỗi giữa chừng trong `ReceiveAsync` được ném thành `GeminiUnavailableException`.
- `FakeLiveClient` (tests):
  - `Queue<Func<FakeLiveSession>> Sessions`, `Exception? FailConnect`, `int FailConnectTimes`;
  - `List<LiveSessionConfig> Connects`;
  - `FakeLiveSession` ghi lại `Audio` (byte đã nhận), `ToolResponses`, `Texts`, `Disposed`, và cho test đẩy sự kiện bằng `Emit(LiveEvent)`, `Fail(Exception)`, `Complete()` (dùng `Channel<LiveEvent>`).
  - `ApiFactory.Live` là một `FakeLiveClient` đăng ký singleton thay `ILiveClient`. Khi `UseRealGemini` thì giữ bản thật.

- [ ] **Step 1: Thêm package, kiểm tra không vỡ gì.** `dotnet add backend/src/Tdmu.Advisor.Api package Google.GenAI --version 2.2.0`, rồi chạy `dotnet test backend --filter "Category!=GeminiLive"`. Kỳ vọng vẫn 284/284 PASS. Package kéo theo `System.Text.Json` 10; nếu có test vỡ vì chuyện này, dừng lại và báo.
- [ ] **Step 2: Viết test thất bại** `GenAiLiveClientTests`, kiểm tra hàm thuần `GenAiLiveClient.ToSdkConfig(LiveSessionConfig) -> LiveConnectConfig`:
  - `ResponseModalities` chỉ gồm `Audio`;
  - có `InputAudioTranscription` và `OutputAudioTranscription` (khác null);
  - `ContextWindowCompression.SlidingWindow` khác null;
  - `SessionResumption.Handle` bằng `ResumeHandle` (null khi phiên mới);
  - `SpeechConfig.VoiceConfig.PrebuiltVoiceConfig.VoiceName == "Kore"`;
  - `SystemInstruction.Parts[0].Text` bằng chuỗi đầu vào;
  - `Tools[0].FunctionDeclarations` có đủ 8 tên tool lấy từ `ToolRegistry.Declarations()` (dựng registry qua `ApiFactory.Services`);
  - schema `parameters` (JSON Schema chữ thường) được đặt vào `ParametersJsonSchema`.

  Thêm test cho `GenAiLiveClient.ToEvents(LiveServerMessage) -> IEnumerable<LiveEvent>`: dựng `LiveServerMessage` bằng object initializer, mỗi trường hợp một assert:
  - `ServerContent.ModelTurn.Parts[].InlineData.Data` thành `LiveAudio`;
  - `InputTranscription`/`OutputTranscription` thành transcript;
  - `ToolCall.FunctionCalls` thành `LiveToolCall`, `Args` chuyển sang `JsonObject` qua `JsonSerializer.SerializeToNode`;
  - `Interrupted == true` thành `LiveInterrupted`;
  - `TurnComplete == true` thành `LiveTurnComplete`;
  - `SessionResumptionUpdate.NewHandle` (khi `Resumable == true`) thành `LiveResumptionHandle`;
  - `GoAway.TimeLeft` thành `LiveGoAway`.

  Một message có thể sinh nhiều sự kiện, theo thứ tự: audio/transcript trước, `LiveInterrupted`/`LiveTurnComplete` sau cùng.
- [ ] **Step 3: Chạy test, kỳ vọng FAIL** (chưa có kiểu).
- [ ] **Step 4: Cài đặt.**
  - `GenAiLiveClient(IOptions<GeminiOptions>, ILogger<GenAiLiveClient>)` tạo `new Client(apiKey: …)` một lần.
  - `ConnectAsync` gọi `client.Live.ConnectAsync(model, ToSdkConfig(cfg), ct)` với timeout `Live:ConnectTimeoutSeconds`.
  - Session bọc `AsyncSession`:
    - audio gửi bằng `SendRealtimeInputAsync(new() { Audio = new Blob { Data, MimeType = "audio/pcm;rate=16000" } })`;
    - text gửi bằng `SendClientContentAsync` với một turn `user`, `TurnComplete = true`;
    - tool response gửi bằng `SendToolResponseAsync`, `FunctionResponse.Response` lấy từ `JsonObject` chuyển sang `Dictionary<string, object?>`;
    - `ReceiveAsync` lặp `session.ReceiveAsync(ct)` cho tới khi trả null.
  - Đăng ký trong `Program.cs`: `Configure<LiveOptions>`, `AddSingleton<ILiveClient, GenAiLiveClient>()`; thêm khối `"Live"` vào `appsettings.json` với các mặc định ở Global Constraints.
- [ ] **Step 5: Smoke test** `GeminiLiveSmokeTests.Live_session_answers_text_turn_with_audio` (`[GeminiLiveFact]`, `[Trait("Category","GeminiLive")]`):
  - Kết nối bằng `Live:Model`. Nếu bị 429/503 thì dùng `Live:FallbackModel`, và ghi ra output model nào đã trả lời.
  - `SendTextTurnAsync("Xin chào, bạn là ai?")`.
  - Kỳ vọng trong 20 giây có ít nhất một `LiveAudio` và một `LiveTurnComplete`.
- [ ] **Step 6: Kiểm tra tên model** bằng key thật (đọc từ biến môi trường, không in key):
  - Chạy `curl -s -H "x-goog-api-key: $GEMINI_API_KEY" https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000` rồi tìm hai tên model Live.
  - Nếu tên đổi: sửa `appsettings.json` và spec mục 2/13.
  - Nếu không có key: ghi rõ "chưa kiểm tra" trong báo cáo task.
- [ ] **Step 7: Chạy toàn bộ test, kỳ vọng PASS; commit** `feat(live): ILiveClient over Google.GenAI with fake and smoke test`.

---

### Task 2: Bảng `live_session`, ngân sách phút và giới hạn phiên đồng thời

**Files:**
- Create: `Features/Live/LiveSessionRecord.cs` (entity + cấu hình EF), `Features/Live/LiveLimits.cs`, migration `LiveSessions`, `tests/.../LiveLimitsTests.cs`
- Modify: `Infrastructure/AdvisorDbContext.cs` (áp cấu hình), `Features/Agent/Tools/ToolSupport.cs` (`ToolText.VietnamTime` chuyển sang `public`), `Program.cs`

**Interfaces:**
- Produces:
  ```csharp
  public class LiveSessionRecord { Guid Id; Guid ConversationId; string Model; DateTime BatDau; DateTime? KetThuc; int SoGiay; }  // bảng live_session, FK conversation (cascade)
  public sealed class LiveConcurrencyGate(IOptions<LiveOptions> o)   // singleton
  { bool TryEnter(); void Exit(); int Active { get; } }
  public class LiveBudget(AdvisorDbContext db, IOptions<LiveOptions> o, TimeProvider clock)   // scoped
  {
      Task<bool> HasMinutesLeftAsync(CancellationToken ct);
      Task<LiveSessionRecord> StartAsync(Guid conversationId, string model, CancellationToken ct);
      Task FinishAsync(Guid sessionId, CancellationToken ct);    // KetThuc = now, SoGiay = làm tròn lên giây
  }
  ```
- Đăng ký `TimeProvider.System` làm singleton. Test project thêm package `Microsoft.Extensions.TimeProvider.Testing` (8.x); `ApiFactory` thay `TimeProvider` bằng `public FakeTimeProvider Clock` (khởi tạo bằng giờ thật lúc tạo factory), để test của Task 4–5 tua được thời gian. Mọi chờ/hẹn giờ trong `Features/Live` phải đi qua `TimeProvider` (`Task.Delay(span, clock, ct)`, `clock.CreateTimer`), không dùng `DateTime.UtcNow` hay `Task.Delay(span)`.

- [ ] **Step 1: Viết test thất bại** `LiveLimitsTests`:
  - `Gate_refuses_beyond_max_and_reopens_after_exit`: max 2, nên `TryEnter` lần 3 trả false; sau `Exit` thì true.
  - `Budget_counts_finished_and_open_sessions_of_vietnam_day`:
    - `FakeTimeProvider` đặt lúc 01:00 giờ VN (18:00 UTC hôm trước), budget 10 phút;
    - một phiên đã xong 6 phút, cộng một phiên đang mở bắt đầu 4 phút trước, nên `HasMinutesLeftAsync` trả false;
    - phiên của ngày VN hôm trước không được tính.
  - `Open_session_older_than_max_minutes_counts_as_max`: phiên mở từ 3 giờ trước (server chết) chỉ tính `MaxSessionMinutes`.
  - `Finish_sets_end_and_seconds`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt entity, migration** (`dotnet ef migrations add LiveSessions`), gate (`Interlocked`), budget. Ngày VN tính bằng `ToolText.VietnamTime`.
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(live): live_session table, daily minute budget and concurrency gate`.

---

### Task 3: Endpoint `/ws/live`, bắt tay và các trường hợp từ chối

**Files:**
- Create: `Features/Live/LiveProtocol.cs`, `Features/Live/LiveSocket.cs`, `Features/Live/LiveEndpoints.cs`, `tests/.../LiveEndpointTests.cs`
- Modify: `Features/Conversations/ConversationStore.cs` (`SetVoiceConsentAsync`), `Program.cs` (`UseWebSockets`, rate limit policy `live`, `MapLiveEndpoints`)

**Interfaces:**
- Consumes: `ILiveClient` (Task 1); `LiveConcurrencyGate`, `LiveBudget` (Task 2); `ToolRegistry.Declarations()`; `SystemPrompt.Build("live", nam)`; `IKnowledgeQuery.ResolveReleaseAsync/CurrentYearAsync`; `ConversationStore.GetOrCreateAsync/RecentAsync`.
- Produces:
  ```csharp
  public record LiveStart(Guid? ConversationId, bool Consent, KbScope Scope, string? AccessToken, string? ResumeHandle);
  public static class LiveProtocol
  {
      static LiveStart? ParseStart(JsonObject o);                 // null nếu type != "start" hoặc sai kiểu
      static JsonObject Ready(Guid conversationId, string model); static JsonObject ResumeHandle(string h);
      static JsonObject TranscriptIn(string t); static JsonObject TranscriptOut(string t);
      static JsonObject ToolStatus(string name, string state); static JsonObject Citations(IEnumerable<NguonRef> items);
      static JsonObject Interrupted(); static JsonObject TurnEnd(Guid messageId);
      static JsonObject FallbackToChat(string reason); static JsonObject Error(string code, string title);
  }
  public abstract record ClientFrame; public record ClientAudio(byte[] Pcm) : ClientFrame;
  public record ClientJson(JsonObject Json) : ClientFrame; public record ClientClosed : ClientFrame;
  public sealed class LiveSocket(WebSocket ws)        // một luồng gửi duy nhất: SemaphoreSlim(1)
  { Task SendJsonAsync(JsonObject m, CancellationToken ct); Task SendAudioAsync(ReadOnlyMemory<byte> pcm, CancellationToken ct);
    Task<ClientFrame> ReceiveAsync(CancellationToken ct); Task CloseAsync(WebSocketCloseStatus s, string reason); }
  public record LiveSessionContext(Guid ConversationId, KbScope Scope, string SystemInstruction, string Model, ILiveSession Gemini, Guid LiveSessionId);
  ```
- Thứ tự bắt tay trong `LiveEndpoints`:
  1. Không phải WebSocket → 400. Origin không hợp lệ → 403 (Origin được chấp nhận khi: không có header, nằm trong `Cors:AllowedOrigins`, hoặc trùng host của request).
  2. Accept; chờ `start` tối đa 10 giây, nếu không có thì đóng 1008.
  3. `start` sai → `error yeu_cau_khong_hop_le` rồi đóng 1008. `consent != true` → `error can_dong_y`, đóng 1000.
  4. `scope=draft`: kiểm tra `accessToken` bằng `JsonWebTokenHandler.ValidateTokenAsync` với `TokenValidationParameters` lấy từ `IOptionsMonitor<JwtBearerOptions>.Get(JwtBearerDefaults.AuthenticationScheme)`; phải có role admin. Sai thì `error khong_co_quyen`, đóng 1008.
  5. `ResolveReleaseAsync` ném `NoActiveReleaseException` → `error chua_xuat_ban` với title `ChatEndpoints.NoReleaseText`, đóng 1000.
  6. `gate.TryEnter()` thất bại → `fallback_to_chat qua_tai`. `HasMinutesLeftAsync` trả false → `fallback_to_chat het_ngan_sach`. Cả hai đóng 1000.
  7. Tạo hoặc lấy hội thoại (`GetOrCreateAsync(id, "live", draft, releaseId, ua)`), rồi `SetVoiceConsentAsync`.
  8. Dựng system instruction: `SystemPrompt.Build("live", nam)`, nối thêm khối `"\n\n## Ngữ cảnh hội thoại trước\n"` gồm tối đa `Live:ContextTurns` lượt gần nhất (`RecentAsync`), mỗi dòng `Người dùng: …` / `Trợ lý: …`. Bỏ khối này nếu chưa có tin nào.
  9. Kết nối `Live:Model`. Nếu `GeminiUnavailableException`/`GeminiNotConfiguredException` thì thử **một lần** với `Live:FallbackModel`. Vẫn lỗi → `fallback_to_chat gemini_loi`, đóng 1000.
  10. `LiveBudget.StartAsync`, gửi `ready`, rồi giao cho `LiveSessionRunner.RunAsync` (Task 4).
  11. Khối `finally` luôn: `gate.Exit()` (nếu đã vào), `FinishAsync` (nếu đã Start, dùng `CancellationToken.None`), dispose phiên Gemini.
- Rate limit policy `live`: `RateLimit:LivePermitsPerMinute` (mặc định 10/phút/IP; test đặt 100000).

- [ ] **Step 1: Viết test thất bại** `LiveEndpointTests`. Dùng `factory.Server.CreateWebSocketClient()`; helper `ConnectAsync(origin?)`, `SendJsonAsync`, `ReceiveJsonAsync`. Seed release bằng helper sẵn có của test chat.
  - `Missing_consent_gets_can_dong_y_and_close`.
  - `Draft_without_admin_token_is_rejected_khong_co_quyen`; `Draft_with_admin_token_gets_ready`.
  - `No_published_release_gets_chua_xuat_ban`.
  - `Foreign_origin_is_rejected_403`; `Listed_origin_is_accepted`.
  - `Primary_model_failure_retries_fallback_model_then_ready`: `FailConnectTimes = 1`, kiểm tra `Connects[1].Model == "gemini-3.1-flash-live-preview"`.
  - `Both_models_fail_sends_fallback_to_chat_gemini_loi`.
  - `Gate_full_sends_fallback_to_chat_qua_tai`; `Budget_spent_sends_fallback_to_chat_het_ngan_sach`.
  - `Ready_carries_conversation_id_and_sets_consent_flag`: kiểm tra DB `dong_y_giong_noi = true`, `kenh_dau_tien = "live"`.
  - `Previous_turns_are_appended_to_system_instruction`: tạo trước hai tin chat; `Connects[0].SystemInstruction` chứa `"Người dùng: "` và nội dung tin đó.
  - `Abrupt_client_abort_releases_slot_and_closes_session`: sau `ready`, gọi `ws.Abort()`; trong 5 giây `gate.Active == 0`, `FakeLiveSession.Disposed == true`, `live_session.ket_thuc` khác null.
  - `Oversized_binary_frame_closes_1009`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt** `LiveProtocol`, `LiveSocket`, `LiveEndpoints`. Lúc này `LiveSessionRunner.RunAsync` chỉ cần nhận frame cho tới `stop`/đóng; Task 4 hoàn thiện.
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(live): /ws/live handshake, consent, draft auth, limits and model fallback`.

---

### Task 4: `LiveSessionRunner`: audio hai chiều, lượt hội thoại, tool, lưu transcript

**Files:**
- Create/Modify: `Features/Live/LiveSessionRunner.cs`; `tests/.../LiveSessionRunnerTests.cs`

**Interfaces:**
- Consumes: `LiveSocket`, `LiveSessionContext`, `LiveProtocol` (Task 3); `ToolRegistry.InvokeAsync(name, args, new ToolContext(scope, conversationId), ct)`; `ConversationStore.AddAsync`.
- Produces: `public class LiveSessionRunner(ToolRegistry tools, ConversationStore store, ILiveClient live, IOptions<LiveOptions> o, TimeProvider clock, ILogger<LiveSessionRunner> log) { Task RunAsync(LiveSocket socket, LiveSessionContext ctx, CancellationToken ct); }` (scoped).
- Hai vòng lặp chạy song song, vòng nào kết thúc thì hủy vòng kia:
  - **Client → Gemini:** `ClientAudio` gửi bằng `SendAudioAsync`; `stop` hoặc `ClientClosed` thì kết thúc. JSON khác bỏ qua.
  - **Gemini → client:**
    - `LiveAudio` chuyển tiếp thành khung nhị phân (frame đầu tiên của lượt ghi mốc `first_audio`).
    - `LiveInputTranscript`/`LiveOutputTranscript`: gửi `transcript_in`/`transcript_out` và nối vào bộ đệm của lượt. Mỗi mảnh `transcript_in` cập nhật mốc `speech_end` = thời điểm nhận.
    - `LiveToolCall`: với mỗi call thì gửi `tool_status start`, chạy tool, gửi `tool_status end`, ghi `{name,args,ket_qua}` vào `tool_calls`, gom `nguon`. Xong cả lượt gọi thì `SendToolResponsesAsync` (giữ `Id`); mốc `tool_call` là lúc nhận call đầu tiên.
    - `LiveInterrupted` gửi `interrupted` và đánh dấu lượt bị ngắt.
    - `LiveResumptionHandle` gửi `resume_handle`.
    - `LiveTurnComplete`: **nếu lượt có tool call mà chưa có audio/transcript ra thì bỏ qua** (bài học spike: phải chờ lượt nói sau khi gửi tool response). Ngược lại thì chốt lượt:
      - lưu `user` (transcript vào, nếu không rỗng);
      - lưu `assistant` (transcript ra, `tool_calls`, `latency_ms = {tool_call, first_audio}` tính bằng ms từ `speech_end`, null nếu thiếu mốc; `CoLoi = false`);
      - gửi `citations` nếu có nguồn, rồi `turn_end {messageId}`;
      - reset bộ đệm.
  - Khi kết thúc phiên mà lượt còn dở thì lưu như trên, kèm `CoLoi = true` nếu nguyên nhân là lỗi.

- [ ] **Step 1: Viết test thất bại** `LiveSessionRunnerTests` (qua `/ws/live` với `FakeLiveClient`):
  - `Client_audio_frames_reach_gemini_in_order`.
  - `Gemini_audio_is_forwarded_as_binary`.
  - `Tool_call_runs_registry_and_sends_response_with_id`:
    - fake phát `LiveToolCall([new("c1","tra_diem_chuan", {nganh:"Công nghệ thông tin"})])`;
    - client nhận `tool_status start/end`;
    - `ToolResponses[0].Id == "c1"`, `Response["ket_qua"] == "ok"`.
  - `Turn_complete_after_tool_call_without_output_does_not_end_turn`:
    - chuỗi sự kiện ToolCall → TurnComplete → OutputTranscript("Điểm chuẩn…") → Audio → TurnComplete;
    - chỉ có **một** `turn_end`;
    - DB có đúng một tin `assistant` chứa `"Điểm chuẩn"` và `tool_calls[0].name == "tra_diem_chuan"`.
  - `Turn_saves_user_and_assistant_with_live_channel_and_masked_pii`: transcript vào `"số tôi 0912345678"` được lưu thành `"số tôi [SĐT]"`, `kenh == "live"`.
  - `Citations_sent_before_turn_end_when_tools_returned_sources`.
  - `Latency_recorded_from_last_input_transcript`: dùng `FakeTimeProvider`, kiểm tra `latency_ms.first_audio` đúng số ms đã tua.
  - `Interrupted_turn_saves_partial_transcript`: OutputTranscript → Interrupted → TurnComplete, nên client nhận `interrupted` rồi `turn_end`, tin `assistant` giữ phần đã có.
  - `Stop_message_ends_session_with_close_1000`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(live): session runner bridging audio, transcripts, tools and turn persistence`.

---

### Task 5: Giới hạn thời lượng, GoAway, rớt phiên Gemini và nối lại bằng `resumeHandle`

**Files:**
- Modify: `Features/Live/LiveSessionRunner.cs`, `Features/Live/LiveEndpoints.cs`; test thêm trong `LiveSessionRunnerTests.cs`, `LiveEndpointTests.cs`

**Interfaces:**
- Consumes: `LiveSessionConfig.ResumeHandle` (Task 1); `LiveStart.ResumeHandle` (Task 3).
- Hành vi:
  - **Hết `Live:MaxSessionMinutes`** (đo bằng `TimeProvider`): chốt lượt dở, gửi `error het_thoi_gian` với title `"Phiên nói đã đạt thời lượng tối đa 10 phút. Bạn có thể bắt đầu phiên mới hoặc chuyển sang Chat."` (số phút lấy từ cấu hình), rồi đóng 1000.
  - **`LiveGoAway`, hoặc `ReceiveAsync` kết thúc hay ném lỗi khi client vẫn mở:** nếu đã có handle mới nhất thì nối lại Gemini **một lần**: `ConnectAsync(config with ResumeHandle = handle)`, cùng model đang dùng, thay phiên Gemini hiện tại (runner giữ phiên hiện tại trong một biến riêng; `LiveSessionContext.Gemini` chỉ là phiên đầu tiên) rồi tiếp tục cả hai vòng lặp mà không báo client. Không có handle, hoặc nối lại thất bại → chốt lượt dở (`CoLoi = true`), gửi `fallback_to_chat gemini_loi`, đóng 1000. Mỗi lần nối lại thành công được thêm một lần nữa (giới hạn này tính cho mỗi lần rớt, không phải cả phiên).
  - **Client nối lại:** khi `start.resumeHandle` có giá trị, lần kết nối đầu dùng handle đó. Nếu Gemini từ chối handle thì kết nối phiên mới bình thường, vẫn trong cùng `conversationId`.

- [ ] **Step 1: Viết test thất bại:**
  - `Session_time_cap_sends_het_thoi_gian_and_closes`: dùng `FakeTimeProvider` tua 10 phút.
  - `GoAway_reconnects_gemini_with_latest_handle_transparently`: fake phát `LiveResumptionHandle("h2")` rồi `LiveGoAway`, nên `Connects[^1].ResumeHandle == "h2"`; audio client gửi sau đó tới session mới; client không nhận `fallback_to_chat`.
  - `Gemini_drop_without_handle_sends_fallback_to_chat`.
  - `Client_start_with_resume_handle_passes_it_to_connect`.
  - `Rejected_resume_handle_falls_back_to_fresh_session`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(live): session cap, transparent GoAway reconnect and resume handles`.

---

### Task 6: API công khai cho widget (ticket, đánh giá) và CORS

**Files:**
- Create: `Features/Conversations/PublicConversationEndpoints.cs`, `tests/.../PublicConversationEndpointsTests.cs`, `tests/.../CorsTests.cs`
- Modify: `ConversationStore.cs` (`RateAsync`), `Program.cs` (CORS, policy `ticket`), `appsettings.json` / `appsettings.Development.json`, `backend/README.md` (mục cấu hình Live, CORS, giao thức `/ws/live`)

**Interfaces:**
- Produces:
  - `POST /api/tickets`:
    - body `{conversationId?, hoTen, lienHe, lyDo?}`, trả `201 {id}`;
    - `hoTen` từ 1 đến 100 ký tự sau trim;
    - `lienHe` là SĐT VN (bỏ khoảng trắng, dấu chấm, gạch nối rồi khớp `^(\+84|0)\d{9,10}$`) hoặc email (`^[^@\s]+@[^@\s]+\.[^@\s]+$`);
    - `lyDo` tối đa 500 ký tự, rỗng thì lưu `"Người dùng yêu cầu gặp cán bộ tư vấn"`;
    - `conversationId` không tồn tại thì lưu null;
    - lỗi trả 400 với title tiếng Việt;
    - rate limit policy `ticket`: `RateLimit:TicketPermitsPerMinute`, mặc định 5/phút/IP (`ApiFactory` đặt 100000).
  - `POST /api/messages/{id}/danh-gia`:
    - body `{giaTri}` ∈ {-1, 0, 1}, trả 204;
    - tin không tồn tại hoặc không phải `assistant` thì 404; giá trị khác thì 400;
    - rate limit policy `public` hiện có.
  - `ConversationStore.RateAsync(Guid messageId, short value, CancellationToken ct) -> Task<bool>`.
  - CORS policy `widget`: `WithOrigins(Cors:AllowedOrigins)`, methods `GET, POST`, header `Content-Type`. Áp cho `/api/chat`, `/api/tickets`, `/api/messages/*`, `/api/public/*`. Danh sách rỗng thì mọi yêu cầu khác origin bị từ chối. `/ws/live` dùng kiểm tra Origin riêng (Task 3) trên cùng danh sách.

- [ ] **Step 1: Viết test thất bại:**
  - `Ticket_created_with_phone_or_email`.
  - `Ticket_rejects_bad_contact_and_long_name` (theory).
  - `Ticket_with_unknown_conversation_stores_null`.
  - `Rating_updates_assistant_message`; `Rating_user_message_404`; `Rating_out_of_range_400`.
  - `CorsTests`:
    - `Preflight_from_allowed_origin_gets_allow_origin` (factory đặt `Cors:AllowedOrigins:0 = https://demo.example`);
    - `Preflight_from_other_origin_has_no_allow_origin`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt; cập nhật README.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(api): public ticket and rating endpoints, CORS allowlist for widget`.

---

### Task 7: Package dùng chung `@tdmu/chat-sse`

**Files:**
- Create: `frontend/packages/chat-sse/{package.json,tsconfig.json,vitest.config.ts,src/index.ts,src/index.test.ts}`
- Modify:
  - `frontend/pnpm-workspace.yaml`: thêm `"packages/*"`;
  - `frontend/package.json`: script `test`/`typecheck`/`build` thành `pnpm -r --if-present <script>`;
  - `frontend/apps/admin/package.json`: dependency `"@tdmu/chat-sse": "workspace:*"`;
  - `frontend/apps/admin/src/api/chat.ts`;
  - `pnpm-lock.yaml`.

**Interfaces:**
- Produces (`@tdmu/chat-sse`, `exports: "./src/index.ts"`, không cần build):
  ```ts
  export type ChatStreamEvent = /* đúng union hiện có trong admin src/api/chat.ts */;
  export function readChatStream(body: ReadableStream<Uint8Array>, onEvent: (e: ChatStreamEvent) => void, signal?: AbortSignal): Promise<void>;
  ```
- Admin `streamChat` giữ nguyên chữ ký, chỉ còn gọi `apiRequest` rồi `readChatStream(res.body, onEvent, signal)`; `ChatStreamEvent` được re-export từ `api/chat.ts`.

- [ ] **Step 1: Chuyển test parser** sang `index.test.ts`:
  - `Splits_events_across_chunks_and_crlf`, với `"\r"` nằm cuối một mảnh và `"\n"` ở mảnh sau;
  - `Ignores_unknown_and_malformed_blocks`;
  - `Parses_done_with_null_ids`;
  - `Abort_cancels_reader`.
- [ ] **Step 2: Chạy `pnpm -C frontend/packages/chat-sse test`, kỳ vọng FAIL.**
- [ ] **Step 3: Chuyển code; sửa admin dùng package.**
- [ ] **Step 4: Chạy `pnpm -C frontend install`, `pnpm -C frontend typecheck`, `pnpm -C frontend test`, kỳ vọng tất cả PASS** (admin vẫn 133 test). **Commit** `refactor(frontend): shared chat-sse package`.

---

### Task 8: Khung widget: build IIFE, Shadow DOM, nút nổi, hai tab

**Files:**
- Create in `frontend/packages/widget/`: `package.json`, `tsconfig.json`, `vite.config.ts`, `vitest.setup.ts`, `index.html` (trang dev), `public/demo.html`, `src/main.tsx`, `src/Widget.tsx`, `src/widget.css`, `src/storage.ts`, `src/Widget.test.tsx`, `src/storage.test.ts`

**Interfaces:**
- Produces:
  ```ts
  // src/storage.ts — mọi hàm nuốt lỗi storage
  export function getConversationId(): string | null; export function setConversationId(id: string): void;   // sessionStorage "tdmu-advisor:conversation"
  export function hasVoiceConsent(): boolean; export function setVoiceConsent(): void;                       // localStorage "tdmu-advisor:voice-consent"
  // src/Widget.tsx
  export type WidgetTab = "chat" | "voice";
  export function Widget(props: { apiBase: string }): JSX.Element;   // state: open, tab, conversationId (chia sẻ cho hai tab)
  // src/main.tsx
  export function mount(apiBase: string, host?: HTMLElement): void;  // tạo <div id="tdmu-advisor-root">, attachShadow({mode:"open"}), chèn <style> từ widget.css?inline, render <Widget>
  ```
- Khi tự chạy:
  - `apiBase` lấy từ `document.currentScript?.dataset.api`, dự phòng `document.querySelector('script[src*="advisor-widget"][data-api]')`. Bỏ dấu `/` cuối. Không có `data-api` → `console.error("advisor-widget: thiếu data-api")` và không render.
  - Gọi `mount` hai lần cũng không tạo widget thứ hai.
- Build Vite lib: `formats: ["iife"]`, `name: "TdmuAdvisorWidget"`, `fileName: () => "advisor-widget.js"`, `copyPublicDir: true`. Kết quả là đúng một file JS, CSS đã nhúng sẵn.
- CSS: `:host { all: initial; }`, rồi đặt `font-family`, `font-size: 15px`, `line-height: 1.5`, `color` bên trong, để CSS của trang chủ không lọt vào. Khung trợ lý toàn màn hình khi viewport ≤ 480px, ngược lại 380×600px ở góc phải dưới.
- Chữ hiển thị:
  - nút nổi có `aria-label="Mở trợ lý tuyển sinh"`;
  - tiêu đề `"Trợ lý tuyển sinh TDMU"`;
  - hai tab `"Chat"` và `"Nói"`, dùng `role="tab"`;
  - nút đóng có `aria-label="Đóng"`;
  - chân widget dùng câu ở Global Constraints.
- `public/demo.html`: trang mẫu có `<script src="./advisor-widget.js" data-api="http://localhost:5110" defer></script>`.

- [ ] **Step 1: Viết test thất bại:**
  - `Mount_renders_launcher_inside_shadow_root` (truy vấn qua `host.shadowRoot`);
  - `Mount_twice_keeps_single_widget`;
  - `Open_switch_tabs_and_close`;
  - `Conversation_id_shared_between_tabs` (tab Chat đặt id, tab Nói đọc được qua props);
  - `Storage_failures_are_swallowed` (stub `sessionStorage.getItem` ném lỗi).
- [ ] **Step 2: Chạy `pnpm -C frontend/packages/widget test`, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.** Tab Chat và Nói tạm là placeholder; Task 9 và 12 thay vào.
- [ ] **Step 4: Chạy test, rồi `pnpm -C frontend/packages/widget build`. Kỳ vọng PASS, và `dist/` chỉ có `advisor-widget.js` + `demo.html`. Commit** `feat(widget): IIFE build, shadow DOM shell with chat and voice tabs`.

---

### Task 9: Tab Chat của widget

**Files:**
- Create: `src/api.ts`, `src/chat/ChatView.tsx`, `src/chat/TicketForm.tsx`, `src/chat/ChatView.test.tsx`, `src/chat/TicketForm.test.tsx`, `src/test/server.ts` (MSW)
- Modify: `src/Widget.tsx`; `package.json` (dependency `@tdmu/chat-sse`)

**Interfaces:**
- Consumes: `readChatStream` (Task 7); API ở Task 6.
- Produces:
  ```ts
  export function streamChat(apiBase: string, body: { conversationId?: string; message: string }, onEvent: (e: ChatStreamEvent) => void, signal?: AbortSignal): Promise<void>;
  export function createTicket(apiBase: string, body: { conversationId?: string | null; hoTen: string; lienHe: string; lyDo?: string }): Promise<void>;  // ném Error(title) khi !ok
  export function rateMessage(apiBase: string, messageId: string, giaTri: -1 | 0 | 1): Promise<void>;
  export function ChatView(props: { apiBase: string; conversationId: string | null; onConversationId(id: string): void; seed?: ChatMessage[] }): JSX.Element;
  export type ChatMessage = { role: "user" | "assistant"; text: string; messageId?: string; citations?: { ten: string; url: string | null }[]; error?: boolean };
  ```
- Hành vi:
  - Bốn câu hỏi gợi ý hiển thị khi chưa có tin: `"Điểm chuẩn ngành Công nghệ thông tin năm nay?"`, `"Học phí một năm khoảng bao nhiêu?"`, `"Ngành Luật xét tổ hợp nào?"`, `"Khi nào hết hạn đăng ký xét tuyển?"`.
  - Ô nhập giới hạn 1.000 ký tự, có bộ đếm; Enter để gửi, Shift+Enter để xuống dòng; khi đang trả lời có nút "Dừng".
  - `delta` nối dần chữ vào tin trợ lý; `tool_status start` hiện "Đang tra cứu…"; `citations` hiện thành thẻ nguồn (có `url` thì là link `target="_blank" rel="noopener"`).
  - `done` lưu `messageId` và gọi `onConversationId`.
  - `error` hiện title trong tin, kèm nút "Gặp cán bộ tư vấn". Lỗi mạng hoặc non-2xx hiện `"Không kết nối được máy chủ, bạn thử lại sau nhé."`.
  - 👍/👎 chỉ có trên tin trợ lý đã có `messageId`. Bấm thì gọi `rateMessage`; bấm lại đúng nút đang chọn thì gửi 0.
  - Nút "Gặp cán bộ tư vấn" luôn có ở cuối tab, mở `TicketForm` với các trường "Họ tên", "Số điện thoại hoặc email", "Nội dung cần tư vấn (không bắt buộc)". Client kiểm tra cùng quy tắc với backend Task 6. Thành công thì hiện `"Đã gửi. Cán bộ tuyển sinh sẽ liên hệ bạn sớm."`.

- [ ] **Step 1: Viết test thất bại** (MSW trả SSE bằng `new Response(stream, {headers:{"Content-Type":"text/event-stream"}})`):
  - `Suggestion_click_sends_and_streams_answer`;
  - `Citations_render_as_source_cards`;
  - `Done_stores_message_and_conversation_id`;
  - `Error_event_shows_title_and_ticket_button`;
  - `Network_failure_shows_message`;
  - `Rating_toggles_and_posts`;
  - `Message_over_1000_chars_blocked`;
  - `Stop_aborts_stream`;
  - `Ticket_form_validates_and_submits`;
  - `Ticket_server_error_shows_title`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(widget): chat tab with streaming, citations, ratings and ticket form`.

---

### Task 10: Thư viện âm thanh của widget

**Files:**
- Create: `src/audio/pcm.ts`, `src/audio/pcm.test.ts`, `src/audio/player.ts`, `src/audio/player.test.ts`, `src/audio/capture.ts`, `src/audio/capture.test.ts`

**Interfaces:**
- Produces:
  ```ts
  export class Downsampler { constructor(inRate: number, outRate?: number /* 16000 */); push(chunk: Float32Array): Float32Array; }  // giữ phần dư giữa các lần push
  export function floatToPcm16(x: Float32Array): Int16Array;           // kẹp [-1,1], nhân 0x7fff
  export function pcm16ToFloat(buf: ArrayBuffer): Float32Array;        // little-endian
  export class FrameChunker { constructor(frameSamples?: number /* 640 */); push(x: Int16Array): ArrayBuffer[]; }
  export class PcmPlayer { constructor(ctx: AudioContext, sampleRate?: number /* 24000 */); enqueue(pcm: ArrayBuffer): void; clear(): void; readonly playing: boolean; }
  export type MicErrorCode = "tu_choi" | "khong_co_mic" | "khong_ho_tro";
  export class MicError extends Error { code: MicErrorCode }
  export interface MicCapture { stop(): Promise<void> }
  export function startMicCapture(ctx: AudioContext, onFrame: (pcm16k: ArrayBuffer) => void): Promise<MicCapture>;
  ```
- `Downsampler` dùng bộ lọc trung bình (box filter) trên khoảng `inRate/outRate` mẫu, hỗ trợ tỉ lệ lẻ như 44.100 → 16.000.
- `PcmPlayer`:
  - tạo `ctx.createBuffer(1, n, 24000)` cho từng gói;
  - lên lịch tại `max(ctx.currentTime, nextTime)`;
  - `clear()` gọi `stop()` mọi source đã lên lịch và đặt lại `nextTime`.
- `startMicCapture`:
  - `getUserMedia({audio:{channelCount:1, echoCancellation:true, noiseSuppression:true, autoGainControl:true}})`;
  - worklet nạp từ Blob URL (mã worklet là chuỗi trong `capture.ts`), gửi về khối Float32;
  - pipeline: `Downsampler(ctx.sampleRate)` → `floatToPcm16` → `FrameChunker` → `onFrame`;
  - `stop()` dừng mọi track, ngắt kết nối node;
  - map lỗi: không có `navigator.mediaDevices` → `khong_ho_tro`; `NotAllowedError` → `tu_choi`; `NotFoundError` → `khong_co_mic`.

- [ ] **Step 1: Viết test thất bại:**
  - `Downsample_48k_to_16k_halves_length_by_three`;
  - `Downsample_44100_streamed_in_pieces_equals_whole`;
  - `Downsample_constant_signal_preserved`;
  - `Float_to_pcm16_clamps`;
  - `Pcm16_roundtrip_little_endian`;
  - `Chunker_emits_640_sample_frames_and_keeps_rest`;
  - `Player_schedules_back_to_back_and_clear_stops_all` (dùng `AudioContext` giả chỉ có `currentTime`, `createBuffer`, `createBufferSource`, `destination`);
  - `Capture_maps_permission_errors` (stub `navigator.mediaDevices.getUserMedia` reject `DOMException("", "NotAllowedError")`);
  - `Capture_without_mediaDevices_is_khong_ho_tro`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(widget): audio capture, resampling, framing and playback queue`.

---

### Task 11: `LiveConnection`: client giao thức `/ws/live`

**Files:**
- Create: `src/live/LiveConnection.ts`, `src/live/LiveConnection.test.ts`

**Interfaces:**
- Produces:
  ```ts
  export type LiveEvent =
    | { type: "ready"; conversationId: string; model: string }
    | { type: "transcript_in" | "transcript_out"; text: string }
    | { type: "tool_status"; name: string; state: "start" | "end" }
    | { type: "citations"; items: { ten: string; url: string | null }[] }
    | { type: "interrupted" } | { type: "turn_end"; messageId: string }
    | { type: "fallback_to_chat"; reason: string } | { type: "error"; code: string; title: string }
    | { type: "reconnecting"; attempt: number } | { type: "closed" };
  export class LiveConnection {
    constructor(opts: { apiBase: string; conversationId: string | null; onEvent(e: LiveEvent): void; onAudio(pcm24k: ArrayBuffer): void;
                        WebSocketImpl?: typeof WebSocket; sleep?: (ms: number) => Promise<void> });
    start(): void;                     // mở ws(s)://…/ws/live, gửi start {conversationId, consent:true}
    sendAudio(pcm16k: ArrayBuffer): void;   // bỏ qua nếu chưa ready
    stop(): void;                      // gửi stop, đóng, không nối lại
  }
  ```
- URL: thay `http` bằng `ws` trong `apiBase` (giữ `s`), nối `/ws/live`; `binaryType = "arraybuffer"`.
- Ghi nhớ `resumeHandle` mới nhất và `conversationId` từ `ready`.
- Socket đóng ngoài ý muốn (không phải sau `stop`, `fallback_to_chat` hay `error`): phát `reconnecting {attempt}`, chờ 1.000/2.000/4.000 ms, rồi mở lại với start `{conversationId, consent:true, resumeHandle}`. `ready` thành công thì đặt lại bộ đếm. Thất bại lần thứ 3 thì phát `fallback_to_chat {reason:"mat_ket_noi"}`.
- JSON không hợp lệ thì bỏ qua.

- [ ] **Step 1: Viết test thất bại** (lớp `MockWebSocket` ghi lại `sent`, có `serverSend(json|ArrayBuffer)`, `serverClose(code)`):
  - `Start_sends_consent_and_conversation_id`;
  - `Audio_dropped_until_ready_then_sent`;
  - `Binary_messages_go_to_onAudio`;
  - `Unexpected_close_reconnects_with_resume_handle_and_backoff` (kiểm tra `sleep` được gọi với 1000 rồi 2000);
  - `Three_failed_reconnects_emit_fallback_to_chat`;
  - `Stop_does_not_reconnect`;
  - `Fallback_and_error_close_do_not_reconnect`;
  - `Https_api_uses_wss`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(widget): live websocket client with resume and backoff`.

---

### Task 12: Tab Nói

**Files:**
- Create: `src/voice/VoiceView.tsx`, `src/voice/VoiceView.test.tsx`
- Modify: `src/Widget.tsx` (truyền `onFallbackToChat`, dừng phiên khi đóng khung hoặc đổi tab)

**Interfaces:**
- Consumes: `LiveConnection` (Task 11); `PcmPlayer`, `startMicCapture`, `MicError` (Task 10); `rateMessage` (Task 9); `hasVoiceConsent`/`setVoiceConsent` (Task 8).
- Produces: `export function VoiceView(props: { apiBase: string; conversationId: string | null; onConversationId(id: string): void; onFallbackToChat(notice: string): void; active: boolean; deps?: VoiceDeps }): JSX.Element`, trong đó `VoiceDeps = { createAudioContext(): AudioContext; startMicCapture: typeof startMicCapture; LiveConnectionImpl: typeof LiveConnection }` để test thay thế.
- Hành vi:
  - **Lần đầu:** chưa có `hasVoiceConsent()` thì hiện thông báo đồng ý (câu ở Global Constraints) với nút "Đồng ý và bắt đầu" và "Dùng Chat". Đồng ý thì `setVoiceConsent()`.
  - **Bắt đầu:** nút micro lớn (`aria-label="Bắt đầu nói"` / `"Dừng"`). Bấm thì, **trong cùng handler của cú bấm**, tạo `AudioContext` và `resume()` (iOS Safari), `startMicCapture`, `new LiveConnection(...).start()`. Khung audio gửi qua `sendAudio`; `onAudio` đưa vào `player.enqueue`.
  - **Trạng thái hiển thị:** `"Đang kết nối…"`, `"Mình đang nghe…"` (sau `ready`), `"Đang tra cứu…"` (tool), `"Đang kết nối lại…"`. Transcript hai chiều hiện thành bong bóng cập nhật dần; thẻ nguồn theo `citations`; 👍/👎 sau `turn_end`.
  - `interrupted` → `player.clear()`.
  - `fallback_to_chat` → dừng mọi thứ, gọi `onFallbackToChat` với câu tương ứng:
    - `het_ngan_sach`: `"Kênh giọng nói tạm hết lượt sử dụng hôm nay. Mời bạn tiếp tục bằng Chat."`;
    - `qua_tai`: `"Kênh giọng nói đang quá tải. Mời bạn tiếp tục bằng Chat."`;
    - lý do khác: `"Kênh giọng nói đang gặp sự cố. Mời bạn tiếp tục bằng Chat."`

    Widget chuyển sang tab Chat, hiện thông báo đó, giữ `conversationId`.
  - `error` → dừng, hiện title.
  - **Lỗi micro:** `MicError` hiện câu theo mã, không tạo `LiveConnection`, kèm nút "Chuyển sang Chat":
    - `tu_choi`: `"Bạn chưa cho phép dùng micro. Hãy bật quyền micro cho trang này hoặc dùng Chat."`;
    - `khong_co_mic`: `"Không tìm thấy micro trên thiết bị."`;
    - `khong_ho_tro`: `"Trình duyệt không hỗ trợ ghi âm trên trang này (cần HTTPS)."`.
  - **Dừng:** khi bấm Dừng, `active` chuyển false (đóng khung hoặc đổi tab), hoặc `document.visibilityState === "hidden"`: `connection.stop()`, `capture.stop()`, `player.clear()`, `ctx.close()`. Trường hợp ẩn trang thì hiện `"Phiên nói đã dừng khi bạn rời trang."`.

- [ ] **Step 1: Viết test thất bại** (deps giả):
  - `First_use_requires_consent`;
  - `Start_creates_context_capture_and_connection_in_click`;
  - `Ready_shows_listening_and_frames_are_sent`;
  - `Transcripts_and_citations_render`;
  - `Interrupted_clears_playback`;
  - `Fallback_switches_to_chat_with_notice_and_keeps_conversation` (render `Widget` đầy đủ);
  - `Mic_denied_shows_message_and_no_socket`;
  - `Closing_panel_stops_mic_and_socket`;
  - `Hidden_page_stops_session`;
  - `Turn_end_enables_rating`.
- [ ] **Step 2: Chạy, kỳ vọng FAIL.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test, kỳ vọng PASS; commit** `feat(widget): voice tab with consent, live transcripts and chat fallback`.

---

### Task 13: E2E widget bằng Playwright, CI và tài liệu

**Files:**
- Create: `frontend/packages/widget/playwright.config.ts`, `frontend/packages/widget/e2e/widget.spec.ts`, `frontend/packages/widget/scripts/check-size.mjs`, `frontend/packages/widget/README.md`
- Modify: `frontend/packages/widget/package.json` (script `e2e`, `size`), `.github/workflows/ci.yml`, `docs/superpowers/plans/README.md`, `frontend/README.md`

**Interfaces:**
- Consumes: bản build `dist/advisor-widget.js` + `dist/demo.html` (Task 8).
- Playwright: `webServer: "pnpm build && pnpm exec vite preview --port 5174 --strictPort"`, `baseURL: http://localhost:5174`. Chromium chạy với `--use-fake-ui-for-media-stream` và `--use-fake-device-for-media-stream`. **Không cần backend**: API giả bằng `page.route("http://localhost:5110/api/**")` và `page.routeWebSocket("ws://localhost:5110/ws/live", …)`.

- [ ] **Step 1: Viết test e2e:**
  - `Chat_streams_answer_from_embedded_widget`: route `/api/chat` trả body SSE gồm `delta`×2, `citations`, `done`; mở `demo.html`; bấm nút nổi; bấm câu gợi ý đầu tiên; thấy câu trả lời và thẻ nguồn. Kèm kiểm tra không có lỗi trong console.
  - `Voice_sends_pcm_frames_and_plays_reply`:
    - mock WS trả `ready` khi nhận `start`;
    - kiểm tra nhận được ít nhất 5 khung nhị phân dài đúng 1.280 byte;
    - mock gửi `transcript_out` + một khung PCM 24 kHz (4.800 byte) + `turn_end`;
    - thấy bong bóng transcript, nút 👍.
  - `Voice_fallback_switches_to_chat`: mock gửi `fallback_to_chat {reason:"qua_tai"}`, nên tab Chat được chọn và câu "quá tải" hiển thị.
  - `Host_page_css_does_not_leak`: `demo.html` có `<style>* { font-size: 40px !important; color: red !important }</style>`; `getComputedStyle` của tiêu đề widget ra `font-size` bằng `"15px"`.
- [ ] **Step 2: `scripts/check-size.mjs`:** đọc `dist/advisor-widget.js`, thất bại nếu lớn hơn **120 KB**; script `size` chạy sau `build`.
- [ ] **Step 3: Chạy `pnpm -C frontend/packages/widget e2e` và `size`, kỳ vọng PASS.**
- [ ] **Step 4: CI:**
  - job `frontend`: không cần sửa (`pnpm -r`);
  - job `e2e`: thêm `pnpm -C frontend/packages/widget exec playwright install chromium` (đã có `--with-deps` từ bước admin), `pnpm -C frontend/packages/widget e2e`, `pnpm -C frontend/packages/widget size`, và upload `frontend/packages/widget/test-results` khi lỗi.
- [ ] **Step 5: Tài liệu:**
  - `packages/widget/README.md`: thẻ nhúng; yêu cầu HTTPS cho micro; thêm domain vào `Cors:AllowedOrigins`; chạy dev (`pnpm -C frontend/packages/widget dev`, mở `index.html`); danh sách kiểm tra thủ công trên iOS Safari (quyền micro, phát âm thanh sau khi bấm, chuyển tab thì dừng phiên).
  - `plans/README.md`: hàng 4 trỏ tới kế hoạch này.
- [ ] **Step 6: Chạy toàn bộ:** `dotnet test backend --filter "Category!=GeminiLive"`, `pnpm -C frontend typecheck`, `pnpm -C frontend test`, `pnpm -C frontend build`, cả hai bộ e2e. Kỳ vọng PASS. **Commit** `test(widget): e2e for embedded chat and voice, CI and docs`.
