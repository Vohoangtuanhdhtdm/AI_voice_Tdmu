import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import type { JSX } from "preact";
import { NETWORK_ERROR_TEXT, rateMessage, streamChat, type ChatStreamEvent } from "../api";
import { TicketForm } from "./TicketForm";
import { isSafeHttpUrl } from "./safeUrl";

export type ChatMessage = {
  role: "user" | "assistant";
  text: string;
  messageId?: string;
  citations?: { ten: string; url: string | null }[];
  error?: boolean;
  /** Đánh giá hiện tại của người dùng (chỉ tin trợ lý có messageId). */
  rating?: -1 | 0 | 1;
};

export const MAX_MESSAGE_CHARS = 1000;
const SUGGESTIONS = [
  "Điểm chuẩn ngành Công nghệ thông tin năm nay?",
  "Học phí một năm khoảng bao nhiêu?",
  "Ngành Luật xét tổ hợp nào?",
  "Khi nào hết hạn đăng ký xét tuyển?",
];
const TICKET_BUTTON = "Gặp cán bộ tư vấn";

export function ChatView(props: {
  apiBase: string;
  conversationId: string | null;
  onConversationId(id: string): void;
  /** Lịch sử ban đầu (Widget giữ lịch sử để sống qua chuyển tab và đóng/mở khung). */
  seed?: ChatMessage[];
  /** Báo lịch sử mới cho Widget sau mỗi thay đổi. */
  onMessagesChange?(messages: ChatMessage[]): void;
  /** Thông báo hệ thống (vd. lý do chuyển từ tab Nói). Chỉ hiển thị, không bao giờ gửi lên server. */
  notice?: string | null;
}): JSX.Element {
  const [messages, setMessagesState] = useState<ChatMessage[]>(() => props.seed ?? []);
  // Nguồn sự thật đồng bộ: báo Widget ngay trong lúc cập nhật, không đợi effect
  // (effect chưa chạy sẽ bị bỏ nếu người dùng chuyển tab ngay sau một delta).
  const messagesRef = useRef(messages);
  const [input, setInput] = useState("");
  const [busy, setBusy] = useState(false);
  const [toolActive, setToolActive] = useState(false);
  const [ticketOpen, setTicketOpen] = useState(false);
  const abortRef = useRef<AbortController | null>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const propsRef = useRef(props);
  propsRef.current = props;

  const setMessages = (fn: (prev: ChatMessage[]) => ChatMessage[]) => {
    const next = fn(messagesRef.current);
    messagesRef.current = next;
    setMessagesState(next);
    propsRef.current.onMessagesChange?.(next);
  };

  // Rời tab/đóng khung khi đang trả lời: dừng luồng, phần đã nhận vẫn nằm trong lịch sử ở Widget.
  useEffect(() => () => abortRef.current?.abort(), []);

  useLayoutEffect(() => {
    const el = listRef.current;
    if (el) el.scrollTop = el.scrollHeight;
  }, [messages, toolActive]);

  const tooLong = input.length > MAX_MESSAGE_CHARS;
  const canSend = !busy && !tooLong && input.trim() !== "";

  async function send(text: string) {
    const message = text.trim();
    if (busy || abortRef.current || message === "" || message.length > MAX_MESSAGE_CHARS) return;
    const ac = new AbortController();
    abortRef.current = ac;
    const index = messagesRef.current.length + 1;
    setMessages((prev) => [...prev, { role: "user", text: message }, { role: "assistant", text: "" }]);
    setInput("");
    setBusy(true);
    setToolActive(false);

    const patch = (fn: (m: ChatMessage) => ChatMessage) =>
      setMessages((prev) => prev.map((m, i) => (i === index ? fn(m) : m)));
    const fail = (text: string) => patch((m) => ({ ...m, text: m.text ? `${m.text}\n\n${text}` : text, error: true }));

    const onEvent = (e: ChatStreamEvent) => {
      switch (e.type) {
        case "delta":
          patch((m) => ({ ...m, text: m.text + e.text }));
          break;
        case "tool_status":
          setToolActive(e.state === "start");
          break;
        case "citations":
          patch((m) => ({ ...m, citations: e.items.map((c) => ({ ten: c.ten, url: c.url ?? null })) }));
          break;
        case "done":
          setToolActive(false);
          if (e.messageId) patch((m) => ({ ...m, messageId: e.messageId ?? undefined }));
          if (e.conversationId) propsRef.current.onConversationId(e.conversationId);
          break;
        case "error":
          setToolActive(false);
          fail(e.title);
          break;
      }
    };

    const conversationId = propsRef.current.conversationId;
    try {
      await streamChat(
        propsRef.current.apiBase,
        conversationId ? { conversationId, message } : { message },
        onEvent,
        ac.signal,
      );
    } catch {
      if (!ac.signal.aborted) fail(NETWORK_ERROR_TEXT);
    } finally {
      if (abortRef.current === ac) abortRef.current = null;
      setBusy(false);
      setToolActive(false);
    }
  }

  function stop() {
    abortRef.current?.abort();
  }

  function rate(index: number, value: 1 | -1) {
    return toggleRating(propsRef.current.apiBase, messagesRef.current[index], value, (r) =>
      setMessages((prev) => prev.map((m, i) => (i === index ? { ...m, rating: r } : m))),
    );
  }

  function onKeyDown(e: JSX.TargetedKeyboardEvent<HTMLTextAreaElement>) {
    if (e.key === "Enter" && !e.shiftKey && !e.isComposing) {
      e.preventDefault();
      if (canSend) void send(input);
    }
  }

  const lastIndex = messages.length - 1;

  return (
    <div class="chat tab-body" data-testid="chat-tab">
      <div class="messages" ref={listRef} aria-live="polite">
        {props.notice && (
          <p class="notice" role="status">
            {props.notice}
          </p>
        )}
        {messages.length === 0 && (
          <div class="suggestions">
            <p class="suggestions-title">Bạn có thể hỏi:</p>
            {SUGGESTIONS.map((s) => (
              <button type="button" class="suggestion" key={s} onClick={() => void send(s)}>
                {s}
              </button>
            ))}
          </div>
        )}
        {messages.map((m, i) => (
          <MessageBubble
            key={i}
            message={m}
            streaming={busy && i === lastIndex}
            onRate={(v) => void rate(i, v)}
            onTicket={() => setTicketOpen(true)}
          />
        ))}
        {busy && toolActive && (
          <p class="tool-status" role="status">
            Đang tra cứu…
          </p>
        )}
      </div>

      {ticketOpen ? (
        <TicketForm
          apiBase={props.apiBase}
          conversationId={props.conversationId}
          onClose={() => setTicketOpen(false)}
        />
      ) : (
        <>
          <div class="composer">
            <textarea
              aria-label="Nhập câu hỏi"
              placeholder="Nhập câu hỏi của bạn…"
              rows={2}
              value={input}
              onInput={(e) => setInput(e.currentTarget.value)}
              onKeyDown={onKeyDown}
            />
            <div class="composer-row">
              <span class={tooLong ? "counter counter-over" : "counter"}>
                {input.length}/{MAX_MESSAGE_CHARS}
              </span>
              {busy ? (
                <button type="button" class="btn btn-secondary" onClick={stop}>
                  Dừng
                </button>
              ) : (
                <button type="button" class="btn" disabled={!canSend} onClick={() => void send(input)}>
                  Gửi
                </button>
              )}
            </div>
          </div>
          <button type="button" class="ticket-link" onClick={() => setTicketOpen(true)}>
            {TICKET_BUTTON}
          </button>
        </>
      )}
    </div>
  );
}

