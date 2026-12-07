# Kế hoạch 5: Hội thoại, ticket, dashboard + showcase

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cán bộ tuyển sinh xem lại hội thoại, xử lý ticket và theo dõi thống kê trong admin. Dữ liệu hội thoại hết hạn lưu giữ thì tự bị xóa. Ban giám khảo và người thử nghiệm dùng được một trang showcase có widget nhúng.

**Architecture:**
- **Backend:** mở rộng module `Features/Conversations`:
  - API admin (dưới `/api/admin`, bắt buộc đăng nhập) để đọc hội thoại, đổi trạng thái ticket và lấy thống kê;
  - `RetentionWorker` (BackgroundService) xóa hội thoại cũ.
  - Không có bảng mới, không có migration mới. Mọi dữ liệu đã có từ Kế hoạch 3–4: `conversation`, `message`, `ticket`, `live_session`.
- **Admin:** thêm ba trang (Hội thoại, Ticket, Dashboard) theo đúng mẫu đang dùng: antd, react-query, `apiFetch`. Nút "Tạo FAQ từ câu này" mở form thêm FAQ có sẵn dữ liệu.
- **Showcase:** app mới `frontend/apps/showcase`, React + react-router, CSS thuần. Có:
  - trang tuyển sinh mô phỏng, đọc `/api/public/nganh*`;
  - trang giới thiệu đề tài;
  - trang kết quả đánh giá, đọc các JSON được chép từ `eval/results` lúc build;
  - widget `advisor-widget.js` được chép vào lúc build.

**Tech Stack:** .NET 8, EF Core + Npgsql (đã có); React 18.3, react-router-dom 6, antd 5, @tanstack/react-query 5, Vite 5, Vitest 2, MSW 2, Playwright **1.63.0** (đều đã có trong workspace). **Không thêm thư viện biểu đồ**: biểu đồ là SVG tự vẽ.

**Spec:** `docs/superpowers/specs/2026-11-05-tdmu-voice-advisor-design.md`, các mục 6.2 (showcase), 7 (Hội thoại, Ticket, Dashboard), 8 (lưu giữ 12 tháng, PII), 10 (quyền admin), 11 (kiểm thử), 12 (đầu ra `eval/results/*.json`).

Việc tồn đọng: `p1-followups.md` … `p4-followups.md`. Việc được giao cho kế hoạch này là "job dọn dữ liệu theo thời hạn lưu giữ" (`p3-followups.md`).

## Global Constraints
- **Quyền:** mọi API mới đều nằm dưới group `/api/admin`, đăng ký trong `AuthEndpoints.cs` cạnh `admin.MapKbEndpoints()`. Không thêm API công khai nào.
- **Lỗi:** chỉ trả lỗi qua `ProblemResults` (`Infrastructure/Http`). Thông báo lỗi viết bằng tiếng Việt.
- **Múi giờ:** mọi lọc và nhóm theo ngày đều dùng ngày lịch Việt Nam. Lấy múi giờ từ `ToolText.VietnamTime` (cách `LiveBudget` đang làm).
  - Tham số `tu` và `den` có dạng `yyyy-MM-dd` và đều tính cả hai đầu.
  - `den < tu` hoặc khoảng dài hơn **366** ngày trả 400 "Khoảng ngày không hợp lệ".
- **Hỏi thử:** hội thoại có `LaHoiThu = true` không xuất hiện trong danh sách hội thoại, trong thống kê, hay trong dashboard.
- **Phân trang:** `page` bắt đầu từ 1 (mặc định 1); `pageSize` mặc định **20**, tối đa **100**. Ngoài khoảng thì kẹp lại vào khoảng, không trả lỗi. Kết quả có dạng `{ items, total }`.
- **Kênh:** `"chat"` (`ChatOrchestrator.Kenh`) và `"live"` (`LiveEndpoints.Kenh`). Nhãn hiển thị: "Chat" và "Giọng nói".
- **Trạng thái ticket:** chỉ có ba giá trị `moi` | `dang_xu_ly` | `xong`, nhãn tương ứng "Mới", "Đang xử lý", "Xong".
- **"Không tìm thấy":** một tin trả lời của trợ lý được tính là `khong_tim_thay` khi `tool_calls` có ít nhất một phần tử với `ket_qua = "khong_tim_thay"`.
- **"Chưa trả lời được":** tin trả lời của trợ lý có `khong_tim_thay` hoặc có `co_loi = true`.
- **Lưu giữ:**
  - `Conversations:RetentionMonths = 12` (spec 8), giá trị nhỏ hơn 1 bị coi là 1.
  - `Conversations:RetentionEnabled = true`; cấu hình `Testing` đặt `false`.
  - `Conversations:RetentionSweepHours = 24` (quyết định của kế hoạch này).
  - Xóa hội thoại thì xóa luôn `message` và `live_session` (đã cascade). Ticket **được giữ lại** với `conversation_id = null` (FK đã có `SET NULL`).
- **PII:** API admin trả về `noi_dung` đã che như đang lưu. Liên hệ đầy đủ chỉ xuất hiện trong API ticket.
- **Showcase:**
  - cổng dev **5174** (đã có trong `Cors:AllowedOrigins` của Development);
  - biến build `VITE_API_BASE`, mặc định `http://localhost:5110`;
  - chân trang mọi trang ghi đúng câu: `Bản demo đề tài NCKH sinh viên, không phải website chính thức`.
- **JSON kết quả đánh giá** (hợp đồng với Kế hoạch 6): mỗi file `eval/results/<yyyy-MM-dd>_<cauHinh>.json` có dạng
  `{ "ngay": "yyyy-MM-dd", "cauHinh": string, "moTa"?: string, "chiSo": { "tyLeDung"?, "tyLeGoiToolDung"?, "soCauSaiSoLieu"?, "tyLeTuChoiDung"?, "wer"?, "latencyP50Ms"?, "latencyP95Ms"?, "sus"? } }`.
  Tỉ lệ là số trong khoảng 0–1. Showcase bỏ qua file thiếu `ngay`, thiếu `cauHinh` hoặc thiếu `chiSo`.
- **Mục tiêu hiển thị** (spec 1.2): đúng ≥ 0,85; gọi tool đúng ≥ 0,95; sai số liệu = 0; từ chối đúng ≥ 0,90; WER < 0,15; p50 < 2000 ms; p95 < 3500 ms; SUS ≥ 70.

