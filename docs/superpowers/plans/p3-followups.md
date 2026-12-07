# Việc tồn đọng sau Kế hoạch 3 (Ingestion + RAG + Agent + kênh chat)

Danh sách này tổng hợp từ review cuối và lượt re-review đợt sửa của Kế hoạch 3. Việc tồn từ các kế hoạch trước xem `p1-followups.md`, `p2-followups.md`.

> Ghi chú: ledger SDD của Kế hoạch 3 (ghi các mục Minor của review từng task) nằm ngoài repo và đã mất khi container phiên làm việc được thay mới. Các mục dưới đây là những gì còn ghi nhận được; nên rà lại khi bắt đầu Kế hoạch 4.

## Độ bền khi gọi Gemini (từ re-review đợt sửa)
- **Độ trễ xấu nhất ~120 giây** (`Features/Agent/Chat/ChatOrchestrator.cs`, `Infrastructure/Gemini/GeminiRestClient.cs`): chuỗi 503 nhanh → thử lại cùng model bị timeout 60 s → model dự phòng lại timeout 60 s. Đã có giới hạn số lần thử, nhưng vượt mục tiêu ~90 s. Cách sửa: thêm deadline cho cả lượt (turn-level), hoặc bỏ qua dự phòng nếu đã có một lần timeout.
- **Đổi model giữa lượt sau các vòng tool**: model dự phòng nhận lại các part của model chính, kể cả `thoughtSignature`. Gemini có thể trả 400 với chữ ký của model khác. Hiện 400 không thuộc loại tạm thời nên chỉ rơi về BusyText (không tệ hơn trước), nhưng đường này chưa được test live. Cách sửa: khi đổi model, bỏ `thoughtSignature` khỏi lịch sử hoặc thử live để xác nhận.
- **Giới hạn 3 ticket** (`Features/Agent/Tools/ChuyenTiepCanBoTool.cs`) kiểm tra bằng đếm trước khi insert; nếu sau này tool chạy song song trong cùng một vòng có thể vượt 1. Hiện tool chạy tuần tự nên chưa ảnh hưởng.
- **Embedding FAQ không có thử lại**: worker sẽ bù ở lần quét sau, chấp nhận được; có thể thêm `GeminiRetry` cho đồng bộ với ingestion.

## Để dành cho kế hoạch sau (ngoài phạm vi Kế hoạch 3, đã chốt khi review)
- **Kênh giọng nói (Live)**: `/ws/live`, widget — Kế hoạch 4.
- ~~**Job dọn dữ liệu theo thời hạn lưu giữ** (hội thoại, tin nhắn, file tải lên) — Kế hoạch 5.~~ Đã xong ở Kế hoạch 5 (07/12/2026): worker xóa hội thoại quá hạn `Conversations:RetentionMonths`, ticket được giữ lại. File tải lên là tài liệu tri thức nên không nằm trong phạm vi dọn.
- **Rate limit theo hội thoại** cho `/api/chat` (hiện chỉ có rate limit chung theo IP).
- **CORS và ForwardedHeaders** khi nhúng widget lên website trường và chạy sau reverse proxy (xem thêm `p1-followups.md`).
- **Reranker** sau bước RRF, nếu bộ đánh giá ở Kế hoạch 6 cho thấy cần.
- **Che họ tên (`ho_ten`)** trong nội dung hội thoại; hiện chỉ che SĐT và email.
