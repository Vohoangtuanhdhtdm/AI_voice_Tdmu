import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/preact";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { ChatView } from "./ChatView";
import { Widget } from "../Widget";

const API = "http://api.test";
const enc = new TextEncoder();

function sseBlock(event: string, data: unknown) {
  return `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;
}

/** Luồng SSE đóng ngay sau khi gửi hết các khối. */
function sseResponse(blocks: string[]) {
  const stream = new ReadableStream<Uint8Array>({
    start(c) {
      for (const b of blocks) c.enqueue(enc.encode(b));
      c.close();
    },
  });
  return new Response(stream, { headers: { "Content-Type": "text/event-stream" } });
}

/** Luồng SSE gửi các khối rồi treo (không đóng) — mô phỏng trợ lý đang trả lời. */
function hangingSse(blocks: string[], onCancel?: () => void) {
  const stream = new ReadableStream<Uint8Array>({
    start(c) {
      for (const b of blocks) c.enqueue(enc.encode(b));
    },
    cancel() {
      onCancel?.();
    },
  });
  return new Response(stream, { headers: { "Content-Type": "text/event-stream" } });
}

const SUGGESTIONS = [
  "Điểm chuẩn ngành Công nghệ thông tin năm nay?",
  "Học phí một năm khoảng bao nhiêu?",
  "Ngành Luật xét tổ hợp nào?",
  "Khi nào hết hạn đăng ký xét tuyển?",
];
const NETWORK_TEXT = "Không kết nối được máy chủ, bạn thử lại sau nhé.";

function renderChat(props: Partial<Parameters<typeof ChatView>[0]> = {}) {
  const onConversationId = vi.fn();
  render(<ChatView apiBase={API} conversationId={null} onConversationId={onConversationId} {...props} />);
  return { onConversationId };
}

function typeAndSend(text: string) {
  const box = screen.getByRole("textbox", { name: "Nhập câu hỏi" });
  fireEvent.input(box, { target: { value: text } });
  fireEvent.keyDown(box, { key: "Enter" });
}

afterEach(() => {
  sessionStorage.clear();
});

describe("ChatView", () => {
  it("Suggestion_click_sends_and_streams_answer", async () => {
    let body: unknown;
    server.use(
      http.post(`${API}/api/chat`, async ({ request }) => {
        body = await request.json();
        return sseResponse([
          sseBlock("delta", { text: "Điểm chuẩn " }),
          sseBlock("delta", { text: "là 24 điểm." }),
          sseBlock("done", { conversationId: "c1", messageId: "m1" }),
        ]);
      }),
    );
    renderChat();
    for (const s of SUGGESTIONS) expect(screen.getByRole("button", { name: s })).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: SUGGESTIONS[0] }));
    expect(await screen.findByText("Điểm chuẩn là 24 điểm.")).toBeInTheDocument();
    expect(body).toEqual({ message: SUGGESTIONS[0] });
    // Câu hỏi của người dùng hiện trong khung, gợi ý biến mất khi đã có tin.
    expect(screen.getByText(SUGGESTIONS[0])).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: SUGGESTIONS[1] })).toBeNull();
  });

  it("Citations_render_as_source_cards", async () => {
    server.use(
      http.post(`${API}/api/chat`, () =>
        sseResponse([
          sseBlock("delta", { text: "Học phí khoảng 20 triệu." }),
          sseBlock("citations", {
            items: [
              { ten: "Đề án tuyển sinh 2026", url: "https://tdmu.edu.vn/de-an" },
              { ten: "Thông báo học phí", url: null },
            ],
          }),
          sseBlock("done", { conversationId: "c1", messageId: "m1" }),
        ]),
      ),
    );
    renderChat();
    typeAndSend("Học phí?");
    const link = await screen.findByRole("link", { name: /Đề án tuyển sinh 2026/ });
    expect(link).toHaveAttribute("href", "https://tdmu.edu.vn/de-an");
    expect(link).toHaveAttribute("target", "_blank");
    expect(link).toHaveAttribute("rel", "noopener");
    expect(screen.getByText("Thông báo học phí")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Thông báo học phí/ })).toBeNull();
  });

  it("Done_stores_message_and_conversation_id", async () => {
    let body: unknown;
    server.use(
      http.post(`${API}/api/chat`, async ({ request }) => {
        body = await request.json();
        return sseResponse([
          sseBlock("delta", { text: "Chào bạn." }),
          sseBlock("done", { conversationId: "c-new", messageId: "m-9" }),
        ]);
      }),
    );
    const { onConversationId } = renderChat({ conversationId: "c-old" });
    // Chưa có messageId thì chưa có nút đánh giá.
    expect(screen.queryByRole("button", { name: "Hữu ích" })).toBeNull();
    typeAndSend("Xin chào");
    expect(await screen.findByRole("button", { name: "Hữu ích" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Không hữu ích" })).toBeInTheDocument();
    expect(onConversationId).toHaveBeenCalledWith("c-new");
    expect(body).toEqual({ conversationId: "c-old", message: "Xin chào" });
  });

  it("Error_event_shows_title_and_ticket_button", async () => {
    server.use(
      http.post(`${API}/api/chat`, () =>
        sseResponse([sseBlock("error", { title: "Hệ thống đang bận, bạn thử lại sau ít phút nhé." })]),
      ),
    );
    renderChat();
    typeAndSend("Học phí?");
    const text = await screen.findByText("Hệ thống đang bận, bạn thử lại sau ít phút nhé.");
    const bubble = text.closest(".msg") as HTMLElement;
    const inMessage = within(bubble).getByRole("button", { name: "Gặp cán bộ tư vấn" });
    fireEvent.click(inMessage);
    expect(screen.getByRole("textbox", { name: "Họ tên" })).toBeInTheDocument();
  });

  it("Network_failure_shows_message", async () => {
    server.use(http.post(`${API}/api/chat`, () => HttpResponse.error()));
    renderChat();
    typeAndSend("Câu 1");
    expect(await screen.findByText(NETWORK_TEXT)).toBeInTheDocument();

    server.use(http.post(`${API}/api/chat`, () => new HttpResponse(null, { status: 500 })));
    typeAndSend("Câu 2");
    await waitFor(() => expect(screen.getAllByText(NETWORK_TEXT)).toHaveLength(2));
  });

  it("Rating_toggles_and_posts", async () => {
    server.use(
      http.post(`${API}/api/chat`, () =>
        sseResponse([sseBlock("delta", { text: "OK" }), sseBlock("done", { conversationId: "c1", messageId: "m1" })]),
      ),
    );
    const posted: unknown[] = [];
    server.use(
      http.post(`${API}/api/messages/:id/danh-gia`, async ({ request, params }) => {
        posted.push({ id: params.id, ...((await request.json()) as object) });
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderChat();
    typeAndSend("Hỏi");
    const up = await screen.findByRole("button", { name: "Hữu ích" });
    const down = screen.getByRole("button", { name: "Không hữu ích" });

    fireEvent.click(up);
    await waitFor(() => expect(posted).toEqual([{ id: "m1", giaTri: 1 }]));
    expect(up).toHaveAttribute("aria-pressed", "true");

    fireEvent.click(up);
    await waitFor(() => expect(posted).toHaveLength(2));
    expect(posted[1]).toEqual({ id: "m1", giaTri: 0 });
    expect(up).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(down);
    await waitFor(() => expect(posted).toHaveLength(3));
    expect(posted[2]).toEqual({ id: "m1", giaTri: -1 });
    expect(down).toHaveAttribute("aria-pressed", "true");
    expect(up).toHaveAttribute("aria-pressed", "false");
  });

  it("Message_over_1000_chars_blocked", async () => {
    let calls = 0;
    server.use(
      http.post(`${API}/api/chat`, () => {
        calls++;
        return sseResponse([sseBlock("done", { conversationId: "c1", messageId: null })]);
      }),
    );
    renderChat();
    const box = screen.getByRole("textbox", { name: "Nhập câu hỏi" });
    fireEvent.input(box, { target: { value: "a".repeat(1000) } });
    expect(screen.getByText("1000/1000")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Gửi" })).toBeEnabled();

    fireEvent.input(box, { target: { value: "a".repeat(1001) } });
    expect(screen.getByText("1001/1000")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Gửi" })).toBeDisabled();
    fireEvent.keyDown(box, { key: "Enter" });
    fireEvent.click(screen.getByRole("button", { name: "Gửi" }));
    await new Promise((r) => setTimeout(r, 30));
    expect(calls).toBe(0);
    expect(screen.getAllByRole("button", { name: SUGGESTIONS[0] })).toHaveLength(1);

    // Shift+Enter xuống dòng, không gửi.
    fireEvent.input(box, { target: { value: "ngắn" } });
    fireEvent.keyDown(box, { key: "Enter", shiftKey: true });
    await new Promise((r) => setTimeout(r, 30));
    expect(calls).toBe(0);
  });

  it("Stop_aborts_stream", async () => {
    let cancelled = false;
    server.use(
      http.post(`${API}/api/chat`, ({ request }) => {
        request.signal.addEventListener("abort", () => (cancelled = true));
        return hangingSse([
          sseBlock("delta", { text: "Đang trả lời dở" }),
          sseBlock("tool_status", { name: "tra_cuu", state: "start" }),
        ]);
      }),
    );
    renderChat();
    typeAndSend("Hỏi dài");
    expect(await screen.findByText("Đang trả lời dở")).toBeInTheDocument();
    expect(screen.getByText("Đang tra cứu…")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Gửi" })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Dừng" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Gửi" })).toBeInTheDocument());
    expect(screen.queryByRole("button", { name: "Dừng" })).toBeNull();
    expect(screen.queryByText("Đang tra cứu…")).toBeNull();
    expect(screen.getByText("Đang trả lời dở")).toBeInTheDocument();
    expect(screen.queryByText(NETWORK_TEXT)).toBeNull();
    await waitFor(() => expect(cancelled).toBe(true));
  });

  it("Ticket_button_always_at_bottom", () => {
    renderChat();
    fireEvent.click(screen.getByRole("button", { name: "Gặp cán bộ tư vấn" }));
    expect(screen.getByRole("textbox", { name: "Họ tên" })).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: "Số điện thoại hoặc email" })).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: "Nội dung cần tư vấn (không bắt buộc)" })).toBeInTheDocument();
  });
});

describe("Widget chat history", () => {
  it("History_survives_tab_switch_and_close_reopen", async () => {
    server.use(
      http.post(`${API}/api/chat`, () =>
        sseResponse([
          sseBlock("delta", { text: "Câu trả lời lưu lại." }),
          sseBlock("done", { conversationId: "c1", messageId: "m1" }),
        ]),
      ),
    );
    render(<Widget apiBase={API} />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    typeAndSend("Câu hỏi của tôi");
    expect(await screen.findByText("Câu trả lời lưu lại.")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    expect(screen.queryByText("Câu trả lời lưu lại.")).toBeNull();
    fireEvent.click(screen.getByRole("tab", { name: "Chat" }));
    expect(screen.getByText("Câu hỏi của tôi")).toBeInTheDocument();
    expect(screen.getByText("Câu trả lời lưu lại.")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Đóng" }));
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    expect(screen.getByText("Câu hỏi của tôi")).toBeInTheDocument();
    expect(screen.getByText("Câu trả lời lưu lại.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Hữu ích" })).toBeInTheDocument();
  });

  it("Tab_switch_during_stream_does_not_throw_and_keeps_partial", async () => {
    let cancelled = false;
    server.use(
      http.post(`${API}/api/chat`, ({ request }) => {
        request.signal.addEventListener("abort", () => (cancelled = true));
        return hangingSse([sseBlock("delta", { text: "Phần đã nhận" })]);
      }),
    );
    const errors = vi.spyOn(console, "error");
    render(<Widget apiBase={API} />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    typeAndSend("Hỏi");
    expect(await screen.findByText("Phần đã nhận")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    await waitFor(() => expect(cancelled).toBe(true));
    fireEvent.click(screen.getByRole("tab", { name: "Chat" }));
    expect(screen.getByText("Phần đã nhận")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Gửi" })).toBeInTheDocument();
    expect(screen.queryByText(NETWORK_TEXT)).toBeNull();
    expect(errors).not.toHaveBeenCalled();
    errors.mockRestore();
  });
});