## Review Focus
1. **Ranh giới ngày Việt Nam:**
   - hội thoại bắt đầu lúc 23:30 giờ Việt Nam (16:30 UTC) thuộc ngày đó;
   - hội thoại lúc 00:30 giờ Việt Nam thuộc ngày hôm sau;
   - áp dụng cho cả bộ lọc danh sách (Task 1) và biểu đồ theo ngày (Task 3).
2. **Không có dữ liệu:**
   - các tỉ lệ thống kê trả `null`, không trả `NaN` và không lỗi chia cho 0 (Task 3);
   - dashboard hiện "—" thay vì "NaN%" (Task 7).
3. **Hội thoại lạ:**
   - hội thoại không có tin nào, hoặc chỉ có tin của trợ lý: danh sách hiện `cauHoiDau = null` thành "(không có câu hỏi)";
   - trang chi tiết hiện "Chưa có tin nhắn" (Task 1, Task 5).
4. **Dữ liệu chép sang form FAQ:**
   - câu hỏi và câu trả lời dài được chuyển qua `navigate(..., { state })`, không qua query string, để không lộ vào URL và lịch sử trình duyệt;
   - mở `/kb/faq` trực tiếp, không có state, thì không tự mở form (Task 6).
5. **Showcase khi API lỗi hoặc chưa xuất bản:**
   - danh sách rỗng hiện "Chưa có dữ liệu ngành";
   - 404 ở trang chi tiết hiện "Không tìm thấy ngành";
   - lỗi mạng hiện "Không tải được dữ liệu" kèm nút "Thử lại" (Task 8).

---

### Task 1: API admin đọc hội thoại (danh sách có lọc, chi tiết)

