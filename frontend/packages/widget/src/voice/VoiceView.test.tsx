import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/preact";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { MicError, type MicCapture } from "../audio/capture";
import type { LiveConnectionOptions, LiveEvent } from "../live/LiveConnection";
import { VoiceView, type VoiceDeps } from "./VoiceView";
import { Widget } from "../Widget";

const API = "http://api.test";
const CONSENT_TEXT = "Âm thanh của bạn được xử lý bởi Google Gemini để trả lời. Hệ thống không lưu bản ghi âm.";

type FakeSource = { stop: ReturnType<typeof vi.fn>; disconnect: ReturnType<typeof vi.fn> };

function fakeContext() {
  const sources: FakeSource[] = [];
  const ctx = {
    sampleRate: 48000,
    currentTime: 0,
    destination: {},
    resume: vi.fn(() => Promise.resolve()),
    close: vi.fn(() => Promise.resolve()),
    createBuffer: vi.fn((_ch: number, length: number, rate: number) => ({
      duration: length / rate,
      getChannelData: () => new Float32Array(length),
    })),
    createBufferSource: vi.fn(() => {
      const s = {
        buffer: null as unknown,
        onended: null as unknown,
        connect: vi.fn(),
        start: vi.fn(),
        stop: vi.fn(),
        disconnect: vi.fn(),
      };
      sources.push(s);
      return s;
    }),
  };
  return { ctx, sources };
}

type Harness = ReturnType<typeof makeDeps>;

function makeDeps() {
  const contexts: ReturnType<typeof fakeContext>[] = [];
  const connections: FakeConnection[] = [];
  const capture = { stop: vi.fn(() => Promise.resolve()) };
  let resolveMic: (c: MicCapture) => void = () => {};
  let rejectMic: (e: unknown) => void = () => {};
  let onFrame: (f: ArrayBuffer) => void = () => {};

  class FakeConnection {
    start = vi.fn();
    stop = vi.fn(() => {
      if (this.stopped) return;
      this.stopped = true;
      this.opts.onEvent({ type: "closed" });
    });
    sendAudio = vi.fn();
    stopped = false;
    constructor(public opts: LiveConnectionOptions) {
      connections.push(this);
    }
    emit(e: LiveEvent) {
      this.opts.onEvent(e);
    }
  }

  const startMicCapture = vi.fn((_ctx: AudioContext, cb: (f: ArrayBuffer) => void) => {
    onFrame = cb;
    return new Promise<MicCapture>((res, rej) => {
      resolveMic = res;
      rejectMic = rej;
    });
  });

  const deps: VoiceDeps = {
    createAudioContext: vi.fn(() => {
      const c = fakeContext();
      contexts.push(c);
      return c.ctx as unknown as AudioContext;
    }),
    startMicCapture: startMicCapture as unknown as VoiceDeps["startMicCapture"],
    LiveConnectionImpl: FakeConnection as unknown as VoiceDeps["LiveConnectionImpl"],
  };

  return {
    deps,
    contexts,
    connections,
    capture,
    startMicCapture,
    resolveMic: async () => {
      await act(async () => {
        resolveMic(capture);
      });
    },
    rejectMic: async (e: unknown) => {
      await act(async () => {
        rejectMic(e);
      });
    },
    frame: (f: ArrayBuffer) => onFrame(f),
  };
}

function renderVoice(h: Harness, overrides: Partial<Parameters<typeof VoiceView>[0]> = {}) {
  const props = {
    apiBase: API,
    conversationId: null as string | null,
    onConversationId: vi.fn(),
    onFallbackToChat: vi.fn(),
    active: true,
    deps: h.deps,
    ...overrides,
  };
  const utils = render(<VoiceView {...props} />);
  return { ...utils, props };
}

async function startSession(h: Harness) {
  fireEvent.click(screen.getByRole("button", { name: "Bắt đầu nói" }));
  await h.resolveMic();
  return h.connections[0]!;
}

function emit(conn: { emit(e: LiveEvent): void }, e: LiveEvent) {
  act(() => conn.emit(e));
}

function setVisibility(state: "visible" | "hidden") {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
  document.dispatchEvent(new Event("visibilitychange"));
}

beforeEach(() => {
  localStorage.setItem("tdmu-advisor:voice-consent", "2026-12-07T00:00:00Z");
});

afterEach(() => {
  localStorage.clear();
  sessionStorage.clear();
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => "visible" });
});

