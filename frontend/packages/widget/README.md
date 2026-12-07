# Widget trợ lý tuyển sinh (`advisor-widget.js`)

Widget nhúng vào website của Trường bằng một thẻ `<script>`. Viết bằng Preact, build thành một file IIFE và hiển thị trong Shadow DOM, nên CSS của trang chủ không ảnh hưởng tới widget và ngược lại. Widget có hai tab:

- **Chat**: gọi `POST /api/chat` (SSE).
- **Nói**: gọi `/ws/live` (WebSocket, âm thanh PCM16).

Widget không giữ API key. Nó chỉ gọi `/api/chat`, `/ws/live`, `/api/tickets` và `/api/messages/{id}/danh-gia`.

## Nhúng vào trang

```html
<script src="https://<máy-chủ>/advisor-widget.js" data-api="https://<api-backend>" defer></script>
```

- `data-api` là địa chỉ gốc của backend, không có `/` ở cuối. Widget tự đổi `https://` thành `wss://` khi mở `/ws/live`.
- Thiếu `data-api` thì widget không hiển thị và ghi `advisor-widget: thiếu data-api` vào console.
- Bản build tự gắn vào `document.body` khi script chạy. Mẫu đầy đủ: `public/demo.html`, được build ra `dist/demo.html`.

### Yêu cầu khi triển khai

- **HTTPS cho micro.** Trình duyệt chỉ cho dùng micro trên trang bảo mật (HTTPS, hoặc `localhost` khi phát triển). Trên trang HTTP, tab Nói báo "Trình duyệt không hỗ trợ ghi âm trên trang này (cần HTTPS)." và mời chuyển sang Chat. Backend cũng phải chạy HTTPS để widget mở được `wss://`.
- **CSP của trang nhúng phải cho `blob:`.** Widget nạp AudioWorklet thu âm từ một URL `blob:`. Nếu trang chủ có Content-Security-Policy, thêm `blob:` vào `script-src` và `worker-src`, ví dụ `script-src 'self' https://<máy-chủ> blob:; worker-src 'self' blob:`. Thiếu `blob:` thì trình duyệt chặn worklet, tab Nói báo nhầm "Trình duyệt không hỗ trợ ghi âm trên trang này (cần HTTPS)." dù trang đã chạy HTTPS. Nhớ thêm cả origin của backend vào `connect-src` (`https://<api-backend>` và `wss://<api-backend>`).
- **Thêm domain vào `Cors:AllowedOrigins`.** Thêm origin của trang nhúng widget vào cấu hình backend, ví dụ `Cors__AllowedOrigins__0=https://tuyensinh.tdmu.edu.vn`. Origin gồm scheme, tên miền và cổng, không có đường dẫn. Danh sách này dùng cho cả CORS của `/api/*` lẫn kiểm tra `Origin` của `/ws/live`. Origin không có trong danh sách thì bị từ chối: `/ws/live` trả HTTP 403 trước khi bắt tay WebSocket (không có mã đóng 1008). Trình duyệt chỉ thấy kết nối đóng với mã 1006; widget thử lại 3 lần rồi báo "Kênh giọng nói đang gặp sự cố. Mời bạn tiếp tục bằng Chat." Mặc định danh sách rỗng; môi trường Development cho `http://localhost:5173` và `http://localhost:5174`. Xem thêm [`backend/README.md`](../../../backend/README.md).

## Phát triển

```bash
pnpm -C frontend install
pnpm -C frontend/packages/widget dev
```

Mở `http://localhost:5173/index.html`. Trang dev nạp widget từ mã nguồn và dùng API `http://localhost:5110`. Backend phải đang chạy ở cổng này, xem [`backend/README.md`](../../../backend/README.md). Chỉ bản build mới tự gắn widget; trang dev gọi `mount()` trực tiếp.

## Kiểm tra

