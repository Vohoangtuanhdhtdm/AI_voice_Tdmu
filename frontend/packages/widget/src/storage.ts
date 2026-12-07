// Mọi truy cập storage đều bọc try/catch: widget phải chạy được khi trang chủ/trình duyệt chặn storage.
const CONVERSATION_KEY = "tdmu-advisor:conversation";
const VOICE_CONSENT_KEY = "tdmu-advisor:voice-consent";

export function getConversationId(): string | null {
  try {
    return window.sessionStorage.getItem(CONVERSATION_KEY);
  } catch {
    return null;
  }
}

export function setConversationId(id: string): void {
  try {
    window.sessionStorage.setItem(CONVERSATION_KEY, id);
  } catch {
    // bỏ qua: storage bị chặn
  }
}

export function hasVoiceConsent(): boolean {
  try {
    return window.localStorage.getItem(VOICE_CONSENT_KEY) !== null;
  } catch {
    return false;
  }
}

export function setVoiceConsent(): void {
  try {
    window.localStorage.setItem(VOICE_CONSENT_KEY, new Date().toISOString());
  } catch {
    // bỏ qua: storage bị chặn
  }
}
