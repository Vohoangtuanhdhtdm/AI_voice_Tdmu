import { useCallback, useState } from "preact/hooks";
import type { JSX } from "preact";
import { ChatView, type ChatMessage } from "./chat/ChatView";
import { VoiceView, type VoiceDeps } from "./voice/VoiceView";
import { getConversationId, setConversationId as storeConversationId } from "./storage";

export type WidgetTab = "chat" | "voice";

const FOOTER_TEXT = "Trợ lý AI có thể sai sót. Thông tin chính thức xem tại website của Trường.";

export function Widget(props: {
  apiBase: string;
  /** Test seam: chuyển nguyên cho tab Nói. Mặc định dùng phụ thuộc thật. */
  voiceDeps?: VoiceDeps;
}): JSX.Element {
  const [open, setOpen] = useState(false);
  const [tab, setTab] = useState<WidgetTab>("chat");
  const [conversationId, setConversationIdState] = useState<string | null>(() => getConversationId());

  // Lịch sử chat giữ ở đây để sống qua chuyển tab và đóng/mở khung (ChatView bị unmount).
  const [chatMessages, setChatMessages] = useState<ChatMessage[]>([]);
  // Thông báo khi tab Nói chuyển sang Chat: chỉ hiển thị, không phải tin nhắn.
  const [chatNotice, setChatNotice] = useState<string | null>(null);

  const onConversationId = useCallback((id: string) => {
    setConversationIdState(id);
    storeConversationId(id);
  }, []);

  // Phiên nói đã tự dừng trước khi gọi; đổi tab làm VoiceView unmount.
  const onFallbackToChat = useCallback((notice: string) => {
    setChatNotice(notice || null);
    setTab("chat");
  }, []);

  const selectTab = (next: WidgetTab) => {
    if (next === "voice") setChatNotice(null);
    setTab(next);
  };

  if (!open) {
    return (
      <button type="button" class="launcher" aria-label="Mở trợ lý tuyển sinh" onClick={() => setOpen(true)}>
        <svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true">
          <path
            fill="currentColor"
            d="M12 3C6.5 3 2 6.8 2 11.5c0 2.3 1.1 4.4 2.9 6L4 21l4.2-1.9c1.2.4 2.5.6 3.8.6 5.5 0 10-3.8 10-8.5S17.5 3 12 3z"
          />
        </svg>
      </button>
    );
  }

  return (
    <div class="panel" role="dialog" aria-label="Trợ lý tuyển sinh TDMU">
      <header class="header">
        <span class="title">Trợ lý tuyển sinh TDMU</span>
        <button type="button" class="close" aria-label="Đóng" onClick={() => setOpen(false)}>
          ×
        </button>
      </header>
      <div class="tabs" role="tablist">
        <TabButton id="chat" label="Chat" current={tab} onSelect={selectTab} />
        <TabButton id="voice" label="Nói" current={tab} onSelect={selectTab} />
      </div>
      <div class="body" role="tabpanel" id={`tdmu-panel-${tab}`} aria-labelledby={`tdmu-tab-${tab}`}>
        {tab === "chat" ? (
          <ChatView
            apiBase={props.apiBase}
            conversationId={conversationId}
            onConversationId={onConversationId}
            seed={chatMessages}
            onMessagesChange={setChatMessages}
            notice={chatNotice}
          />
        ) : (
          <VoiceView
            apiBase={props.apiBase}
            conversationId={conversationId}
            onConversationId={onConversationId}
            onFallbackToChat={onFallbackToChat}
            active={open && tab === "voice"}
            deps={props.voiceDeps}
          />
        )}
      </div>
      <footer class="footer">{FOOTER_TEXT}</footer>
    </div>
  );
}

function TabButton(props: { id: WidgetTab; label: string; current: WidgetTab; onSelect(tab: WidgetTab): void }) {
  const selected = props.current === props.id;
  return (
    <button
      type="button"
      role="tab"
      id={`tdmu-tab-${props.id}`}
      aria-selected={selected ? "true" : "false"}
      aria-controls={`tdmu-panel-${props.id}`}
      class={selected ? "tab tab-active" : "tab"}
      onClick={() => props.onSelect(props.id)}
    >
      {props.label}
    </button>
  );
}
