import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import type { JSX } from "preact";
import { rateMessage } from "../api";
import { MicError, startMicCapture, type MicCapture, type MicErrorCode } from "../audio/capture";
import { PcmPlayer } from "../audio/player";
import { LiveConnection, type LiveEvent } from "../live/LiveConnection";
import { RatingButtons, SourceList } from "../chat/ChatView";
import { hasVoiceConsent, setVoiceConsent } from "../storage";

export type VoiceDeps = {
  createAudioContext(): AudioContext;
  startMicCapture: typeof startMicCapture;
  LiveConnectionImpl: typeof LiveConnection;
};

/** Mặc định options: không ép sampleRate (Firefox từ chối MediaStreamSource khác tần số mic). */
function createDefaultAudioContext(): AudioContext {
  const Ctor =
    typeof window === "undefined"
      ? undefined
      : (window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext);
  if (!Ctor) throw new MicError("khong_ho_tro");
  return new Ctor();
}

const defaultDeps: VoiceDeps = {
  createAudioContext: createDefaultAudioContext,
  startMicCapture,
  LiveConnectionImpl: LiveConnection,
};

export const CONSENT_TEXT = "Âm thanh của bạn được xử lý bởi Google Gemini để trả lời. Hệ thống không lưu bản ghi âm.";
const HIDDEN_TEXT = "Phiên nói đã dừng khi bạn rời trang.";

const MIC_ERROR_TEXT: Record<MicErrorCode, string> = {
  tu_choi: "Bạn chưa cho phép dùng micro. Hãy bật quyền micro cho trang này hoặc dùng Chat.",
  khong_co_mic: "Không tìm thấy micro trên thiết bị.",
  khong_ho_tro: "Trình duyệt không hỗ trợ ghi âm trên trang này (cần HTTPS).",
};

export function fallbackNotice(reason: string): string {
  switch (reason) {
    case "het_ngan_sach":
      return "Kênh giọng nói tạm hết lượt sử dụng hôm nay. Mời bạn tiếp tục bằng Chat.";
    case "qua_tai":
      return "Kênh giọng nói đang quá tải. Mời bạn tiếp tục bằng Chat.";
    default:
      return "Kênh giọng nói đang gặp sự cố. Mời bạn tiếp tục bằng Chat.";
  }
}

type Phase = "idle" | "connecting" | "listening" | "tool" | "reconnecting";

const PHASE_TEXT: Record<Phase, string> = {
  idle: "Bấm micro để bắt đầu nói.",
  connecting: "Đang kết nối…",
  listening: "Mình đang nghe…",
  tool: "Đang tra cứu…",
  reconnecting: "Đang kết nối lại…",
};

type VoiceMessage = {
  role: "user" | "assistant";
  text: string;
  /** Lượt đã kết thúc (turn_end): mảnh transcript sau đó mở bong bóng mới. */
  done?: boolean;
  messageId?: string;
  citations?: { ten: string; url: string | null }[];
  rating?: -1 | 0 | 1;
};

type Session = {
  ctx: AudioContext;
  player: PcmPlayer;
  capture: MicCapture | null;
  conn: LiveConnection | null;
  /** conversationId nhận từ `ready` (fallback từ server không mang id). */
  conversationId: string | null;
  stopped: boolean;
  /** Listener visibilitychange của chính phiên này (gỡ khi dừng). */
  onVisibility: () => void;
};

