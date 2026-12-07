# Dữ liệu audio đánh giá

File audio giọng người thật **không được commit** (xem `eval/.gitignore`): chỉ `manifest.jsonl` và file này nằm trong git. Lưu audio ở nơi nhóm quản lý (ổ chung có phân quyền) và chép vào thư mục này khi chạy đánh giá.

## Định dạng file

WAV PCM 16-bit, mono, 16 kHz. Chuyển từ định dạng khác:

```bash
ffmpeg -i in.m4a -ac 1 -ar 16000 -sample_fmt s16 out.wav
```

## manifest.jsonl

Mỗi dòng một mẫu:

```json
{"id":"a001","file":"a001.wav","transcript":"điểm chuẩn ngành công nghệ thông tin năm hai nghìn không trăm hai mươi lăm","nguoi_noi":"S01","mien":"nam","tap_am":"yen_tinh","question_id":"q001"}
```

- `file`: tên file trong thư mục `audio/`.
- `transcript`: lời nói thực tế, do người nghe lại gõ, không được trống hay chỉ có dấu câu.
- `mien`: `bac`, `trung` hoặc `nam` (giọng người nói).
- `tap_am`: `yen_tinh` (phòng yên) hoặc `on` (có tạp âm).
- `question_id`: mã câu trong `questions.jsonl`, hoặc `null` nếu mẫu đọc tự do.

Mục tiêu: tối thiểu 200 mẫu, 20 người nói, đủ ba miền, có cả `yen_tinh` và `on`. Chạy `python validate.py --strict` để xem còn thiếu bao nhiêu.

## Mã người nói

Đặt `S01`, `S02`, ... theo thứ tự thu. Chỉ dùng mã ẩn danh, không ghi họ tên vào manifest, tên file hay nơi nào trong repo. Bảng đối chiếu mã với người (nếu cần) do nhóm giữ riêng, ngoài repo.

## Phiếu đồng ý thu âm

Mỗi người nói phải ký phiếu đồng ý thu âm trước khi thu: nêu mục đích (đánh giá nhận dạng giọng nói của trợ lý tuyển sinh), nơi lưu, ai được truy cập và quyền yêu cầu xóa. Không thu hay đưa vào bộ dữ liệu giọng của người chưa có phiếu. Phiếu lưu cùng nơi lưu audio, không đưa vào repo.
