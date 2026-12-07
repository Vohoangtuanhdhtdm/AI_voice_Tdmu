# eval: bộ đánh giá trợ lý tuyển sinh TDMU

Bản đầu: cài đặt và định dạng dữ liệu. Các phần chạy đánh giá sẽ được bổ sung ở các task sau.

**Không chạy eval vào máy chủ production**: eval tạo hội thoại và ticket thật (`chuyen_tiep_can_bo`) và tiêu ngân sách phút Live.

## Cài đặt

```bash
cd eval
python3 -m venv .venv
.venv/bin/pip install -r requirements-dev.txt
.venv/bin/pytest
```

Khóa API (nếu cần) để trong `eval/.env`, không commit.

## Định dạng dữ liệu

### questions.jsonl

Mỗi dòng một câu:

```json
{"id":"q001","chu_de":"diem_chuan","loai":"so_lieu","cau_hoi":"...","dap_an":"...","so_lieu":["21,5"],"tool_mong_doi":["tra_diem_chuan"],"nguon":"...","hoi_quy":true}
```

- `loai`: `so_lieu`, `thong_tin`, `khau_ngu`, `khong_co_du_lieu`, `ngoai_pham_vi`, `chuyen_can_bo`.
- `khong_co_du_lieu` và `ngoai_pham_vi` là câu phải từ chối: `tool_mong_doi` phải rỗng.
- `tool_mong_doi`: tên tool của backend (`tra_lich_tuyen_sinh`, `chuyen_tiep_can_bo`, `tra_diem_chuan`, `tra_to_hop`, `tim_nganh`, `tra_hoc_phi`, `tim_kiem_tri_thuc`, `tra_chi_tieu`).
- `hoi_quy: true` đánh dấu bộ hồi quy (khoảng 50 câu, trong khoảng 40–60).
- File hiện có là **dữ liệu mẫu** (`nguon` ghi "DỮ LIỆU MẪU – thay bằng nguồn thật"), số liệu lấy từ dữ liệu mẫu của hệ thống, không phải số liệu tuyển sinh thật. Nhóm cần thay bằng câu hỏi và nguồn thật.

### audio/manifest.jsonl

Xem `audio/README.md`.

## Kiểm tra dữ liệu

```bash
.venv/bin/python validate.py            # lỗi định dạng thì exit 1; còn thiếu độ phủ chỉ in ra
.venv/bin/python validate.py --strict   # thiếu độ phủ hoặc thiếu file audio cũng exit 1
```

Ngưỡng độ phủ: ≥ 300 câu, ≥ 200 mẫu audio, ≥ 20 người nói, đủ ba miền, có cả `yen_tinh` và `on`, bộ hồi quy 40–60 câu.

## Chạy voice (`run_voice.py`)

```bash
.venv/bin/python run_voice.py --ws-url ws://localhost:5000/ws/live --cau-hinh live-3-8 [--limit 5] [--ids a001,a002] [--per-minute 8]
```

Phát từng file WAV (16-bit mono 16 kHz) qua `/ws/live` theo thời gian thực, ghi `transcript_in`/`transcript_out`, tool và độ trễ vào `runs/*_voice.jsonl`. Tiêu ngân sách phút Live: 200 mẫu mất khoảng 60–100 phút trên `DailyMinuteBudget` mặc định 300.
