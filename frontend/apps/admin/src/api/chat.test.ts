import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { authStore } from "../auth/authStore";
import { ApiError } from "./client";
import { streamChat, type ChatStreamEvent } from "./chat";

beforeEach(() => {
  authStore.setSession({ accessToken: "tok", expiresAt: new Date(Date.now() + 3600_000).toISOString() });
});
afterEach(() => {
  authStore.clear();
  sessionStorage.clear();
});

function sseResponse(chunks: string[]) {
  const enc = new TextEncoder();
  return new HttpResponse(
    new ReadableStream({
      start(c) {
        for (const ch of chunks) c.enqueue(enc.encode(ch));
        c.close();
      },
    }),
    { headers: { "Content-Type": "text/event-stream" } },
  );
}

const body = { message: "hi", scope: "draft" as const };

describe("streamChat", () => {
  it("Sends_bearer_and_forwards_parsed_events_from_package", async () => {
    let auth: string | null = null;
    server.use(
      http.post("/api/chat", ({ request }) => {
        auth = request.headers.get("Authorization");
        return sseResponse(['event: delta\ndata: {"text":"Xin"}\n\nevent: done\ndata: {"conversationId":"c1","messageId":null}\n\n']);
      }),
    );
    const events: ChatStreamEvent[] = [];
    await streamChat(body, (e) => events.push(e));
    expect(auth).toBe("Bearer tok");
    expect(events).toEqual([
      { type: "delta", text: "Xin" },
      { type: "done", conversationId: "c1", messageId: null },
    ]);
  });

  it("Throws_ApiError_with_server_title_on_403", async () => {
    server.use(http.post("/api/chat", () => HttpResponse.json({ title: "Cần quyền quản trị" }, { status: 403 })));
    const err = await streamChat(body, () => {}).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).status).toBe(403);
    expect((err as ApiError).title).toBe("Cần quyền quản trị");
  });
});
