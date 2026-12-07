# Việc tồn đọng sau Kế hoạch 4 (Live gateway `/ws/live` + widget nhúng)

Tổng hợp từ review từng task, review toàn nhánh và re-review đợt sửa cuối. Việc tồn từ các kế hoạch trước xem `p1-followups.md` … `p3-followups.md`. Việc tồn của Kế hoạch 5 xem `p5-followups.md`.

## Cổng phát hành (bắt buộc trước khi bật tab Nói trên production)
- **Chạy smoke test Gemini Live thật trên máy có mạng thường** (sandbox không cho WebSocket đi ra ngoài):
  `GEMINI_API_KEY=... dotnet test backend/Tdmu.Advisor.sln --filter "FullyQualifiedName~GeminiLiveSmokeTests"`.
  Cần xác nhận: ánh xạ `ToEvents`, thứ tự `interrupted`/`turnComplete`, đọc thời lượng GoAway, `parametersJsonSchema` được chấp nhận, transcript vào/ra xen kẽ, thời hạn token kết nối.
- **Kiểm tra thủ công trên iOS Safari** theo danh sách trong `frontend/packages/widget/README.md` (quyền micro, phát âm thanh sau khi bấm, công tắc im lặng, chuyển tab thì dừng phiên).
- Tên model `gemini-3.8-live` / `gemini-3.1-flash-live-preview` đã được kiểm qua `GET /v1beta/models` ở Task 1.

## Backend Live
- **GoAway reset bộ đếm nối lại** (`LiveSessionRunner.cs`): phiên chỉ gửi GoAway (hoặc chỉ resumption handle) vẫn tính là "đã có sự kiện", nên về lý thuyết có thể lặp nối lại mỗi 250 ms. Nên loại `LiveGoAway`/handle khỏi điều kiện reset.
- **Interrupted mà không có `turnComplete` sau đó** sẽ gộp phần dở vào lượt sau. Xác minh bằng smoke test; nếu đúng thì lưu lượt bị ngắt ở `transcript_in` đầu tiên sau `interrupted`.
- Thời điểm im lặng không được cập nhật khi đang bị chặn ở `SendAudioAsync` sang Gemini (>15 s backpressure sẽ bị coi là im lặng).
- Phản hồi tool bị mất khi rớt kết nối Gemini giữa lượt (không gửi lại); GoAway bỏ các sự kiện đang đệm; giới hạn 10 phút không được quan sát trong lúc đang nối lại; trường hợp xấu ~30 s trước `ready` khi client gửi handle; handle lúc start chưa được coi là handle mới nhất.
- Lưu lượt thất bại thì bỏ qua `turn_end`; lượt chỉ có input không có `turn_end`; cờ `AwaitingToolAnswer` có thể bị kẹt.
- `HasMinutesLeftAsync` + `StartAsync` không nguyên tử (bị chặn bởi gate).
- Rate limit `/ws/live` 10/phút/IP có thể chặt khi cả trường dùng chung NAT; lượt nối lại cũng tốn permit.
- Test: các test nối lại có thể chạm watchdog im lặng khi CI quá tải (đặt `ClientIdleSeconds = 0` trong các test đó); vài test chờ thật 100–200 ms; helper WebSocket test bị lặp giữa `LiveEndpointTests` và `LiveSessionRunnerTests`; `AbortAndDrainAsync` chỉ chờ gate (log nhiễu); chưa test timeout start, 429 của Live, đường rớt audio, clamp latency âm.
- Nhỏ: `!` thừa trong `GenAiLiveClient.cs`; mặc định `LiveOptions` lặp giữa class và appsettings; tên đầy đủ trong `AdvisorDbContext`; `LiveEndpoints.SessionConfig` tĩnh.

## API công khai / CORS
- So sánh origin CORS phân biệt hoa thường còn kiểm tra WS thì không (thực tế trình duyệt gửi chữ thường).
- Tạo ticket: kiểm tra hội thoại tồn tại rồi mới insert (race nhỏ).

## Widget
- **Transcript tab Nói mất khi đổi tab**, và không hiện sang tab Chat sau khi fallback (lịch sử chat thì đã được giữ).
- Bong bóng transcript gộp theo "bong bóng cuối cùng cùng vai trò": `transcript_in` đến muộn sau `transcript_out` sẽ tách lượt; `messageId` chỉ gắn vào mảnh cuối. Nên theo dõi chỉ số bong bóng của lượt hiện tại tới `turn_end`. Không có 👍/👎 khi lượt không có `transcript_out`.
- `LiveConnection`: `start()` trong lúc chờ backoff có thể mở thêm socket; server từ chối Origin (HTTP 403 → 1006) vẫn bị thử lại 3 lần (~7 s) rồi mới báo "sự cố"; không có timeout cho socket kẹt ở CONNECTING; `apiBase` tương đối tạo URL ws sai; trường sự kiện chưa được kiểm kiểu; gửi `stop` sau sự kiện kết thúc từ server.
- Chat: form ticket che nút "Dừng" khi đang stream và mất dữ liệu khi đổi tab; câu trả lời bị cắt (không có `done`) không được đánh dấu; thiếu `res.body` hiện "Đã dừng."; có thể gọi `onMessagesChange` cũ sau unmount; `aria-live` trên cả danh sách đọc lại mỗi delta, thông báo fallback lồng trong vùng live; thông báo fallback tồn tại tới khi chọn tab Nói.
- Âm thanh: worklet tải từ `blob:` cần CSP trang chủ cho phép (đã ghi trong README); `MicError` không giữ `cause`; một `try` cho 3 lần `disconnect`; `Downsampler` dùng `number[]`; player không có độ trễ đệm khi thiếu dữ liệu.
- A11y/giao diện: `aria-controls` trỏ tới panel đã unmount, chưa có phím mũi tên cho tab; `100%` thay vì `dvh` trên di động.
- `VoiceView` import helper dùng chung từ `ChatView` (nên tách module trung lập).
- Test: nhiều mục nhỏ (tên test, sleep 30 ms, khôi phục stub `URL.createObjectURL`, test thử lại sau khi nạp worklet lỗi, test fallback/error trước `ready`, e2e chưa khẳng định âm thanh được phát, chỉ kiểm kích thước khung tới khung thứ 5).

## CI
- ~~Bước e2e/size của widget chạy sau e2e admin với `if: success()`: admin lỗi sẽ che kết quả widget (dùng `if: ${{ !cancelled() }}` hoặc tách job)~~ Đã xong ở Kế hoạch 5: các bước e2e/size của widget và showcase dùng `if: ${{ !cancelled() }}`. Còn lại: bước `size` build lại widget lần nữa (build thừa).
