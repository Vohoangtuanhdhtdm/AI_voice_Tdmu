import { expect, test, type Page, type WebSocketRoute } from "@playwright/test";

// demo.html nạp bản build thật (dist/advisor-widget.js) với data-api="http://localhost:5110".
// Không có backend: /api/** và /ws/live đều được giả trong test.
const API = "http://localhost:5110";
const WS_URL = "ws://localhost:5110/ws/live";
const CONVERSATION_ID = "3f0c1d2e-4b5a-4c6d-8e7f-90a1b2c3d4e5";
const FRAME_BYTES = 1280; // 40 ms PCM16 16 kHz mono = 640 mẫu

// Trang demo ở :5174, API ở :5110 nên request là cross-origin: trả kèm header CORS và tự trả preflight,
// giống policy `widget` của backend (chỉ cho header Content-Type).
const CORS = {
  "Access-Control-Allow-Origin": "http://localhost:5174",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
};

function sse(event: string, data: unknown): string {
  return `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;
}

async function mockApi(page: Page): Promise<void> {
  await page.route(`${API}/api/**`, async (route) => {
    const req = route.request();
    if (req.method() === "OPTIONS") {
      await route.fulfill({ status: 204, headers: CORS });
      return;
    }
    const path = new URL(req.url()).pathname;
    if (path === "/api/chat") {
      await route.fulfill({
        status: 200,
        headers: { ...CORS, "Content-Type": "text/event-stream" },
        body:
          sse("delta", { text: "Điểm chuẩn ngành Công nghệ thông tin " }) +
          sse("delta", { text: "năm nay là 24,5 điểm." }) +
          sse("citations", { items: [{ ten: "Đề án tuyển sinh 2026", url: "https://tdmu.edu.vn/de-an" }] }) +
          sse("done", { conversationId: CONVERSATION_ID, messageId: "m-chat-1" }),
      });
      return;
    }
    // Đánh giá 👍/👎 và các API khác: trả thành công rỗng.
    await route.fulfill({ status: 204, headers: CORS });
  });
}

async function openWidget(page: Page): Promise<void> {
  await page.goto("/demo.html");
  await page.getByRole("button", { name: "Mở trợ lý tuyển sinh" }).click();
  await expect(page.getByRole("dialog", { name: "Trợ lý tuyển sinh TDMU" })).toBeVisible();
}

/** Mở tab Nói, đồng ý (lần đầu) — cú bấm này cũng là thao tác người dùng cho AudioContext. */
async function startVoice(page: Page): Promise<void> {
  await page.getByRole("tab", { name: "Nói" }).click();
  await page.getByRole("button", { name: "Đồng ý và bắt đầu" }).click();
  await expect(page.getByRole("button", { name: "Dừng" })).toBeVisible();
}

test("Chat_streams_answer_from_embedded_widget", async ({ page }) => {
  const errors: string[] = [];
  page.on("console", (msg) => {
    if (msg.type() === "error") errors.push(msg.text());
  });
  page.on("pageerror", (err) => errors.push(err.message));
  await mockApi(page);

  await openWidget(page);
  await page.getByRole("button", { name: "Điểm chuẩn ngành Công nghệ thông tin năm nay?" }).click();

  await expect(page.getByText("Điểm chuẩn ngành Công nghệ thông tin năm nay là 24,5 điểm.")).toBeVisible();
  const sources = page.getByRole("list", { name: "Nguồn" });
  await expect(sources.getByRole("link", { name: "Đề án tuyển sinh 2026" })).toHaveAttribute(
    "href",
    "https://tdmu.edu.vn/de-an",
  );
  await expect(page.getByRole("button", { name: "Hữu ích", exact: true })).toBeVisible();
  expect(errors).toEqual([]);
});

test("Voice_sends_pcm_frames_and_plays_reply", async ({ page }) => {
  await mockApi(page);
  const startMessages: Record<string, unknown>[] = [];
  const frameSizes: number[] = [];
  let socket: WebSocketRoute | null = null;

  await page.routeWebSocket(WS_URL, (ws) => {
    socket = ws;
    ws.onMessage((message) => {
      if (typeof message === "string") {
        const m = JSON.parse(message) as Record<string, unknown>;
        if (m.type === "start") {
          startMessages.push(m);
          ws.send(JSON.stringify({ type: "ready", conversationId: CONVERSATION_ID, model: "x" }));
        }
      } else {
        frameSizes.push(message.length);
      }
    });
  });

  await openWidget(page);
  await startVoice(page);
  await expect(page.getByText("Mình đang nghe…")).toBeVisible();

  expect(startMessages).toHaveLength(1);
  expect(startMessages[0]).toMatchObject({ type: "start", consent: true });

  // Micro giả của Chromium phát tiếng liên tục: chờ ít nhất 5 khung, mỗi khung đúng 1.280 byte.
  await expect.poll(() => frameSizes.length, { timeout: 10_000 }).toBeGreaterThanOrEqual(5);
  expect(frameSizes.every((n) => n === FRAME_BYTES)).toBe(true);

  const ws = socket as WebSocketRoute | null;
  if (!ws) throw new Error("WebSocket chưa được mở");
  ws.send(JSON.stringify({ type: "transcript_out", text: "Chào bạn, mình là trợ lý tuyển sinh." }));
  ws.send(Buffer.alloc(4800)); // 100 ms PCM16 24 kHz mono (im lặng)
  ws.send(JSON.stringify({ type: "turn_end", messageId: "m-live-1" }));

  await expect(page.getByText("Chào bạn, mình là trợ lý tuyển sinh.")).toBeVisible();
  await expect(page.getByRole("button", { name: "Hữu ích", exact: true })).toBeVisible();
});

test("Voice_fallback_switches_to_chat", async ({ page }) => {
  await mockApi(page);
  await page.routeWebSocket(WS_URL, (ws) => {
    ws.onMessage((message) => {
      if (typeof message !== "string") return;
      const m = JSON.parse(message) as Record<string, unknown>;
      if (m.type === "start") {
        ws.send(JSON.stringify({ type: "ready", conversationId: CONVERSATION_ID, model: "x" }));
        ws.send(JSON.stringify({ type: "fallback_to_chat", reason: "qua_tai" }));
        void ws.close({ code: 1000 });
      }
    });
  });

  await openWidget(page);
  // Không dùng startVoice: mock gửi ready rồi fallback ngay, nút "Dừng" có thể không kịp hiện.
  await page.getByRole("tab", { name: "Nói" }).click();
  await page.getByRole("button", { name: "Đồng ý và bắt đầu" }).click();

  await expect(page.getByRole("tab", { name: "Chat" })).toHaveAttribute("aria-selected", "true");
  await expect(page.getByRole("status").filter({ hasText: "quá tải" })).toBeVisible();
});

test("Host_page_css_does_not_leak", async ({ page }) => {
  await page.goto("/demo.html");
  // CSS thù địch của trang chủ chỉ chèn trong test, không nằm trong demo.html (file đó được phát hành trong dist).
  await page.addStyleTag({ content: "* { font-size: 40px !important; color: red !important }" });
  await page.getByRole("button", { name: "Mở trợ lý tuyển sinh" }).click();

  const title = page.getByText("Trợ lý tuyển sinh TDMU", { exact: true });
  await expect(title).toBeVisible();
  expect(await title.evaluate((el) => getComputedStyle(el).fontSize)).toBe("15px");
  // CSS có tác dụng trên trang chủ (đối chứng): tiêu đề của trang mẫu bị phóng to.
  expect(await page.locator("h1").evaluate((el) => getComputedStyle(el).fontSize)).toBe("40px");
});
