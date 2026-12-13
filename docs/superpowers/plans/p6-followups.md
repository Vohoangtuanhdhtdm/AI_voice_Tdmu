# Việc để sau – Kế hoạch 6 (bộ đánh giá `eval/`)

Các điểm nhỏ được review ghi nhận nhưng chưa sửa; không chặn việc dùng bộ đánh giá.

## Runner (`run_text.py`, `run_voice.py`, `runlog.py`)
- Lỗi lệch cấu hình khi chạy tiếp (`cau_hinh`, `base_url`, cấu hình máy chủ) kết thúc bằng traceback (thông điệp tiếng Việt ở cuối) thay vì thoát mã 2 gọn gàng.
- `base_url` so sánh chính xác: thêm/bớt dấu `/` cuối cũng bị từ chối.
- Nếu lần chạy đầu không lấy được cấu hình máy chủ (`null`) thì lần chạy tiếp không phát hiện được máy chủ đổi cấu hình.
- Dòng cuối bị cắt giữa ký tự UTF-8 nhiều byte làm `read_run` lỗi; file chỉ có dòng `_meta` bị cắt thì báo lỗi thay vì bắt đầu lại.
- `--limit 0` được hiểu là không giới hạn; phản hồi đăng nhập thiếu `accessToken` gây `KeyError`.
- Khung JSON hợp lệ nhưng không phải object từ `/ws/live` gây `AttributeError`; khung âm thanh đến trước khi gửi xong giọng nói bị bỏ qua khi đo độ trễ.
- Không tự dừng khi liên tiếp nhận `het_ngan_sach`; WAV có header hợp lệ nhưng thiếu dữ liệu không bị đánh dấu lỗi.
- Thiếu test: 429 rồi thành công; server đóng kết nối không có `turn_end`; chạy tiếp voice trên file bị cắt.

## Chấm điểm (`judge.py`, `score.py`)
- `nhap-tay` với CSV xuất từ trước bản sửa (có id câu lỗi) vẫn đếm id đó trong "Đã gộp" và độ đồng thuận in ra (điểm `dongThuan` ghi vào kết quả không bị ảnh hưởng).
- Thiếu file run → traceback thô; dòng CSV chỉ điền `sai_so_lieu`/`tu_choi` mà bỏ trống `dung` bị bỏ qua không cảnh báo.
- `score.py`: `KeyError` khi file thiếu khóa → traceback; `except ValueError` quanh `jiwer` hơi rộng; chưa có test cho lần chạy voice toàn lỗi và cho `_check_grades` ở chế độ voice.

## Khác
- `RetrievalMode` so sánh không phân biệt hoa thường ở `KnowledgeSearch` nhưng validator thì có (validator chặn từ lúc khởi động nên hành vi vẫn nhất quán).
- Vài assert test còn lỏng (`"on"` trong báo cáo độ phủ, `len >= 5`, test options nhiều assert).
- "RAG thuần" (`EnabledTools = tim_kiem_tri_thuc, chuyen_tiep_can_bo`) vẫn là RAG dạng agent: mô hình tự quyết định có gọi tìm kiếm hay không. Ghi rõ điều này khi viết Chương 3.
