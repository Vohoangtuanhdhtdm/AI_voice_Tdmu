export type LiveEvent =
  | { type: "ready"; conversationId: string; model: string }
  | { type: "transcript_in" | "transcript_out"; text: string }
  | { type: "tool_status"; name: string; state: "start" | "end" }
  | { type: "citations"; items: { ten: string; url: string | null }[] }
  | { type: "interrupted" }
  | { type: "turn_end"; messageId: string }
  /** `conversationId` chỉ có khi client tự chuyển sang chat (mat_ket_noi). */
  | { type: "fallback_to_chat"; reason: string; conversationId?: string | null }
  | { type: "error"; code: string; title: string }
  | { type: "reconnecting"; attempt: number }
  | { type: "closed" };

export interface LiveConnectionOptions {
  apiBase: string;
  conversationId: string | null;
  onEvent(e: LiveEvent): void;
  onAudio(pcm24k: ArrayBuffer): void;
  WebSocketImpl?: typeof WebSocket;
  sleep?: (ms: number) => Promise<void>;
}

const BACKOFF_MS = [1000, 2000, 4000];
const OPEN = 1;

const defaultSleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms));

/** Client của `/ws/live`: nối lại bằng resumeHandle, tối đa 3 lần mỗi lần rớt. */
export class LiveConnection {
  private ws: WebSocket | null = null;
  private ready = false;
  private stopped = false;
  private finished = false;
  private attempt = 0;
  private resumeHandle: string | null = null;
  private conversationId: string | null;

  constructor(private readonly opts: LiveConnectionOptions) {
    this.conversationId = opts.conversationId;
  }

  start(): void {
    if (this.stopped || this.ws) return;
    this.open();
  }

  sendAudio(pcm16k: ArrayBuffer): void {
    if (this.ws && this.ready && this.ws.readyState === OPEN) this.ws.send(pcm16k);
  }

  stop(): void {
    if (this.stopped) return;
    this.stopped = true;
    this.closeSocket(true);
    this.finish();
  }

  private url(): string {
    return this.opts.apiBase.replace(/\/+$/, "").replace(/^http/, "ws") + "/ws/live";
  }

  private open(): void {
    const Impl = this.opts.WebSocketImpl ?? WebSocket;
    const ws = new Impl(this.url());
    ws.binaryType = "arraybuffer";
    this.ws = ws;
    this.ready = false;
    const current = () => this.ws === ws && !this.stopped;
    ws.onopen = () => {
      if (!current()) return;
      const msg: Record<string, unknown> = {
        type: "start",
        conversationId: this.conversationId,
        consent: true,
      };
      if (this.resumeHandle) msg.resumeHandle = this.resumeHandle;
      ws.send(JSON.stringify(msg));
    };
    ws.onmessage = (e: MessageEvent) => {
      if (!current()) return;
      if (typeof e.data === "string") this.onText(e.data);
      else if (e.data instanceof ArrayBuffer) this.opts.onAudio(e.data);
    };
    ws.onclose = () => {
      if (this.ws !== ws) return;
      this.ws = null;
      this.ready = false;
      if (!this.stopped) void this.reconnect();
    };
  }

  private onText(text: string): void {
    let m: any;
    try {
      m = JSON.parse(text);
    } catch {
      return;
    }
    if (!m || typeof m !== "object") return;
    switch (m.type) {
      case "ready":
        this.ready = true;
        this.attempt = 0;
        this.conversationId = m.conversationId ?? this.conversationId;
        this.opts.onEvent({ type: "ready", conversationId: m.conversationId, model: m.model });
        break;
      case "resume_handle":
        if (typeof m.handle === "string") this.resumeHandle = m.handle;
        break;
      case "transcript_in":
      case "transcript_out":
        this.opts.onEvent({ type: m.type, text: m.text });
        break;
      case "tool_status":
        this.opts.onEvent({ type: "tool_status", name: m.name, state: m.state });
        break;
      case "citations":
        this.opts.onEvent({ type: "citations", items: Array.isArray(m.items) ? m.items : [] });
        break;
      case "interrupted":
        this.opts.onEvent({ type: "interrupted" });
        break;
      case "turn_end":
        this.opts.onEvent({ type: "turn_end", messageId: m.messageId });
        break;
      case "fallback_to_chat":
        this.terminal({ type: "fallback_to_chat", reason: m.reason });
        break;
      case "error":
        this.terminal({ type: "error", code: m.code, title: m.title });
        break;
    }
  }

  /** Server đóng sau fallback/error: phát sự kiện, không nối lại. */
  private terminal(e: LiveEvent): void {
    this.opts.onEvent(e);
    this.stopped = true;
    this.closeSocket(false);
    this.finish();
  }

  private async reconnect(): Promise<void> {
    if (this.attempt >= BACKOFF_MS.length) {
      this.stopped = true;
      this.opts.onEvent({ type: "fallback_to_chat", reason: "mat_ket_noi", conversationId: this.conversationId });
      this.finish();
      return;
    }
    const wait = BACKOFF_MS[this.attempt]!;
    this.attempt++;
    this.opts.onEvent({ type: "reconnecting", attempt: this.attempt });
    await (this.opts.sleep ?? defaultSleep)(wait);
    if (this.stopped) return;
    this.open();
  }

  private closeSocket(sendStop: boolean): void {
    const ws = this.ws;
    this.ws = null;
    this.ready = false;
    if (!ws) return;
    try {
      if (sendStop && ws.readyState === OPEN) ws.send(JSON.stringify({ type: "stop" }));
      ws.close();
    } catch {
      /* socket đã đóng */
    }
  }

  private finish(): void {
    if (this.finished) return;
    this.finished = true;
    this.opts.onEvent({ type: "closed" });
  }
}