describe("VoiceView", () => {
  it("First_use_requires_consent", async () => {
    localStorage.clear();
    const h = makeDeps();
    const { props } = renderVoice(h);
    expect(screen.getByText(CONSENT_TEXT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Bắt đầu nói" })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Dùng Chat" }));
    expect(props.onFallbackToChat).toHaveBeenCalledWith("");
    expect(localStorage.getItem("tdmu-advisor:voice-consent")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Đồng ý và bắt đầu" }));
    expect(localStorage.getItem("tdmu-advisor:voice-consent")).not.toBeNull();
    expect(screen.queryByText(CONSENT_TEXT)).toBeNull();
    // Đồng ý cũng bắt đầu phiên ngay trong cú bấm.
    expect(h.deps.createAudioContext).toHaveBeenCalledTimes(1);
    expect(h.startMicCapture).toHaveBeenCalledTimes(1);
  });

  it("Start_creates_context_capture_and_connection_in_click", async () => {
    const h = makeDeps();
    renderVoice(h, { conversationId: "conv-1" });
    fireEvent.click(screen.getByRole("button", { name: "Bắt đầu nói" }));

    // Đồng bộ trong handler: context tạo + resume, mic được xin với chính context đó.
    expect(h.deps.createAudioContext).toHaveBeenCalledTimes(1);
    const ctx = h.contexts[0]!.ctx;
    expect(ctx.resume).toHaveBeenCalledTimes(1);
    expect(h.startMicCapture).toHaveBeenCalledTimes(1);
    expect(h.startMicCapture.mock.calls[0]![0]).toBe(ctx);
    expect(screen.getByText("Đang kết nối…")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Dừng" })).toBeInTheDocument();
    // Chưa có mic thì chưa mở socket.
    expect(h.connections).toHaveLength(0);

    await h.resolveMic();
    expect(h.connections).toHaveLength(1);
    const conn = h.connections[0]!;
    expect(conn.opts.apiBase).toBe(API);
    expect(conn.opts.conversationId).toBe("conv-1");
    expect(conn.start).toHaveBeenCalledTimes(1);
  });

  it("Ready_shows_listening_and_frames_are_sent", async () => {
    const h = makeDeps();
    const { props } = renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "conv-9", model: "m" });
    expect(screen.getByText("Mình đang nghe…")).toBeInTheDocument();
    expect(props.onConversationId).toHaveBeenCalledWith("conv-9");

    const frame = new ArrayBuffer(1280);
    h.frame(frame);
    expect(conn.sendAudio).toHaveBeenCalledWith(frame);

    // Audio ra đi vào hàng đợi phát trên cùng context.
    act(() => conn.opts.onAudio(new ArrayBuffer(4800)));
    expect(h.contexts[0]!.ctx.createBufferSource).toHaveBeenCalledTimes(1);

    emit(conn, { type: "tool_status", name: "tra_cuu", state: "start" });
    expect(screen.getByText("Đang tra cứu…")).toBeInTheDocument();
    emit(conn, { type: "tool_status", name: "tra_cuu", state: "end" });
    expect(screen.getByText("Mình đang nghe…")).toBeInTheDocument();
    emit(conn, { type: "reconnecting", attempt: 1 });
    expect(screen.getByText("Đang kết nối lại…")).toBeInTheDocument();
  });

  it("Transcripts_and_citations_render", async () => {
    const h = makeDeps();
    const { container } = renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "c", model: "m" });
    emit(conn, { type: "transcript_in", text: "Học phí " });
    emit(conn, { type: "transcript_in", text: "bao nhiêu?" });
    emit(conn, { type: "transcript_out", text: "Khoảng " });
    emit(conn, { type: "transcript_out", text: "20 triệu." });
    emit(conn, { type: "citations", items: [{ ten: "Đề án tuyển sinh", url: "https://tdmu.edu.vn/de-an" }, { ten: "Quy chế", url: null }] });

    const user = container.querySelectorAll(".msg-user");
    const assistant = container.querySelectorAll(".msg-assistant");
    expect(user).toHaveLength(1);
    expect(assistant).toHaveLength(1);
    expect(user[0]!.textContent).toBe("Học phí bao nhiêu?");
    expect(assistant[0]!.querySelector(".msg-text")!.textContent).toBe("Khoảng 20 triệu.");
    expect(screen.getByRole("link", { name: "Đề án tuyển sinh" })).toHaveAttribute("href", "https://tdmu.edu.vn/de-an");
    expect(screen.getByText("Quy chế")).toBeInTheDocument();

    // Lượt mới sau turn_end tạo bong bóng mới.
    emit(conn, { type: "turn_end", messageId: "m1" });
    emit(conn, { type: "transcript_in", text: "Cảm ơn" });
    expect(container.querySelectorAll(".msg-user")).toHaveLength(2);
  });

  it("Interrupted_clears_playback", async () => {
    const h = makeDeps();
    renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "c", model: "m" });
    act(() => conn.opts.onAudio(new ArrayBuffer(4800)));
    act(() => conn.opts.onAudio(new ArrayBuffer(4800)));
    const sources = h.contexts[0]!.sources;
    expect(sources).toHaveLength(2);
    expect(sources.every((s) => s.stop.mock.calls.length === 0)).toBe(true);

    emit(conn, { type: "interrupted" });
    expect(sources.every((s) => s.stop.mock.calls.length === 1)).toBe(true);
    // Phiên vẫn tiếp tục.
    expect(conn.stop).not.toHaveBeenCalled();
  });

  it("Fallback_switches_to_chat_with_notice_and_keeps_conversation", async () => {
    let posted = false;
    server.use(
      http.post(`${API}/api/chat`, () => {
        posted = true;
        return new HttpResponse(null, { status: 500 });
      }),
    );
    const h = makeDeps();
    render(<Widget apiBase={API} voiceDeps={h.deps} />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "conv-live", model: "m" });
    // Fallback từ server không mang conversationId: dùng id từ ready.
    emit(conn, { type: "fallback_to_chat", reason: "qua_tai" });

    expect(screen.getByRole("tab", { name: "Chat" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByText("Kênh giọng nói đang quá tải. Mời bạn tiếp tục bằng Chat.")).toBeInTheDocument();
    expect(sessionStorage.getItem("tdmu-advisor:conversation")).toBe("conv-live");
    expect(conn.stop).toHaveBeenCalled();
    expect(h.capture.stop).toHaveBeenCalled();
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalled();
    // Thông báo không phải tin nhắn gửi lên server.
    expect(posted).toBe(false);
    expect(document.querySelectorAll(".msg")).toHaveLength(0);
  });

  it("Fallback_messages_by_reason_and_client_conversation_id", async () => {
    const cases: [string, string][] = [
      ["het_ngan_sach", "Kênh giọng nói tạm hết lượt sử dụng hôm nay. Mời bạn tiếp tục bằng Chat."],
      ["gemini_loi", "Kênh giọng nói đang gặp sự cố. Mời bạn tiếp tục bằng Chat."],
    ];
    for (const [reason, text] of cases) {
      const h = makeDeps();
      const { props, unmount } = renderVoice(h, { conversationId: "conv-prop" });
      const conn = await startSession(h);
      emit(conn, { type: "fallback_to_chat", reason });
      expect(props.onFallbackToChat).toHaveBeenCalledWith(text);
      unmount();
    }
    // Client tự fallback (mat_ket_noi) mang conversationId riêng.
    const h = makeDeps();
    const { props } = renderVoice(h, { conversationId: null });
    const conn = await startSession(h);
    emit(conn, { type: "fallback_to_chat", reason: "mat_ket_noi", conversationId: "conv-client" });
    expect(props.onConversationId).toHaveBeenCalledWith("conv-client");
    expect(props.onFallbackToChat).toHaveBeenCalledWith("Kênh giọng nói đang gặp sự cố. Mời bạn tiếp tục bằng Chat.");
  });

  it("Error_stops_and_shows_title", async () => {
    const h = makeDeps();
    renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "error", code: "khong_co_quyen", title: "Bạn không có quyền dùng kênh này." });
    expect(screen.getByText("Bạn không có quyền dùng kênh này.")).toBeInTheDocument();
    expect(h.capture.stop).toHaveBeenCalled();
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalled();
    expect(screen.getByRole("button", { name: "Bắt đầu nói" })).toBeInTheDocument();
  });

  it("Mic_denied_shows_message_and_no_socket", async () => {
    const msgs: [MicError["code"], string][] = [
      ["tu_choi", "Bạn chưa cho phép dùng micro. Hãy bật quyền micro cho trang này hoặc dùng Chat."],
      ["khong_co_mic", "Không tìm thấy micro trên thiết bị."],
      ["khong_ho_tro", "Trình duyệt không hỗ trợ ghi âm trên trang này (cần HTTPS)."],
    ];
    for (const [code, text] of msgs) {
      const h = makeDeps();
      const { props, unmount } = renderVoice(h);
      fireEvent.click(screen.getByRole("button", { name: "Bắt đầu nói" }));
      await h.rejectMic(new MicError(code));
      expect(screen.getByText(text)).toBeInTheDocument();
      expect(h.connections).toHaveLength(0);
      expect(h.contexts[0]!.ctx.close).toHaveBeenCalled();
      fireEvent.click(screen.getByRole("button", { name: "Chuyển sang Chat" }));
      expect(props.onFallbackToChat).toHaveBeenCalledWith("");
      unmount();
    }
  });

  it("Closing_panel_stops_mic_and_socket", async () => {
    const h = makeDeps();
    render(<Widget apiBase={API} voiceDeps={h.deps} />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "c", model: "m" });

    fireEvent.click(screen.getByRole("button", { name: "Đóng" }));
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
  });

  it("Switching_to_chat_tab_stops_session", async () => {
    const h = makeDeps();
    render(<Widget apiBase={API} voiceDeps={h.deps} />);
    fireEvent.click(screen.getByRole("button", { name: "Mở trợ lý tuyển sinh" }));
    fireEvent.click(screen.getByRole("tab", { name: "Nói" }));
    const conn = await startSession(h);
    fireEvent.click(screen.getByRole("tab", { name: "Chat" }));
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
  });

  it("Inactive_prop_stops_session", async () => {
    const h = makeDeps();
    const { props, rerender } = renderVoice(h);
    const conn = await startSession(h);
    rerender(<VoiceView {...props} active={false} />);
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
  });

  it("Stop_button_stops_everything_and_is_idempotent", async () => {
    const h = makeDeps();
    const { unmount } = renderVoice(h);
    const conn = await startSession(h);
    fireEvent.click(screen.getByRole("button", { name: "Dừng" }));
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
    expect(screen.getByRole("button", { name: "Bắt đầu nói" })).toBeInTheDocument();
    // Ẩn trang hay unmount sau đó không dừng lần nữa và không ném.
    setVisibility("hidden");
    expect(() => unmount()).not.toThrow();
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
  });

  it("Mic_resolving_after_stop_stops_capture_and_opens_no_socket", async () => {
    const h = makeDeps();
    renderVoice(h);
    fireEvent.click(screen.getByRole("button", { name: "Bắt đầu nói" }));
    fireEvent.click(screen.getByRole("button", { name: "Dừng" }));
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
    await h.resolveMic();
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.connections).toHaveLength(0);
  });

  it("Mic_resolving_after_unmount_stops_capture_and_opens_no_socket", async () => {
    const h = makeDeps();
    const { unmount } = renderVoice(h);
    fireEvent.click(screen.getByRole("button", { name: "Bắt đầu nói" }));
    unmount();
    await h.resolveMic();
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.connections).toHaveLength(0);
  });

  it("Hidden_page_stops_session", async () => {
    const add = vi.spyOn(document, "addEventListener");
    const remove = vi.spyOn(document, "removeEventListener");
    const h = makeDeps();
    renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "c", model: "m" });
    act(() => setVisibility("hidden"));
    expect(conn.stop).toHaveBeenCalledTimes(1);
    expect(h.capture.stop).toHaveBeenCalledTimes(1);
    expect(h.contexts[0]!.ctx.close).toHaveBeenCalledTimes(1);
    expect(screen.getByText("Phiên nói đã dừng khi bạn rời trang.")).toBeInTheDocument();
    const listener = add.mock.calls.find((c) => c[0] === "visibilitychange")![1];
    expect(remove).toHaveBeenCalledWith("visibilitychange", listener);
    add.mockRestore();
    remove.mockRestore();
  });

  it("Turn_end_enables_rating", async () => {
    let body: unknown = null;
    server.use(
      http.post(`${API}/api/messages/m-7/danh-gia`, async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const h = makeDeps();
    renderVoice(h);
    const conn = await startSession(h);
    emit(conn, { type: "ready", conversationId: "c", model: "m" });
    emit(conn, { type: "transcript_in", text: "Hỏi" });
    emit(conn, { type: "transcript_out", text: "Đáp" });
    expect(screen.queryByRole("button", { name: "Hữu ích" })).toBeNull();
    emit(conn, { type: "turn_end", messageId: "m-7" });
    const up = screen.getByRole("button", { name: "Hữu ích" });
    expect(screen.getByRole("button", { name: "Không hữu ích" })).toBeInTheDocument();
    fireEvent.click(up);
    await waitFor(() => expect(body).toEqual({ giaTri: 1 }));
    expect(up).toHaveAttribute("aria-pressed", "true");
  });
});