**Files:**
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/AdminConversationEndpoints.cs`
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/ConversationQueries.cs`
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/VietnamDateRange.cs`
- Modify: `backend/src/Tdmu.Advisor.Api/Infrastructure/Auth/AuthEndpoints.cs` (thêm `admin.MapAdminConversationEndpoints()`)
- Modify: `backend/src/Tdmu.Advisor.Api/Program.cs` (đăng ký `ConversationQueries` scoped)
- Test: `backend/tests/Tdmu.Advisor.Tests/AdminConversationEndpointsTests.cs`

**Interfaces:**
- Produces:
  - `VietnamDateRange.TryParse(string? tu, string? den, DateOnly todayVn, int defaultDays, out (DateTime StartUtc, DateTime EndUtc, DateOnly Tu, DateOnly Den) range) -> bool`. Thiếu cả hai tham số thì dùng `defaultDays` ngày gần nhất, tính tới hôm nay. `EndUtc` là 00:00 giờ Việt Nam của ngày `Den + 1`. Task 3 dùng lại hàm này.
  - `VietnamDateRange.TodayVn(TimeProvider) -> DateOnly`.
  - `GET /api/admin/conversations?tu&den&kenh&danhGiaXau&khongTimThay&page&pageSize`:
    - trả `{ items: ConversationListItem[], total }`, sắp theo `batDau` giảm dần;
    - `ConversationListItem(Guid Id, string KenhDauTien, DateTime BatDau, int SoTin, string? CauHoiDau, bool CoDanhGiaXau, bool CoKhongTimThay, bool CoTicket)`;
    - `CauHoiDau` là `noi_dung` của tin `user` sớm nhất;
    - danh sách không lọc theo ngày khi thiếu cả `tu` lẫn `den`.
  - `GET /api/admin/conversations/{id}` trả `ConversationDetail(Guid Id, string KenhDauTien, DateTime BatDau, string? UserAgent, bool DongYGiongNoi, IReadOnlyList<MessageView> Messages, IReadOnlyList<TicketView> Tickets)`. Hội thoại không tồn tại hoặc là hỏi thử thì trả 404 "Không tìm thấy hội thoại".
    - `MessageView(Guid Id, string VaiTro, string Kenh, string NoiDung, JsonNode? ToolCalls, JsonNode? LatencyMs, short DanhGia, bool CoLoi, DateTime TaoLuc)`, sắp theo `TaoLuc` rồi `Id`;
    - `TicketView(Guid Id, Guid? ConversationId, string HoTen, string LienHe, string LyDo, string TrangThai, DateTime TaoLuc)`. Task 2 dùng lại record này.

- [ ] **Step 1: Viết test thất bại** trong `AdminConversationEndpointsTests` (`[Collection]` dùng `ApiFactory`, `ResetDatabaseAsync` ở đầu, `AuthHelper.AdminClientAsync`). Seed dữ liệu trực tiếp qua `AdvisorDbContext`.
  - `List_requires_admin`: client không có token gọi danh sách → 401.
  - `List_excludes_playground_and_sorts_newest_first`: 3 hội thoại, trong đó 1 có `LaHoiThu=true` → `total == 2`, và hội thoại mới hơn đứng trước.
  - `List_filters_by_vietnam_date`: hai hội thoại lúc `2027-01-10T16:30Z` (23:30 ngày 10/01 giờ Việt Nam) và `2027-01-10T17:30Z` (00:30 ngày 11/01).
    - `?tu=2027-01-10&den=2027-01-10` → chỉ có cái thứ nhất;
    - `?tu=2027-01-11&den=2027-01-11` → chỉ có cái thứ hai.
  - `List_rejects_bad_range`: `tu=2027-02-01&den=2027-01-01` → 400; `tu=2026-01-01&den=2027-06-01` → 400; `tu=abc` → 400.
  - `List_filters_kenh_rating_and_not_found`:
    - `?kenh=live` chỉ còn hội thoại có `KenhDauTien = "live"`;
    - `?danhGiaXau=true` chỉ còn hội thoại có tin trợ lý với `DanhGia = -1`;
    - `?khongTimThay=true` chỉ còn hội thoại có tin trợ lý với `ToolCalls = [{"name":"tra_diem_chuan","args":{},"ket_qua":"khong_tim_thay"}]`. Hội thoại chỉ có `ket_qua = "ok"` không được trả về.
  - `List_item_fields`: một hội thoại gồm 2 tin `user` và 2 tin `assistant`, có 1 ticket → `soTin == 4`, `cauHoiDau` là câu user đầu tiên, `coTicket == true`. Một hội thoại không có tin nào → `soTin == 0` và `cauHoiDau == null`.
  - `List_clamps_paging`: 25 hội thoại.
    - `?pageSize=500` → 25 item (kẹp về 100);
    - `?page=0&pageSize=10` → 10 item;
    - `?page=3&pageSize=10` → 5 item; `total == 25` trong cả ba trường hợp.
  - `Detail_returns_messages_tools_latency_and_tickets`: chi tiết trả tin theo thứ tự thời gian. `toolCalls[0].name == "tra_diem_chuan"`, `latencyMs.total` được giữ nguyên, và `tickets[0].lienHe` là liên hệ đầy đủ.
  - `Detail_404_for_unknown_and_playground`.

- [ ] **Step 2: Chạy test và xác nhận thất bại**
  Run: `dotnet test backend/Tdmu.Advisor.sln --filter "FullyQualifiedName~AdminConversationEndpointsTests"`
  Expected: FAIL (404 do chưa có route, hoặc lỗi biên dịch).

- [ ] **Step 3: Cài đặt** `VietnamDateRange`, `ConversationQueries` (các method `ListAsync(ConversationFilter, int page, int pageSize, CancellationToken)` và `GetAsync(Guid, CancellationToken)`), cùng các endpoint.
  - Lọc `khongTimThay` bằng truy vấn jsonb containment của PostgreSQL: `tool_calls @> '[{"ket_qua":"khong_tim_thay"}]'::jsonb`.
    - Cột `ToolCalls` đi qua value converter `JsonNode→string`, nên nếu `EF.Functions.JsonContains` không dịch được thì lấy tập `conversation_id` khớp bằng `db.Database.SqlQuery<Guid>($"...")` rồi lọc `Contains`.
  - Đếm `SoTin`, `CoDanhGiaXau`, `CoTicket` bằng subquery trong cùng projection, không N+1.

- [ ] **Step 4: Chạy test và xác nhận đạt.** Lệnh như Step 2. Expected: PASS.

- [ ] **Step 5: Commit** `feat(conversations): admin API danh sách và chi tiết hội thoại`

---

### Task 2: API admin cho ticket

**Files:**
- Modify: `backend/src/Tdmu.Advisor.Api/Features/Conversations/AdminConversationEndpoints.cs`
- Modify: `backend/src/Tdmu.Advisor.Api/Features/Conversations/ConversationQueries.cs`
- Test: `backend/tests/Tdmu.Advisor.Tests/AdminTicketEndpointsTests.cs`

**Interfaces:**
- Consumes: `TicketView` từ Task 1.
- Produces:
  - `GET /api/admin/tickets?trangThai&page&pageSize` trả `{ items: TicketView[], total }`.
    - Ticket `moi` đứng trước, sau đó `dang_xu_ly`, rồi `xong`; trong cùng một nhóm, ticket có `TaoLuc` mới hơn đứng trước.
    - `trangThai` không thuộc ba giá trị cho phép → 400 "Trạng thái không hợp lệ".
  - `PATCH /api/admin/tickets/{id}` với body `{ trangThai }`:
    - thành công trả 200 kèm `TicketView` đã cập nhật;
    - giá trị sai → 400 "Trạng thái không hợp lệ";
    - không có ticket → 404 "Không tìm thấy ticket".
  - `TicketStatuses.All = ["moi","dang_xu_ly","xong"]` (static class trong `Ticket.cs`).

- [ ] **Step 1: Viết test thất bại**
  - `Tickets_require_admin` → 401.
  - `Tickets_sorted_by_status_then_newest`: thứ tự trả về đúng như mô tả ở trên.
  - `Tickets_filter_by_status`: `?trangThai=xong` chỉ còn ticket `xong`; `?trangThai=abc` → 400.
  - `Patch_updates_status`: PATCH `{ "trangThai": "dang_xu_ly" }` → 200, và đọc lại từ DB thấy đã đổi.
  - `Patch_rejects_invalid_and_unknown`: `{ "trangThai": "dong" }` → 400; `{}` → 400; id lạ → 404.
  - `Ticket_without_conversation_is_listed`: ticket có `ConversationId = null` vẫn được trả về với `conversationId == null`.

- [ ] **Step 2: Chạy test và xác nhận thất bại.** `dotnet test backend/Tdmu.Advisor.sln --filter "FullyQualifiedName~AdminTicketEndpointsTests"` → FAIL.
- [ ] **Step 3: Cài đặt** các endpoint, cùng `ListTicketsAsync` và `SetTicketStatusAsync(Guid, string, CancellationToken) -> TicketView?` trong `ConversationQueries`. Sắp xếp theo trạng thái bằng biểu thức `CASE` trong `OrderBy`, không sắp theo chữ cái.
- [ ] **Step 4: Chạy test và xác nhận đạt.**
- [ ] **Step 5: Commit** `feat(conversations): admin API ticket (danh sách, đổi trạng thái)`

---

### Task 3: API thống kê cho dashboard

**Files:**
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/StatsService.cs`
- Modify: `backend/src/Tdmu.Advisor.Api/Features/Conversations/AdminConversationEndpoints.cs`
- Modify: `backend/src/Tdmu.Advisor.Api/Program.cs` (đăng ký `StatsService` scoped)
- Test: `backend/tests/Tdmu.Advisor.Tests/StatsEndpointTests.cs`

**Interfaces:**
- Consumes: `VietnamDateRange` (Task 1); `LiveOptions.DailyMinuteBudget`; `TimeProvider` (test dùng `ApiFactory.Clock`).
- Produces: `GET /api/admin/thong-ke?tu&den`. Không truyền tham số thì lấy **30** ngày gần nhất, tính tới hôm nay theo giờ Việt Nam. Kết quả là `StatsView`:
  - `Tu`, `Den` (`yyyy-MM-dd`), `TongHoiThoai`.
  - `HoiThoaiTheoNgay: [{ Ngay: "yyyy-MM-dd", Chat, Live }]`:
    - có **đủ mọi ngày** trong khoảng, ngày không có dữ liệu thì bằng 0;
    - nhóm theo `KenhDauTien` và theo ngày Việt Nam của `BatDau`.
  - `TyLeChuyenCanBo`: số hội thoại có ít nhất 1 ticket chia cho `TongHoiThoai`; `null` khi `TongHoiThoai = 0`.
  - `SoDanhGiaTot`, `SoDanhGiaXau`, và `TyLeDanhGiaXau = xấu / (tốt + xấu)`; `null` khi tổng bằng 0.
  - `ChuDeHayHoi: [{ Tool, SoLan }]`: tối đa 10 mục, đếm tên tool trong `tool_calls` của tin trợ lý, sắp giảm dần.
  - `CauChuaTraLoiDuoc: [{ ConversationId, CauHoi, TaoLuc }]`:
    - tối đa 20 mục, mới nhất trước;
    - `CauHoi` là tin `user` gần nhất đứng trước một tin trợ lý "chưa trả lời được" trong cùng hội thoại.
  - `PhutLiveTrongKhoang`: tổng `so_giay / 60` của các `live_session` có `BatDau` nằm trong khoảng, làm tròn 1 chữ số thập phân.
  - `PhutLiveHomNay`: tính như trên nhưng chỉ cho hôm nay. `NganSachPhutNgay`: lấy từ `Live:DailyMinuteBudget`.
  - Mọi số liệu đều chỉ tính trên hội thoại `LaHoiThu = false`, có `BatDau` nằm trong khoảng. Tin nhắn và ticket được lọc theo hội thoại của chúng.