```bash
pnpm -C frontend/packages/widget typecheck
pnpm -C frontend/packages/widget test    # Vitest + Testing Library + MSW
pnpm -C frontend/packages/widget build   # ra dist/advisor-widget.js và dist/demo.html
pnpm -C frontend/packages/widget e2e     # Playwright trên bản build
pnpm -C frontend/packages/widget size    # build rồi kiểm tra kích thước
```

### E2E (Playwright)

- Playwright tự chạy `pnpm build && pnpm exec vite preview --port 5174 --strictPort` rồi mở `http://localhost:5174/demo.html`. Cổng 5174 phải trống.
- **Không cần backend.** Test giả `http://localhost:5110/api/**` bằng `page.route` và `ws://localhost:5110/ws/live` bằng `page.routeWebSocket`.
- Chromium chạy với `--use-fake-ui-for-media-stream` và `--use-fake-device-for-media-stream`, nên micro giả tự được cấp quyền và phát tiếng thử.
- Lần đầu cần cài trình duyệt: `pnpm -C frontend/packages/widget exec playwright install chromium`. Máy đã có sẵn Chromium khớp `@playwright/test` 1.63.0 thì bỏ qua bước này. Nếu Chromium nằm ở chỗ khác, đặt `PLAYWRIGHT_CHROMIUM_PATH`.
- Khi test lỗi, trace và ảnh chụp nằm trong `test-results/`.

Bốn test:

| Test | Kiểm tra |
|---|---|
| `Chat_streams_answer_from_embedded_widget` | Bấm câu gợi ý, câu trả lời SSE hiện đủ kèm thẻ nguồn, console không có lỗi |
| `Voice_sends_pcm_frames_and_plays_reply` | Gửi `start`, nhận `ready`, sau đó gửi ít nhất 5 khung nhị phân 1.280 byte. Transcript trả lời và nút 👍 hiển thị |
| `Voice_fallback_switches_to_chat` | `fallback_to_chat {reason:"qua_tai"}` chuyển sang tab Chat và báo "quá tải" |
| `Host_page_css_does_not_leak` | Trang chủ chèn `* { font-size: 40px !important; color: red !important }`, tiêu đề widget vẫn là `15px` |

CSS thù địch được test chèn bằng `page.addStyleTag`. Không thêm nó vào `public/demo.html`, vì file đó được phát hành trong `dist`.

### Giới hạn kích thước

`scripts/check-size.mjs` đo **kích thước thô (chưa gzip)** của `dist/advisor-widget.js` và báo lỗi nếu lớn hơn **120 KB** (120 × 1024 byte). Script `size` build trước rồi mới đo. Bản build hiện tại khoảng 42 KB thô, 16 KB gzip.

## Kiểm tra thủ công trên iOS Safari

Test tự động chạy trên Chromium, nên trước mỗi lần phát hành cần thử trên iPhone thật, với trang HTTPS có domain nằm trong `Cors:AllowedOrigins`:

- [ ] **Quyền micro.** Lần đầu bấm micro, Safari hỏi quyền. Đồng ý thì trạng thái chuyển sang "Mình đang nghe…". Từ chối thì hiện thông báo tiếng Việt và nút "Chuyển sang Chat", và không có kết nối `/ws/live` nào được mở.
- [ ] **Phát âm thanh sau khi bấm.** Câu trả lời bằng giọng nói phát ra loa ngay sau cú bấm micro đầu tiên, không cần bấm thêm lần nữa. Thử cả khi bật và tắt nút gạt im lặng, rồi ghi lại kết quả.
- [ ] **Chuyển tab thì dừng phiên.** Khi đang nói, chuyển sang tab Safari khác hoặc về màn hình chính thì phiên dừng: chấm cam micro của iOS tắt. Quay lại trang thì thấy "Phiên nói đã dừng khi bạn rời trang."
- [ ] **Đóng khung hoặc chuyển sang tab Chat khi đang nói.** Micro tắt ngay và kết nối đóng.
