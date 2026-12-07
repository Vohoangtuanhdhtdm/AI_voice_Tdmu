# Việc tồn đọng sau Kế hoạch 5 (Hội thoại, dashboard admin, showcase)

Tổng hợp từ review từng task và review toàn nhánh. Việc tồn từ các kế hoạch trước xem `p1-followups.md` … `p4-followups.md`.

## Cổng phát hành còn mở từ Kế hoạch 4
- **Smoke test Gemini Live thật** trên máy có mạng thường: `GEMINI_API_KEY=... dotnet test backend/Tdmu.Advisor.sln --filter "FullyQualifiedName~GeminiLiveSmokeTests"` (chi tiết xem `p4-followups.md`).
- **Kiểm tra thủ công trên iOS Safari** theo `frontend/packages/widget/README.md`.

## Việc nên làm sớm
- **Tool `chuyen_tiep_can_bo` trong Hỏi thử (draft scope) vẫn tạo ticket thật.** Hiện chỉ ẩn ticket khỏi danh sách admin (hội thoại `LaHoiThu`); cần sửa ở tầng tool: trong draft scope không ghi ticket, chỉ trả kết quả giả lập.
- **Retention tính theo ngày bắt đầu hội thoại (`BatDau`)** chứ không theo tin nhắn cuối (M6): hội thoại dài hoặc còn hoạt động vẫn có thể bị xóa khi quá hạn. Cân nhắc dùng thời điểm hoạt động cuối.

## Backend (đợt Hội thoại / thống kê / retention)
- Danh sách hội thoại: `khongTimThay` nạp danh sách id vào bộ nhớ (ổn ở quy mô demo); vị từ `danhGia` bị lặp.
- Test còn thiếu: trang quá lớn bị lặp, test đơn vị cho `Paging`, `TicketStatuses.All` là mảng thay đổi được, PATCH 400 chưa assert DB không đổi, giới hạn 10/20 của chủ đề và câu chưa trả lời, `tool_calls` không phải mảng, câu chưa trả lời không có tin user, `kenh` khác chat/live được tính tổng nhưng không có cột ngày.
- Thống kê: bộ lọc `NOT la_hoi_thu` và khoảng ngày lặp trong nhiều truy vấn thô; `StatsAsync` lặp khối TryParse/400 của endpoint khác; biến `notFound` cục bộ thừa.
- Retention: chưa test không quét lần hai và đường lỗi; test helper lặp; sàn 1 giờ của chu kỳ quét chưa được ghi tài liệu; `CountingClock` đếm trước khi gọi `CreateTimer` (biên 500 ms); chu kỳ 24 giờ chưa được ghim bằng test (Advance 23h rồi 1h).
- Report fix cuối cần có kết quả chạy toàn bộ test (controller xác minh).

## Admin (frontend/apps/admin)
- Danh sách hội thoại chỉ mở bằng chuột (chưa mở được bằng bàn phím); `aria-label` đặt trên `span` trần; chữ 404 lấy từ `title` của server thay vì cố định; biểu thức lỗi `title` lặp.
- Phân trang chưa dùng `keepPreviousData` nên nhấp nháy; `String(v)` trên latency dạng object; quy tắc menu `startsWith` viết inline.
- Test còn thiếu: tham số `tu`/`den`, tool lạ (fallback), nhãn `coLoi`, `userAgent` null; trường prefill chưa assert `khongCoField`; reset sau reload; invalidate cache; `trangThai` đang là `string` với ép kiểu, `statusOptions` kiểu lỏng, thiếu guard mảng.
- Dashboard: thẻ hiện 0/— dưới Alert lỗi (dễ gây hiểu nhầm), chưa có nút thử lại và test lỗi; tick lẻ ở giữa; nhãn ngày cuối không đảm bảo hiển thị; test AdminLayout stub `thong-ke` trả 500.
- Ký tự tổ hợp (combining) viết trực tiếp trong regex; key theo chỉ số; test bộ lọc chưa assert `href`; đổi `data-api` của `WidgetEmbed` chưa có test; route NotFound nằm trong `App.tsx`; `fnRef` bị ghi trong lúc render; spy chưa khôi phục trong `finally`; key cột theo `header`; key `toHop` theo chỉ số.

## Showcase (frontend/apps/showcase)
- `defaultFetch` (đổi URL tương đối sang tuyệt đối) chưa có test; `moTa` chỉ hiện ở tooltip; trục độ trễ dừng ở 4000 ms; biểu đồ rỗng khi không có số liệu độ trễ; nhãn có thể chồng nhau; sơ đồ kiến trúc bỏ Embedding/Ingestion; có một dòng cứng trong `AboutPage`; chưa kiểm tra viewBox bị cắt nhãn.
- e2e và CI: assert chữ chân trang quá chặt; cổng 5174 dùng chung giữa widget-e2e và showcase dev khi chạy local; CI build widget hai lần; descriptor iPhone 13 mang `defaultBrowserType` của webkit; README chưa nói rõ trường hợp thiếu `dist` của widget.