- [ ] **Step 1: Viết test thất bại** (đặt `ApiFactory.Clock` về `2027-01-15T05:00Z`):
  - `Stats_require_admin` → 401.
  - `Stats_empty_returns_nulls_and_zero_days`: không có dữ liệu → `tongHoiThoai == 0`, `tyLeChuyenCanBo == null`, `tyLeDanhGiaXau == null`, và `hoiThoaiTheoNgay` có 30 phần tử đều bằng 0, phần tử cuối là `2027-01-15`.
  - `Stats_groups_days_in_vietnam_time`: hội thoại `chat` lúc `2027-01-10T16:30Z` và hội thoại `live` lúc `2027-01-10T17:30Z` → ngày `2027-01-10` có `chat=1, live=0`; ngày `2027-01-11` có `chat=0, live=1`.
  - `Stats_rates_topics_and_unanswered`: 4 hội thoại, trong đó 1 có ticket → `tyLeChuyenCanBo == 0.25`.
    - 3 tin có `DanhGia = 1` và 1 tin có `DanhGia = -1` → `tyLeDanhGiaXau == 0.25`;
    - `tra_diem_chuan` được gọi 3 lần và `tra_hoc_phi` 1 lần → `chuDeHayHoi[0] == { tool: "tra_diem_chuan", soLan: 3 }`;
    - một tin trợ lý `khong_tim_thay` đứng sau câu "ngành vũ trụ học?" và một tin `CoLoi=true` → cả hai câu hỏi đều có trong `cauChuaTraLoiDuoc`.
  - `Stats_excludes_playground`: hội thoại hỏi thử có ticket và có đánh giá `-1` → mọi số đều không đổi.
  - `Stats_live_minutes`: `live_session` 90 giây hôm nay và 30 giây hôm qua, khoảng là 2 ngày → `phutLiveTrongKhoang == 2.0`, `phutLiveHomNay == 1.5`, `nganSachPhutNgay == 300`.
  - `Stats_rejects_bad_range` → 400.
- [ ] **Step 2: Chạy test và xác nhận thất bại.** `--filter "FullyQualifiedName~StatsEndpointTests"`
- [ ] **Step 3: Cài đặt `StatsService.GetAsync(DateTime startUtc, DateTime endUtc, DateOnly tu, DateOnly den, CancellationToken) -> StatsView`.**
  - Nhóm theo ngày bằng SQL: `(c.bat_dau at time zone 'Asia/Ho_Chi_Minh')::date`. Cột là `timestamptz`.
  - Tách tên tool bằng `jsonb_array_elements(m.tool_calls)->>'name'`.
  - Các ngày trống được lấp trong C#.
  - Dùng `SqlQuery<T>` cho các truy vấn mà LINQ không dịch được. Mọi tham số phải truyền qua interpolation có tham số hóa, không được nối chuỗi.
- [ ] **Step 4: Chạy test và xác nhận đạt.**
- [ ] **Step 5: Commit** `feat(conversations): API thống kê cho dashboard`

---

### Task 4: Job xóa hội thoại quá hạn lưu giữ