function MessageBubble(props: {
  message: ChatMessage;
  streaming: boolean;
  onRate(value: 1 | -1): void;
  onTicket(): void;
}) {
  const m = props.message;
  if (m.role === "user") {
    return (
      <div class="msg msg-user">
        <p class="msg-text">{m.text}</p>
      </div>
    );
  }
  const text = m.text || (props.streaming ? "…" : "Đã dừng.");
  return (
    <div class={m.error ? "msg msg-assistant msg-error" : "msg msg-assistant"}>
      <p class="msg-text">{text}</p>
      {m.citations && m.citations.length > 0 && <SourceList items={m.citations} />}
      {m.error && (
        <button type="button" class="btn btn-small" onClick={props.onTicket}>
          {TICKET_BUTTON}
        </button>
      )}
      {m.messageId && <RatingButtons rating={m.rating} onRate={props.onRate} />}
    </div>
  );
}

/** Thẻ nguồn dưới câu trả lời (dùng chung cho tab Chat và tab Nói). */
export function SourceList(props: { items: { ten: string; url: string | null }[] }) {
  return (
    <ul class="sources" aria-label="Nguồn">
      {props.items.map((c, i) => (
        <li class="source" key={i}>
          {isSafeHttpUrl(c.url) ? (
            <a href={c.url} target="_blank" rel="noopener">
              {c.ten}
            </a>
          ) : (
            <span>{c.ten}</span>
          )}
        </li>
      ))}
    </ul>
  );
}

/**
 * Bật/tắt đánh giá một tin trợ lý (dùng chung cho tab Chat và tab Nói):
 * bấm lại cùng giá trị thì về 0, cập nhật lạc quan, lỗi thì trả lại giá trị cũ.
 */
export async function toggleRating(
  apiBase: string,
  msg: { messageId?: string; rating?: -1 | 0 | 1 } | undefined,
  value: 1 | -1,
  setRating: (r: -1 | 0 | 1) => void,
): Promise<void> {
  if (!msg?.messageId) return;
  const previous = msg.rating ?? 0;
  const next: -1 | 0 | 1 = previous === value ? 0 : value;
  setRating(next);
  try {
    await rateMessage(apiBase, msg.messageId, next);
  } catch {
    setRating(previous); // không lưu được thì trả lại trạng thái cũ
  }
}

/** Nút 👍/👎 (dùng chung cho tab Chat và tab Nói). */
export function RatingButtons(props: { rating?: -1 | 0 | 1; onRate(value: 1 | -1): void }) {
  return (
    <div class="rating">
      <button
        type="button"
        class="rate"
        aria-label="Hữu ích"
        aria-pressed={props.rating === 1 ? "true" : "false"}
        onClick={() => props.onRate(1)}
      >
        👍
      </button>
      <button
        type="button"
        class="rate"
        aria-label="Không hữu ích"
        aria-pressed={props.rating === -1 ? "true" : "false"}
        onClick={() => props.onRate(-1)}
      >
        👎
      </button>
    </div>
  );
}
