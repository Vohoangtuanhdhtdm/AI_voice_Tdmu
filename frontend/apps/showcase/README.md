# Showcase

Trang demo công khai của đề tài: danh sách ngành và chi tiết (điểm chuẩn, chỉ tiêu, học phí, tổ hợp), giới thiệu đề tài, kết quả đánh giá, và widget tư vấn nhúng. Mọi trang có chân trang "Bản demo đề tài NCKH sinh viên, không phải website chính thức".

## Chạy để phát triển

```bash
pnpm -C frontend/packages/widget build   # bắt buộc trước lần đầu: showcase chép widget từ packages/widget/dist
pnpm -C frontend/apps/showcase dev       # http://localhost:5174
```

- `predev` / `prebuild` chạy `scripts/copy-assets.mjs`: chép `packages/widget/dist/advisor-widget.js` và `eval/results/*.json` vào `public/` (không commit). Chưa build widget thì script chỉ cảnh báo và trang không có nút trợ lý.
- Biến build `VITE_API_BASE` là địa chỉ backend, mặc định `http://localhost:5110`; cũng được truyền cho widget qua `data-api`. Không để dấu `/` ở cuối. **Bản build production bắt buộc đặt `VITE_API_BASE`** (ví dụ `VITE_API_BASE=https://api.example.vn pnpm -C frontend/apps/showcase build`): giá trị mặc định `http://localhost:5110` chỉ dành cho dev, nếu quên thì trang đã triển khai sẽ gọi về localhost của người xem. Backend phải cho phép origin của showcase trong `Cors:AllowedOrigins` (Development đã có `http://localhost:5174`).
- Chỉ dùng API công khai `/api/public/nganh` và `/api/public/nganh/{ma}`.

## Kiểm tra

```bash
pnpm -C frontend/apps/showcase test   # Vitest
pnpm -C frontend/apps/showcase build  # typecheck + build ra dist/
pnpm -C frontend/apps/showcase e2e    # Playwright, build rồi chạy vite preview ở cổng 4174; giả mọi /api/public/**
```

## Thêm kết quả đánh giá

Đặt mỗi lần đánh giá thành một file `eval/results/<yyyy-MM-dd>_<cauHinh>.json`, rồi build lại showcase (hoặc chạy lại `dev`) để chép vào `public/results/` và cập nhật `index.json`:

```json
{
  "ngay": "2026-12-07",
  "cauHinh": "chat-flash",
  "moTa": "Tùy chọn: mô tả ngắn cấu hình",
  "chiSo": {
    "tyLeDung": 0.88,
    "tyLeGoiToolDung": 0.96,
    "soCauSaiSoLieu": 0,
    "tyLeTuChoiDung": 0.92,
    "wer": 0.12,
    "latencyP50Ms": 1800,
    "latencyP95Ms": 3200,
    "sus": 74
  }
}
```

Mọi khóa trong `chiSo` đều tùy chọn (thiếu thì hiện "—"); tỉ lệ là số trong khoảng 0–1. File thiếu `ngay`, `cauHinh` hoặc `chiSo` bị bỏ qua. Mục tiêu hiển thị: đúng ≥ 0,85; gọi tool đúng ≥ 0,95; sai số liệu = 0; từ chối đúng ≥ 0,90; WER < 0,15; p50 < 2000 ms; p95 < 3500 ms; SUS ≥ 70.

## Sửa nội dung trang Giới thiệu

Sửa `src/content.ts` (mục tiêu, công nghệ, nhóm, giảng viên hướng dẫn). Các giá trị "(cập nhật)" là placeholder: điền tên thật trước khi trình bày.