**Files:**
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/ConversationRetention.cs`
- Create: `backend/src/Tdmu.Advisor.Api/Features/Conversations/RetentionWorker.cs`
- Modify: `backend/src/Tdmu.Advisor.Api/Program.cs`, `appsettings.json` (thêm section `Conversations`)
- Modify: `backend/tests/Tdmu.Advisor.Tests/Infrastructure/ApiFactory.cs` (đặt `Conversations:RetentionEnabled=false`)
- Test: `backend/tests/Tdmu.Advisor.Tests/ConversationRetentionTests.cs`

**Interfaces:**
- Produces:
  - `ConversationRetention(AdvisorDbContext db, IConfiguration config).PurgeAsync(DateTimeOffset now, CancellationToken) -> Task<int>`: xóa mọi hội thoại có `BatDau < now - RetentionMonths tháng` (dùng `AddMonths`) bằng `ExecuteDeleteAsync`, và trả về số hội thoại đã xóa.
  - `RetentionWorker(IServiceScopeFactory, IConfiguration, TimeProvider, ILogger<RetentionWorker>)`:
    - chạy `PurgeAsync` ngay khi khởi động, sau đó lặp lại mỗi `RetentionSweepHours` giờ. Chờ bằng `Task.Delay(TimeSpan, TimeProvider, ct)`;
    - ghi log số hội thoại đã xóa ở mức Information khi số đó lớn hơn 0;
    - lỗi chỉ ghi log Error rồi chờ tới lần quét sau. Mẫu xử lý giống `IngestionWorker`.
  - Chỉ đăng ký worker khi `Conversations:RetentionEnabled` bằng true.

- [ ] **Step 1: Viết test thất bại**
  - `Purge_deletes_only_older_than_retention`: `now = 2027-06-15T00:00Z`, với hai hội thoại:
    - `BatDau = 2026-06-14T23:59Z`: bị xóa, cùng message và `live_session` của nó;
    - `BatDau = 2026-06-15T00:01Z`: còn nguyên.
    - Hàm trả về `1`.
  - `Purge_keeps_tickets_and_nulls_conversation`: ticket của hội thoại bị xóa vẫn còn, `ConversationId == null`, `LienHe` không đổi.
  - `Purge_respects_configured_months_and_floor`:
    - `RetentionMonths = 1` → xóa hội thoại 40 ngày tuổi;
    - `RetentionMonths = 0` → được coi là 1, nên hội thoại 10 ngày tuổi vẫn còn.
    - Dựng `ConversationRetention` thủ công với `ConfigurationBuilder().AddInMemoryCollection`.
  - `Worker_purges_on_start_and_after_interval`:
    - dựng `RetentionWorker` với `FakeTimeProvider`, một `IServiceScopeFactory` thật lấy từ `ApiFactory.Services`, và `RetentionSweepHours = 24`;
    - seed hội thoại cũ, khởi động worker, chờ có điều kiện tới khi hội thoại biến mất (tối đa 5 s);
    - seed thêm hội thoại cũ, `Clock.Advance(24h)`, rồi lại chờ có điều kiện tới khi nó biến mất.
- [ ] **Step 2: Chạy test và xác nhận thất bại.** `--filter "FullyQualifiedName~ConversationRetentionTests"`
- [ ] **Step 3: Cài đặt** cả hai lớp và phần cấu hình: `"Conversations": { "RetentionMonths": 12, "RetentionEnabled": true, "RetentionSweepHours": 24 }`.
- [ ] **Step 4: Chạy toàn bộ backend** `dotnet test backend/Tdmu.Advisor.sln --filter "Category!=GeminiLive"` → PASS. Worker bị tắt trong `Testing`, nên các test khác không bị ảnh hưởng.
- [ ] **Step 5: Commit** `feat(conversations): job xóa hội thoại quá hạn lưu giữ`

---

### Task 5: Admin — trang Hội thoại (danh sách và chi tiết)

**Files:**
- Create: `frontend/apps/admin/src/api/conversations.ts`
- Create: `frontend/apps/admin/src/conversations/ConversationsPage.tsx`
- Create: `frontend/apps/admin/src/conversations/ConversationDetailPage.tsx`
- Create: `frontend/apps/admin/src/conversations/labels.ts`
- Modify: `frontend/apps/admin/src/api/types.ts`, `src/App.tsx` (route `/hoi-thoai`, `/hoi-thoai/:id`), `src/layout/AdminLayout.tsx` (thêm menu "Hội thoại")
- Test: `frontend/apps/admin/src/conversations/ConversationsPage.test.tsx`, `ConversationDetailPage.test.tsx`

**Interfaces:**
- Consumes: các API của Task 1. Kiểu TypeScript là bản camelCase của `ConversationListItem`, `ConversationDetail`, `MessageView`, `TicketView`.
- Produces:
  - `useConversations(filter: ConversationFilter, page: number, pageSize: number)`;
  - `useConversation(id: string)`;
  - `type ConversationFilter = { tu?: string; den?: string; kenh?: "chat" | "live"; danhGiaXau?: boolean; khongTimThay?: boolean }`;
  - trong `labels.ts`:
    - `KENH_LABELS = { chat: "Chat", live: "Giọng nói" }`;
    - `TOOL_LABELS` cho 8 tool: `tim_nganh` "Tìm ngành", `tra_diem_chuan` "Điểm chuẩn", `tra_chi_tieu` "Chỉ tiêu", `tra_to_hop` "Tổ hợp", `tra_hoc_phi` "Học phí", `tra_lich_tuyen_sinh` "Lịch tuyển sinh", `tim_kiem_tri_thuc` "Tìm trong tài liệu", `chuyen_tiep_can_bo` "Chuyển cán bộ";
    - `toolLabel(name)` trả nguyên tên khi không có nhãn;
    - Task 7 dùng lại các nhãn này.
  - Nút "Tạo FAQ từ câu này" chưa có ở task này; Task 6 sẽ thêm vào `ConversationDetailPage`.

- [ ] **Step 1: Viết test thất bại** (MSW, `renderWithProviders`):
  - `lists conversations with labels`:
    - bảng hiện thời điểm bắt đầu theo định dạng `DD/MM/YYYY HH:mm`, kênh "Giọng nói", số tin, và câu hỏi đầu;
    - `cauHoiDau = null` thì hiện "(không có câu hỏi)";
    - có tag "👎" khi `coDanhGiaXau` và tag "Không tìm thấy" khi `coKhongTimThay`.
  - `sends filters as query params`:
    - chọn kênh "Giọng nói", tick "Có 👎" và tick "Có câu không tìm thấy" → request cuối có `kenh=live&danhGiaXau=true&khongTimThay=true&page=1`;
    - đổi trang 2 → `page=2`.
  - `row click opens detail`: bấm vào một dòng thì điều hướng tới `/hoi-thoai/<id>`.
  - `detail shows messages, tools and latency`:
    - tin user và tin trợ lý hiện theo thứ tự;
    - tin trợ lý có danh sách tool dạng "Điểm chuẩn — khong_tim_thay", mở rộng ra xem được args dạng JSON;
    - độ trễ hiện "Phản hồi đầu: 850 ms · Tổng: 2100 ms" lấy từ `latencyMs.first_token/total` (kênh live dùng các khóa có trong `latencyMs`, hiện dạng key: value);
    - đánh giá hiện 👍/👎;
    - ticket của hội thoại hiện họ tên và trạng thái.
  - `detail empty and 404`: `messages: []` thì hiện "Chưa có tin nhắn"; API trả 404 thì hiện "Không tìm thấy hội thoại".
- [ ] **Step 2: Chạy test và xác nhận thất bại.** `pnpm -C frontend/apps/admin test -- conversations`
- [ ] **Step 3: Cài đặt** theo mẫu của `ReleasesPage` và `DocumentsPage`:
  - bộ lọc ngày dùng `DatePicker.RangePicker`, gửi lên dạng `YYYY-MM-DD`;
  - `pageSize = 20`;
  - query key là `["conversations", filter, page]`.
- [ ] **Step 4: Chạy test và xác nhận đạt;** `pnpm -C frontend/apps/admin typecheck` → OK.
- [ ] **Step 5: Commit** `feat(admin): trang Hội thoại`

---

### Task 6: Admin — "Tạo FAQ từ câu này" và trang Ticket

**Files:**
- Create: `frontend/apps/admin/src/api/tickets.ts`, `frontend/apps/admin/src/tickets/TicketsPage.tsx`
- Modify: `frontend/apps/admin/src/conversations/ConversationDetailPage.tsx`, `frontend/apps/admin/src/kb/KbEntityPage.tsx`, `src/App.tsx` (route `/ticket`), `src/layout/AdminLayout.tsx` (menu "Ticket")
- Test: `frontend/apps/admin/src/tickets/TicketsPage.test.tsx`, bổ sung `ConversationDetailPage.test.tsx`, `kb/KbEntityPage.test.tsx`

**Interfaces:**
- Consumes: API của Task 2; `TicketView` lấy từ `api/types.ts` (Task 5).
- Produces:
  - `useTickets(trangThai: TicketStatus | undefined, page: number)`;
  - `useSetTicketStatus()`, invalidate `["tickets"]` và `["conversations"]`;
  - `TICKET_STATUS_LABELS = { moi: "Mới", dang_xu_ly: "Đang xử lý", xong: "Xong" }`;
  - `KbEntityPage` nhận dữ liệu điền sẵn qua `location.state`:
    - kiểu `{ prefill: Record<string, unknown> }`;
    - khi có state thì mở modal "Thêm mới" với các giá trị đó (chỉ những field có trong `config.fields`);
    - sau đó xóa state bằng `navigate(location.pathname, { replace: true, state: null })`, để reload trang không mở lại modal.

- [ ] **Step 1: Viết test thất bại**
  - `ConversationDetailPage`, test `create FAQ from a question`:
    - mỗi tin `user` có nút "Tạo FAQ từ câu này";
    - bấm vào thì điều hướng tới `/kb/faq` với state `{ prefill: { cauHoi: <nội dung tin user>, traLoi: <tin trợ lý ngay sau, nếu có> } }`;
    - URL không có query string. Kiểm bằng route giả `/kb/faq` hiện `JSON.stringify(location.state)` và `location.search`.
  - `KbEntityPage`:
    - `opens create modal from prefill state`: render route `/kb/faq` với state prefill → modal "Thêm mới: Câu hỏi thường gặp" mở ra, ô "Câu hỏi" có sẵn giá trị;
    - `no state, no modal`: mở trực tiếp thì không có dialog nào.
  - `TicketsPage`:
    - `lists tickets with status labels and conversation link`: hiện họ tên, liên hệ, lý do, "Mới", và link "Xem hội thoại" tới `/hoi-thoai/<id>` (không có link khi `conversationId = null`);
    - `filters by status`: chọn "Xong" → request có `trangThai=xong`;
    - `changes status`: chọn "Đang xử lý" trong Select của một dòng → PATCH body `{ trangThai: "dang_xu_ly" }` và hiện message "Đã cập nhật trạng thái";
    - lỗi 400 thì hiện title lỗi.
- [ ] **Step 2: Chạy test và xác nhận thất bại.**
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy test admin và typecheck, xác nhận đạt.**
- [ ] **Step 5: Commit** `feat(admin): tạo FAQ từ hội thoại và trang Ticket`

---

### Task 7: Admin — Dashboard

**Files:**
- Create: `frontend/apps/admin/src/api/stats.ts`
- Create: `frontend/apps/admin/src/dashboard/DashboardPage.tsx`
- Create: `frontend/apps/admin/src/dashboard/DailyBarChart.tsx`
- Modify: `src/App.tsx` (route `/dashboard`; route `/` chuyển hướng tới `/dashboard`), `src/layout/AdminLayout.tsx` (menu "Dashboard" ở đầu danh sách)
- Test: `frontend/apps/admin/src/dashboard/DashboardPage.test.tsx`, `DailyBarChart.test.tsx`; cập nhật test `redirects / to /kb/nganh…` trong `AdminLayout.test.tsx` thành chuyển hướng tới `/dashboard`

**Interfaces:**
- Consumes: `GET /api/admin/thong-ke` (Task 3); `toolLabel` (Task 5).
- Produces:
  - `useStats(tu?: string, den?: string)`;
  - `formatRate(v: number | null) -> string`: `0.25 → "25%"`, `null → "—"`, làm tròn tới số nguyên.
  - `DailyBarChart({ data: { ngay: string; chat: number; live: number }[] })`:
    - SVG cột chồng, có `role="img"` và `aria-label="Hội thoại theo ngày"`;
    - mỗi cột có `<title>` dạng "dd/MM: Chat x, Giọng nói y";
    - có chú thích hai màu; dữ liệu toàn số 0 vẫn vẽ được, không chia cho 0.

- [ ] **Step 1: Viết test thất bại**
  - `formatRate`: `0.25 → "25%"`, `0 → "0%"`, `null → "—"`.
  - `DailyBarChart`: 3 ngày cho ra 3 nhóm cột. `<title>` của ngày `2027-01-10` (chat 2, live 1) là "10/01: Chat 2, Giọng nói 1". Toàn số 0 thì không có `NaN` trong `container.innerHTML`.
  - `DashboardPage`:
    - `shows KPI cards`: hiện "Tổng hội thoại", "Tỉ lệ chuyển cán bộ" là "25%", "Tỉ lệ 👎" là "—" khi `null`, và "Phút Live hôm nay" là "1.5 / 300";
    - `shows topics and unanswered`: bảng chủ đề hiện "Điểm chuẩn" và 3; danh sách câu chưa trả lời được có link tới `/hoi-thoai/<conversationId>`;
    - `changes range`: chọn khoảng ngày → request có `tu`, `den`;
    - `no NaN on empty data`: dữ liệu toàn 0 hoặc `null` thì trang không chứa chuỗi "NaN".
- [ ] **Step 2: Chạy test và xác nhận thất bại.**
- [ ] **Step 3: Cài đặt.**
  - Thẻ số liệu dùng antd `Statistic`.
  - Bảng dùng antd `Table` với `pagination={false}`.
  - Màu cột lấy từ token antd (`theme.useToken()`: `colorPrimary` cho Chat, `colorWarning` cho Giọng nói), để biểu đồ hợp với theme.
- [ ] **Step 4: Chạy test admin, typecheck và build, xác nhận đạt.**
- [ ] **Step 5: Commit** `feat(admin): dashboard thống kê`

---

### Task 8: Showcase — khung app, trang tuyển sinh mô phỏng, nhúng widget

**Files:**
- Create: `frontend/apps/showcase/{package.json,tsconfig.json,vite.config.ts,vitest.setup.ts,index.html}`
- Create: `frontend/apps/showcase/src/{main.tsx,App.tsx,styles.css,config.ts,api.ts}`
- Create: `frontend/apps/showcase/src/layout/{SiteLayout.tsx,WidgetEmbed.tsx}`
- Create: `frontend/apps/showcase/src/pages/{HomePage.tsx,NganhListPage.tsx,NganhDetailPage.tsx}`
- Create: `frontend/apps/showcase/scripts/copy-assets.mjs`
- Test: `frontend/apps/showcase/src/pages/*.test.tsx`, `src/layout/SiteLayout.test.tsx`

**Interfaces:**
- Consumes:
  - `GET {API}/api/public/nganh` → `NganhView[]`, dạng `{ maNganh, ten, donVi, moTaNgan, conTuyen }`;
  - `GET {API}/api/public/nganh/{ma}` → `NganhDetailView`, dạng `{ nganh, nam, toHop[], diemChuan[], chiTieu[], hocPhi[] }`. Trường giống các record trong `IKnowledgeQuery.cs`, ở dạng camelCase. Trả 404 khi không có ngành hoặc chưa xuất bản.
- Produces:
  - `config.apiBase = (import.meta.env.VITE_API_BASE ?? "http://localhost:5110").replace(/\/$/, "")`.
  - `fetchNganhList(): Promise<NganhView[]>` và `fetchNganh(ma): Promise<NganhDetailView | null>` (404 thì trả `null`). Lỗi khác ném `Error`.
  - Route:
    - `/`: trang chủ, có link "Xem danh sách ngành";
    - `/nganh`: danh sách, có ô "Tìm ngành" lọc phía client theo tên hoặc mã, không phân biệt dấu (`normalize("NFD")`, bỏ dấu, chữ thường);
    - `/nganh/:ma`: chi tiết, gồm các bảng điểm chuẩn, chỉ tiêu, học phí, tổ hợp, và link nguồn `nguonUrl`;
    - `/gioi-thieu` và `/ket-qua`: tạo ở Task 9. Task này chỉ thêm link trên menu, và route `*` hiện "Không tìm thấy trang".
  - `SiteLayout`: header có menu, cùng chân trang với câu cố định trong Global Constraints.
  - `WidgetEmbed`: tạo `<script src="/advisor-widget.js" data-api={config.apiBase} defer>` đúng một lần, kể cả khi component bị mount lại.
  - `copy-assets.mjs`:
    - chép `../../packages/widget/dist/advisor-widget.js` vào `public/advisor-widget.js`; nếu file nguồn chưa có thì in cảnh báo và tiếp tục;
    - chép `../../../eval/results/*.json` vào `public/results/`, rồi ghi `public/results/index.json` là mảng tên file đã sắp; thư mục nguồn chưa có thì ghi `[]`;
    - chạy trong script `predev` và `prebuild`;
    - thêm `public/advisor-widget.js` và `public/results/` vào `.gitignore` của app.
  - `package.json`:
    - tên `@tdmu/showcase`, script `dev` dùng `vite --port 5174`;
    - có `build`, `test`, `typecheck`, `e2e` giống admin;
    - phụ thuộc gồm `react`, `react-dom`, `react-router-dom` cùng phiên bản với admin, và **không có antd**;
    - **workspace build phải chạy widget trước showcase**: thêm `"@tdmu/widget": "workspace:*"` vào `devDependencies`, để `pnpm -r build` sắp đúng thứ tự.

- [ ] **Step 1: Viết test thất bại** (MSW chặn `http://localhost:5110/api/public/*`):
  - `SiteLayout`: render ra câu chân trang chính xác, và render 2 lần chỉ có **1** thẻ `script[src="/advisor-widget.js"]` với `data-api="http://localhost:5110"`.
  - `NganhListPage`:
    - `lists majors and filters without accents`: hai ngành "Công nghệ thông tin" (7480201) và "Kế toán" → gõ "cong nghe" chỉ còn ngành thứ nhất; gõ "7340" chỉ còn "Kế toán" (mã 7340301). Link trỏ tới `/nganh/7480201`;
    - `marks closed majors`: `conTuyen=false` thì hiện nhãn "Tạm dừng tuyển";
    - `empty state`: `[]` thì hiện "Chưa có dữ liệu ngành";
    - `network error with retry`: lần đầu trả 500 thì hiện "Không tải được dữ liệu"; bấm "Thử lại" thì lần thứ hai thành công và danh sách hiện ra.
  - `NganhDetailPage`:
    - `renders detail tables`: điểm chuẩn hiện "24.5 / 30" cùng tên phương thức; học phí hiện số định dạng `vi-VN` kèm đơn vị; link nguồn có `href` bằng `nguonUrl` và `rel="noopener noreferrer"`;
    - `not found`: 404 thì hiện "Không tìm thấy ngành" và link quay lại danh sách.
- [ ] **Step 2: Chạy test và xác nhận thất bại.** `pnpm -C frontend install && pnpm -C frontend/apps/showcase test`
- [ ] **Step 3: Cài đặt** app, CSS và script chép tài nguyên.
  - Ưu tiên giao diện di động: ở chiều rộng ≤ 640px, bảng phải cuộn ngang được.
  - `index.html` để `lang="vi"`, có `<title>Tuyển sinh TDMU — Bản demo</title>`.
- [ ] **Step 4: Chạy test, typecheck và build, xác nhận đạt.**
  - `pnpm -C frontend/apps/showcase test && pnpm -C frontend typecheck && pnpm -C frontend build`;
  - sau build, `frontend/apps/showcase/dist/advisor-widget.js` phải tồn tại.
- [ ] **Step 5: Commit** `feat(showcase): app showcase với trang tuyển sinh mô phỏng và widget`

---

### Task 9: Showcase — trang giới thiệu đề tài và trang kết quả đánh giá

**Files:**
- Create: `frontend/apps/showcase/src/content.ts`
- Create: `frontend/apps/showcase/src/pages/{AboutPage.tsx,ResultsPage.tsx}`
- Create: `frontend/apps/showcase/src/results.ts`
- Create: `frontend/apps/showcase/src/components/ArchitectureDiagram.tsx`
- Test: `frontend/apps/showcase/src/pages/AboutPage.test.tsx`, `ResultsPage.test.tsx`, `src/results.test.ts`

**Interfaces:**
- Consumes: định dạng JSON kết quả và các mục tiêu trong Global Constraints; `public/results/index.json` do Task 8 sinh ra.
- Produces:
  - `content.ts`:
    - export `ABOUT = { mucTieu: string[], congNghe: { ten, vaiTro }[], nhom: { ten, vaiTro }[], gvhd: string }`;
    - tên người là placeholder `"(cập nhật)"`, có comment ghi rõ chỗ cần cập nhật;
    - mục tiêu và công nghệ lấy từ spec mục 1.1 và 2.
  - `ArchitectureDiagram`: SVG tĩnh, có `role="img"`, `aria-label="Sơ đồ kiến trúc"`. Gồm các khối Widget/Showcase, Admin, API .NET 8 (KnowledgeBase · Agent · Live · Conversations), PostgreSQL + pgvector, Gemini Flash, Gemini Live, nối với nhau bằng mũi tên theo spec mục 3.
  - `results.ts`:
    - `parseResult(json: unknown) -> EvalResult | null`;
    - `loadResults(fetchFn = fetch) -> Promise<EvalResult[]>`: đọc `/results/index.json` rồi đọc từng file, bỏ file lỗi hoặc file không hợp lệ, sắp theo `ngay` giảm dần;
    - `METRICS`: mảng `{ key, label, target, dat: (v) => boolean, format }` cho 8 chỉ số, theo đúng thứ tự trong Global Constraints.
  - `ResultsPage`:
    - một bảng so sánh, mỗi cột là một cấu hình, mỗi dòng là một chỉ số; ô nào đạt mục tiêu có nhãn "Đạt";
    - một biểu đồ cột SVG cho `latencyP50Ms` và `latencyP95Ms` theo cấu hình, có vạch mục tiêu 2000 và 3500 ms;
    - không có kết quả thì hiện "Chưa có kết quả đánh giá. Kết quả sẽ được cập nhật sau đợt thực nghiệm."

- [ ] **Step 1: Viết test thất bại**
  - `results.test.ts`:
    - `parseResult` nhận object hợp lệ, trả `null` khi thiếu `ngay`, `cauHinh` hoặc `chiSo`, và trả `null` khi đầu vào không phải object;
    - `loadResults` bỏ qua một file trả 404 và một file JSON hỏng, rồi sắp lại kết quả;
    - `METRICS`: `tyLeDung` 0.86 đạt, 0.84 không đạt; `soCauSaiSoLieu` 0 đạt, 1 không đạt; `wer` 0.149 đạt, 0.15 không đạt; `latencyP95Ms` 3499 đạt; `sus` 70 đạt;
    - chỉ số không có trong `chiSo` thì hiện "—" và không có nhãn "Đạt".
  - `AboutPage`: hiện tiêu đề đề tài, các mục tiêu, sơ đồ có `aria-label="Sơ đồ kiến trúc"`, và bảng công nghệ có "Gemini Live".
  - `ResultsPage`: MSW trả `index.json` gồm hai file, với `cauHinh` là "hybrid-rag-tool" và "dense-only" → bảng có hai cột, ô `tyLeDung = 0.9` hiện "90%" kèm "Đạt". `index.json` là `[]` thì hiện câu "Chưa có kết quả đánh giá…".
- [ ] **Step 2: Chạy test và xác nhận thất bại.**
- [ ] **Step 3: Cài đặt** và thêm route `/gioi-thieu`, `/ket-qua` vào `App.tsx`.
- [ ] **Step 4: Chạy test, typecheck và build của showcase, xác nhận đạt.**
- [ ] **Step 5: Commit** `feat(showcase): trang giới thiệu đề tài và kết quả đánh giá`

---

### Task 10: E2E, CI, tài liệu

**Files:**
- Create: `frontend/apps/showcase/playwright.config.ts`, `frontend/apps/showcase/e2e/showcase.spec.ts`, `frontend/apps/showcase/README.md`
- Modify: `.github/workflows/ci.yml`
- Modify: `frontend/README.md`, `backend/README.md` (API admin mới, cấu hình `Conversations:*`)
- Modify: `docs/superpowers/plans/README.md` (dòng 5 trỏ tới file kế hoạch này, trạng thái "Hoàn thành (<ngày>)")
- Modify: `docs/superpowers/plans/p3-followups.md` (đánh dấu mục "job dọn dữ liệu" đã xong ở Kế hoạch 5)

**Interfaces:**
- Consumes: bản build showcase (`vite preview --port 4174`). E2E chặn mọi request `**/api/public/**` bằng `page.route` và trả fixture, nên không cần backend.

- [ ] **Step 1: Viết e2e** `showcase.spec.ts`:
  - `browse majors and open widget`:
    - mở `/`, bấm "Xem danh sách ngành", gõ "cong nghe", bấm vào ngành, rồi thấy bảng điểm chuẩn;
    - chân trang có đúng câu cố định;
    - nút nổi của widget hiện ra và mở được panel. Widget nằm trong shadow root của `#tdmu-advisor-root`; locator của Playwright xuyên được shadow DOM mở, nên dùng `page.locator("#tdmu-advisor-root").getByRole("button", ...)`.
  - `results page empty state`: với `index.json` rỗng thì hiện câu "Chưa có kết quả đánh giá…".
  - `mobile viewport`: ở `devices["iPhone 13"]`, trang chi tiết không có cuộn ngang ở cấp trang (`document.documentElement.scrollWidth <= innerWidth`).
- [ ] **Step 2: Chạy e2e và xác nhận đạt.** `pnpm -C frontend/apps/showcase build && pnpm -C frontend/apps/showcase e2e` → 3 passed.
- [ ] **Step 3: Cập nhật CI.**
  - Thêm các bước `playwright install chromium` và `pnpm -C frontend/apps/showcase e2e` vào job e2e, kèm upload `test-results` khi thất bại.
  - Đổi điều kiện các bước e2e của widget và showcase thành `if: ${{ !cancelled() }}`, để lỗi e2e của admin không che kết quả của chúng (mục CI trong `p4-followups.md`).
  - Bước unit test của frontend hiện đã chạy `pnpm -r test`, nên tự gồm showcase.
- [ ] **Step 4: Cập nhật tài liệu.**
  - `frontend/apps/showcase/README.md`:
    - cách chạy dev ở cổng 5174, biến `VITE_API_BASE`;
    - widget được chép từ `packages/widget/dist`, phải build widget trước khi chạy `dev`;
    - cách thêm kết quả vào `eval/results/` theo đúng định dạng JSON;
    - cách sửa `content.ts`.
  - `backend/README.md`: liệt kê các API admin mới và ba khóa `Conversations:*`.
- [ ] **Step 5: Chạy toàn bộ kiểm tra**, mọi thứ phải đạt:
  - `dotnet test backend/Tdmu.Advisor.sln --filter "Category!=GeminiLive"`;
  - `pnpm -C frontend typecheck && pnpm -C frontend test && pnpm -C frontend build`;
  - e2e của admin, widget và showcase.
- [ ] **Step 6: Commit** `test(showcase): e2e, CI và tài liệu kế hoạch 5`