export function VoiceView(props: {
  apiBase: string;
  conversationId: string | null;
  onConversationId(id: string): void;
  /** Chuyển sang tab Chat; `notice` rỗng nghĩa là không có thông báo. */
  onFallbackToChat(notice: string): void;
  active: boolean;
  deps?: VoiceDeps;
}): JSX.Element {
  const [consent, setConsent] = useState(() => hasVoiceConsent());
  const [phase, setPhase] = useState<Phase>("idle");
  const [messages, setMessagesState] = useState<VoiceMessage[]>([]);
  const messagesRef = useRef(messages);
  const [micError, setMicError] = useState<MicErrorCode | null>(null);
  const [errorText, setErrorText] = useState<string | null>(null);
  const sessionRef = useRef<Session | null>(null);
  const mountedRef = useRef(true);
  const listRef = useRef<HTMLDivElement>(null);
  const propsRef = useRef(props);
  propsRef.current = props;

  const setMessages = (fn: (prev: VoiceMessage[]) => VoiceMessage[]) => {
    const next = fn(messagesRef.current);
    messagesRef.current = next;
    if (mountedRef.current) setMessagesState(next);
  };

  /** Dừng toàn bộ phiên. Idempotent: gọi lại (hoặc qua sự kiện `closed`) không làm gì. */
  function stopSession(s: Session) {
    if (s.stopped) return;
    s.stopped = true;
    if (sessionRef.current === s) sessionRef.current = null;
    document.removeEventListener("visibilitychange", s.onVisibility);
    s.conn?.stop();
    void s.capture?.stop().catch(() => {});
    s.player.clear();
    void s.ctx.close().catch(() => {});
    if (mountedRef.current) setPhase("idle");
  }

  // Unmount (đóng khung, đổi tab) dừng phiên.
  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      if (sessionRef.current) stopSession(sessionRef.current);
    };
  }, []);

  useEffect(() => {
    if (!props.active && sessionRef.current) stopSession(sessionRef.current);
  }, [props.active]);

  useLayoutEffect(() => {
    const el = listRef.current;
    if (el) el.scrollTop = el.scrollHeight;
  }, [messages]);

  function appendTranscript(role: "user" | "assistant", text: string) {
    setMessages((prev) => {
      const last = prev[prev.length - 1];
      if (last && last.role === role && !last.done) {
        return [...prev.slice(0, -1), { ...last, text: last.text + text }];
      }
      return [...prev, { role, text }];
    });
  }

  function handleEvent(s: Session, e: LiveEvent) {
    if (s.stopped) return;
    switch (e.type) {
      case "ready":
        s.conversationId = e.conversationId;
        if (e.conversationId) propsRef.current.onConversationId(e.conversationId);
        setPhase("listening");
        break;
      case "reconnecting":
        setPhase("reconnecting");
        break;
      case "tool_status":
        setPhase(e.state === "start" ? "tool" : "listening");
        break;
      case "transcript_in":
        appendTranscript("user", e.text);
        break;
      case "transcript_out":
        appendTranscript("assistant", e.text);
        break;
      case "citations": {
        const items = e.items.map((c) => ({ ten: c.ten, url: c.url ?? null }));
        setMessages((prev) => {
          const last = prev[prev.length - 1];
          if (last && last.role === "assistant" && !last.done) {
            return [...prev.slice(0, -1), { ...last, citations: items }];
          }
          return [...prev, { role: "assistant", text: "", citations: items }];
        });
        break;
      }
      case "interrupted":
        s.player.clear();
        break;
      case "turn_end":
        setMessages((prev) => {
          const i = prev.length - 1;
          const last = prev[i];
          const next = prev.map((m) => (m.done ? m : { ...m, done: true }));
          if (last && last.role === "assistant" && !last.done && e.messageId) {
            next[i] = { ...next[i]!, messageId: e.messageId };
          }
          return next;
        });
        if (mountedRef.current) setPhase((p) => (p === "tool" ? "listening" : p));
        break;
      case "fallback_to_chat": {
        const id = e.conversationId ?? s.conversationId ?? propsRef.current.conversationId;
        stopSession(s);
        if (id && id !== propsRef.current.conversationId) propsRef.current.onConversationId(id);
        propsRef.current.onFallbackToChat(fallbackNotice(e.reason));
        break;
      }
      case "error":
        stopSession(s);
        if (mountedRef.current) setErrorText(e.title);
        break;
      case "closed":
        stopSession(s);
        break;
    }
  }

  /** Phải chạy đồng bộ trong handler của cú bấm: tạo + resume AudioContext trước mọi await (iOS Safari). */
  function start() {
    if (sessionRef.current) return;
    const deps = propsRef.current.deps ?? defaultDeps;
    setMicError(null);
    setErrorText(null);

    let ctx: AudioContext;
    try {
      ctx = deps.createAudioContext();
    } catch (err) {
      setMicError(err instanceof MicError ? err.code : "khong_ho_tro");
      return;
    }
    void ctx.resume().catch(() => {});

    const s: Session = {
      ctx,
      player: new PcmPlayer(ctx),
      capture: null,
      conn: null,
      conversationId: null,
      stopped: false,
      onVisibility: () => {
        if (document.visibilityState !== "hidden" || s.stopped) return;
        stopSession(s);
        if (mountedRef.current) setErrorText(HIDDEN_TEXT);
      },
    };
    sessionRef.current = s;
    document.addEventListener("visibilitychange", s.onVisibility);
    setPhase("connecting");

    let micPromise: Promise<MicCapture>;
    try {
      micPromise = deps.startMicCapture(ctx, (frame) => s.conn?.sendAudio(frame));
    } catch (err) {
      micPromise = Promise.reject(err);
    }
    micPromise.then(
      (capture) => {
        // Người dùng đã dừng/rời tab trước khi mic sẵn sàng: tắt mic ngay, không mở socket.
        if (s.stopped) {
          void capture.stop().catch(() => {});
          return;
        }
        s.capture = capture;
        const conn = new deps.LiveConnectionImpl({
          apiBase: propsRef.current.apiBase,
          conversationId: propsRef.current.conversationId,
          onEvent: (e) => handleEvent(s, e),
          onAudio: (pcm) => {
            if (!s.stopped) s.player.enqueue(pcm);
          },
        });
        s.conn = conn;
        conn.start();
      },
      (err) => {
        if (s.stopped) return;
        stopSession(s);
        if (mountedRef.current) setMicError(err instanceof MicError ? err.code : "khong_ho_tro");
      },
    );
  }

  function stop() {
    if (sessionRef.current) stopSession(sessionRef.current);
  }

  function acceptConsent() {
    setVoiceConsent();
    setConsent(true);
    start();
  }

  async function rate(index: number, value: 1 | -1) {
    const msg = messagesRef.current[index];
    if (!msg?.messageId) return;
    const previous = msg.rating ?? 0;
    const next: -1 | 0 | 1 = previous === value ? 0 : value;
    const setRating = (r: -1 | 0 | 1) =>
      setMessages((prev) => prev.map((m, i) => (i === index ? { ...m, rating: r } : m)));
    setRating(next);
    try {
      await rateMessage(propsRef.current.apiBase, msg.messageId, next);
    } catch {
      setRating(previous); // không lưu được thì trả lại trạng thái cũ
    }
  }

  const toChat = () => props.onFallbackToChat("");

  if (!consent) {
    return (
      <div class="voice tab-body" data-testid="voice-tab">
        <div class="voice-consent">
          <p>{CONSENT_TEXT}</p>
          <div class="voice-actions">
            <button type="button" class="btn" onClick={acceptConsent}>
              Đồng ý và bắt đầu
            </button>
            <button type="button" class="btn btn-secondary" onClick={toChat}>
              Dùng Chat
            </button>
          </div>
        </div>
      </div>
    );
  }

  const running = phase !== "idle";

  return (
    <div class="voice tab-body" data-testid="voice-tab">
      <div class="messages" ref={listRef} aria-live="polite">
        {messages.map((m, i) =>
          m.role === "user" ? (
            <div class="msg msg-user" key={i}>
              <p class="msg-text">{m.text}</p>
            </div>
          ) : (
            <div class="msg msg-assistant" key={i}>
              {m.text && <p class="msg-text">{m.text}</p>}
              {m.citations && m.citations.length > 0 && <SourceList items={m.citations} />}
              {m.messageId && <RatingButtons rating={m.rating} onRate={(v) => void rate(i, v)} />}
            </div>
          ),
        )}
      </div>
      <div class="voice-controls">
        {micError ? (
          <div class="voice-error" role="alert">
            <p>{MIC_ERROR_TEXT[micError]}</p>
            <button type="button" class="btn" onClick={toChat}>
              Chuyển sang Chat
            </button>
          </div>
        ) : (
          errorText && (
            <p class="voice-error" role="alert">
              {errorText}
            </p>
          )
        )}
        <p class="voice-status" role="status">
          {PHASE_TEXT[phase]}
        </p>
        <button
          type="button"
          class={running ? "mic mic-active" : "mic"}
          aria-label={running ? "Dừng" : "Bắt đầu nói"}
          onClick={running ? stop : start}
        >
          <svg viewBox="0 0 24 24" width="32" height="32" aria-hidden="true">
            {running ? (
              <rect x="6" y="6" width="12" height="12" rx="2" fill="currentColor" />
            ) : (
              <path
                fill="currentColor"
                d="M12 14a3 3 0 0 0 3-3V5a3 3 0 0 0-6 0v6a3 3 0 0 0 3 3zm5-3a5 5 0 0 1-10 0H5a7 7 0 0 0 6 6.9V21h2v-3.1A7 7 0 0 0 19 11h-2z"
              />
            )}
          </svg>
        </button>
      </div>
    </div>
  );
}
