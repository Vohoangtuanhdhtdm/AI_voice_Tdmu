import { beforeEach, describe, expect, it } from "vitest";
import { LiveConnection, type LiveEvent } from "./LiveConnection";

class MockWebSocket {
  static instances: MockWebSocket[] = [];
  static CONNECTING = 0;
  static OPEN = 1;
  static CLOSING = 2;
  static CLOSED = 3;
  readyState = 0;
  binaryType = "blob";
  sent: (string | ArrayBuffer)[] = [];
  onopen: (() => void) | null = null;
  onmessage: ((e: { data: unknown }) => void) | null = null;
  onclose: ((e: { code: number }) => void) | null = null;
  onerror: (() => void) | null = null;
  constructor(public url: string) {
    MockWebSocket.instances.push(this);
  }
  send(d: string | ArrayBuffer) {
    this.sent.push(d);
  }
  close() {
    this.serverClose(1000);
  }
  open() {
    this.readyState = 1;
    this.onopen?.();
  }
  serverSend(d: object | ArrayBuffer) {
    this.onmessage?.({ data: d instanceof ArrayBuffer ? d : JSON.stringify(d) });
  }
  serverClose(code = 1006) {
    if (this.readyState === 3) return;
    this.readyState = 3;
    this.onclose?.({ code });
  }
  json() {
    return this.sent.filter((s) => typeof s === "string").map((s) => JSON.parse(s as string));
  }
}

const flush = () => new Promise((r) => setTimeout(r, 0));

function setup(opts: { apiBase?: string; conversationId?: string | null } = {}) {
  const events: LiveEvent[] = [];
  const audio: ArrayBuffer[] = [];
  const sleeps: number[] = [];
  const conn = new LiveConnection({
    apiBase: opts.apiBase ?? "http://api.test",
    conversationId: opts.conversationId === undefined ? "c1" : opts.conversationId,
    onEvent: (e) => events.push(e),
    onAudio: (a) => audio.push(a),
    WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
    sleep: async (ms) => {
      sleeps.push(ms);
    },
  });
  return { conn, events, audio, sleeps };
}
const last = () => MockWebSocket.instances[MockWebSocket.instances.length - 1]!;
const ready = (ws: MockWebSocket, id = "c1") => ws.serverSend({ type: "ready", conversationId: id, model: "m" });

