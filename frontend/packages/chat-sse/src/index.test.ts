import { describe, expect, it } from "vitest";
import { readChatStream, type ChatStreamEvent } from "./index";

const enc = new TextEncoder();

function streamOf(chunks: (string | Uint8Array)[]) {
  return new ReadableStream<Uint8Array>({
    start(c) {
      for (const ch of chunks) c.enqueue(typeof ch === "string" ? enc.encode(ch) : ch);
      c.close();
    },
  });
}

async function collect(chunks: (string | Uint8Array)[]) {
  const events: ChatStreamEvent[] = [];
  await readChatStream(streamOf(chunks), (e) => events.push(e));
  return events;
}

describe("readChatStream", () => {
  it("Splits_events_across_chunks_and_crlf", async () => {
    const full =
      'event: delta\ndata: {"text":"Xin "}\n\n' +
      'event: tool_status\ndata: {"name":"tra_diem_chuan","state":"start"}\n\n' +
      'event: delta\ndata: {"text":"chào"}\n\n' +
      'event: citations\ndata: {"items":[{"ten":"Đề án","url":null}]}\n\n' +
      'event: done\ndata: {"conversationId":"c1","messageId":null}\n\n';
    const bytes = enc.encode(full);
    const parts: Uint8Array[] = [];
    for (let i = 0; i < bytes.length; i += 7) parts.push(bytes.slice(i, i + 7)); // cắt giữa ký tự nhiều byte
    expect(await collect(parts)).toEqual([
      { type: "delta", text: "Xin " },
      { type: "tool_status", name: "tra_diem_chuan", state: "start" },
      { type: "delta", text: "chào" },
      { type: "citations", items: [{ ten: "Đề án", url: null }] },
      { type: "done", conversationId: "c1", messageId: null },
    ]);

    // CRLF, kèm "\r" cuối một mảnh và "\n" ở mảnh sau: là một "\r\n", không phải dòng trống.
    expect(await collect(['event: delta\r', '\ndata: {"text":"x"}\r', '\n\r', '\n'])).toEqual([
      { type: "delta", text: "x" },
    ]);

    // CRLF và khối cuối không có dòng trống kết thúc.
    expect(
      await collect(['event: delta\r\ndata: {"text":"a"}\r\n\r\nevent: error\r\ndata: {"title":"Lỗi"}']),
    ).toEqual([
      { type: "delta", text: "a" },
      { type: "error", title: "Lỗi" },
    ]);
  });

  it("Ignores_unknown_and_malformed_blocks", async () => {
    expect(
      await collect([
        'event: mystery\ndata: {"text":"z"}\n\n',
        "event: delta\ndata: {not json\n\n",
        "event: delta\n\n",
        'event: delta\ndata: {"foo":1}\n\n',
        'event: delta\ndata: {"text":5}\n\n',
        'event: delta\ndata: {"type":"error","title":"x","text":"ok"}\n\n',
      ]),
    ).toEqual([{ type: "delta", text: "ok" }]);
  });

  it("Parses_done_with_null_ids", async () => {
    expect(
      await collect([
        'event: done\ndata: {"conversationId":null,"messageId":null}\n\n',
        'event: done\ndata: {"conversationId":5}\n\n',
      ]),
    ).toEqual([
      { type: "done", conversationId: null, messageId: null },
      { type: "done", conversationId: null, messageId: null },
    ]);
  });

  it("Abort_cancels_reader", async () => {
    let cancelled = false;
    const body = new ReadableStream<Uint8Array>({
      start(c) {
        c.enqueue(enc.encode('event: delta\ndata: {"text":"a"}\n\n'));
      },
      cancel() {
        cancelled = true;
      },
    });
    const ac = new AbortController();
    const events: ChatStreamEvent[] = [];
    await readChatStream(
      body,
      (e) => {
        events.push(e);
        ac.abort();
      },
      ac.signal,
    );
    expect(events).toEqual([{ type: "delta", text: "a" }]);
    expect(cancelled).toBe(true);
  });
});
