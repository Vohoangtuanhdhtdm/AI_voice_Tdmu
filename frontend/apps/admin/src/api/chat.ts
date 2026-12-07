import { readChatStream, type ChatStreamEvent } from "@tdmu/chat-sse";
import { apiRequest } from "./client";

export type { ChatStreamEvent };
export type ChatScope = "draft" | "published";

export async function streamChat(
  body: { conversationId?: string; message: string; scope: ChatScope },
  onEvent: (e: ChatStreamEvent) => void,
  signal?: AbortSignal,
): Promise<void> {
  // apiRequest gắn Bearer, ném ApiError cho non-2xx và xử lý 401 như apiFetch.
  const res = await apiRequest("/api/chat", { method: "POST", json: body, signal });
  if (!res.body) return;
  await readChatStream(res.body, onEvent, signal);
}