describe("LiveConnection", () => {
  beforeEach(() => {
    MockWebSocket.instances = [];
  });

  it("Start_sends_consent_and_conversation_id", () => {
    const { conn } = setup();
    conn.start();
    const ws = last();
    expect(ws.url).toBe("ws://api.test/ws/live");
    expect(ws.binaryType).toBe("arraybuffer");
    ws.open();
    expect(ws.json()[0]).toEqual({ type: "start", conversationId: "c1", consent: true });
  });

  it("Audio_dropped_until_ready_then_sent", () => {
    const { conn } = setup();
    conn.start();
    const ws = last();
    ws.open();
    conn.sendAudio(new ArrayBuffer(4));
    expect(ws.sent.length).toBe(1);
    ready(ws);
    conn.sendAudio(new ArrayBuffer(4));
    expect(ws.sent.length).toBe(2);
    expect(ws.sent[1]).toBeInstanceOf(ArrayBuffer);
  });

  it("Binary_messages_go_to_onAudio", () => {
    const { conn, audio } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ws.serverSend(new ArrayBuffer(8));
    expect(audio.length).toBe(1);
    expect(audio[0]!.byteLength).toBe(8);
  });

  it("Events_are_forwarded_and_resume_handle_is_internal_and_bad_json_ignored", () => {
    const { conn, events } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ws.onmessage?.({ data: "{not json" });
    ready(ws);
    ws.serverSend({ type: "resume_handle", handle: "h1" });
    ws.serverSend({ type: "transcript_in", text: "xin" });
    expect(events.map((e) => e.type)).toEqual(["ready", "transcript_in"]);
  });

  it("Unexpected_close_reconnects_with_resume_handle_and_backoff", async () => {
    const { conn, events, sleeps } = setup({ conversationId: null });
    conn.start();
    const ws = last();
    ws.open();
    expect(ws.json()[0]).toEqual({ type: "start", conversationId: null, consent: true });
    ready(ws, "c9");
    ws.serverSend({ type: "resume_handle", handle: "h1" });
    ws.serverClose();
    await flush();
    expect(events.some((e) => e.type === "reconnecting" && e.attempt === 1)).toBe(true);
    expect(sleeps).toEqual([1000]);
    const ws2 = last();
    expect(ws2).not.toBe(ws);
    ws2.open();
    expect(ws2.json()[0]).toEqual({ type: "start", conversationId: "c9", consent: true, resumeHandle: "h1" });
    // fails before ready: second attempt waits 2000
    ws2.serverClose();
    await flush();
    expect(sleeps).toEqual([1000, 2000]);
    // successful ready resets the counter
    const ws3 = last();
    ws3.open();
    ready(ws3, "c9");
    ws3.serverClose();
    await flush();
    expect(sleeps).toEqual([1000, 2000, 1000]);
  });

  it("Three_failed_reconnects_emit_fallback_to_chat", async () => {
    const { conn, events, sleeps } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ready(ws, "c7");
    ws.serverClose();
    for (let i = 0; i < 3; i++) {
      await flush();
      last().serverClose();
    }
    await flush();
    expect(sleeps).toEqual([1000, 2000, 4000]);
    expect(MockWebSocket.instances.length).toBe(4);
    expect(events.filter((e) => e.type === "fallback_to_chat")).toEqual([
      { type: "fallback_to_chat", reason: "mat_ket_noi", conversationId: "c7" },
    ]);
    expect(events.filter((e) => e.type === "closed").length).toBe(1);
    expect(events[events.length - 1]!.type).toBe("closed");
  });

  it("Stop_does_not_reconnect", async () => {
    const { conn, events } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ready(ws);
    conn.stop();
    conn.stop();
    await flush();
    expect(ws.json().some((m) => m.type === "stop")).toBe(true);
    expect(MockWebSocket.instances.length).toBe(1);
    expect(events.filter((e) => e.type === "closed").length).toBe(1);
  });

  it("Stop_while_connecting_does_not_throw_or_send", () => {
    const { conn, events } = setup();
    conn.start();
    expect(() => conn.stop()).not.toThrow();
    expect(last().sent.length).toBe(0);
    expect(events.filter((e) => e.type === "closed").length).toBe(1);
  });

  it("Stop_during_backoff_opens_no_socket", async () => {
    let release!: () => void;
    const events: LiveEvent[] = [];
    const conn = new LiveConnection({
      apiBase: "http://api.test",
      conversationId: "c1",
      onEvent: (e) => events.push(e),
      onAudio: () => {},
      WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      sleep: () => new Promise<void>((r) => (release = r)),
    });
    conn.start();
    const ws = last();
    ws.open();
    ready(ws);
    ws.serverClose();
    await flush();
    conn.stop();
    release();
    await flush();
    expect(MockWebSocket.instances.length).toBe(1);
    expect(events.filter((e) => e.type === "closed").length).toBe(1);
  });

  it("Audio_dropped_during_reconnect", async () => {
    const { conn } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ready(ws);
    ws.serverClose();
    await flush();
    const ws2 = last();
    ws2.open();
    conn.sendAudio(new ArrayBuffer(4));
    expect(ws2.sent.length).toBe(1);
  });

  it.each([
    [{ type: "fallback_to_chat", reason: "qua_tai" }],
    [{ type: "error", code: "het_thoi_gian", title: "Hết giờ" }],
  ])("Fallback_and_error_close_do_not_reconnect %#", async (frame) => {
    const { conn, events } = setup();
    conn.start();
    const ws = last();
    ws.open();
    ready(ws);
    ws.serverSend(frame);
    ws.serverClose(1000);
    await flush();
    expect(MockWebSocket.instances.length).toBe(1);
    expect(events.map((e) => e.type)).toEqual(["ready", frame.type, "closed"]);
  });

  it("Https_api_uses_wss", () => {
    const { conn } = setup({ apiBase: "https://api.test/" });
    conn.start();
    expect(last().url).toBe("wss://api.test/ws/live");
  });
});
