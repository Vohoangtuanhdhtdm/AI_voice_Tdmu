import { readChatStream, type ChatStreamEvent } from "@tdmu/chat-sse";

export type { ChatStreamEvent };

export const NETWORK_ERROR_TEXT = "Không kết nối được máy chủ, bạn thử lại sau nhé.";

/** Gửi câu hỏi và đọc luồng SSE. Ném Error khi lỗi mạng hoặc non-2xx; abort thì trả về êm. */
export async function streamChat(
  apiBase: string,
  body: { conversationId?: string; message: string },
  onEvent: (e: ChatStreamEvent) => void,
  signal?: AbortSignal,
): Promise<void> {
  const res = await fetch(`${apiBase}/api/chat`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "text/event-stream" },
    body: JSON.stringify(body),
    signal,
  });
  if (!res.ok) throw new Error(NETWORK_ERROR_TEXT);
  if (!res.body) return;
  await readChatStream(res.body, onEvent, signal);
}

/** Tạo yêu cầu gặp cán bộ tư vấn. Ném Error(title) khi !ok, Error(NETWORK_ERROR_TEXT) khi lỗi mạng. */
export async function createTicket(
  apiBase: string,
  body: { conversationId?: string | null; hoTen: string; lienHe: string; lyDo?: string },
): Promise<void> {
  const payload: Record<string, string> = { hoTen: body.hoTen, lienHe: body.lienHe };
  if (body.conversationId) payload.conversationId = body.conversationId;
  if (body.lyDo) payload.lyDo = body.lyDo;
  let res: Response;
  try {
    res = await fetch(`${apiBase}/api/tickets`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    });
  } catch {
    throw new Error(NETWORK_ERROR_TEXT);
  }
  if (!res.ok) throw new Error(await problemTitle(res));
}

export async function rateMessage(apiBase: string, messageId: string, giaTri: -1 | 0 | 1): Promise<void> {
  const res = await fetch(`${apiBase}/api/messages/${encodeURIComponent(messageId)}/danh-gia`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ giaTri }),
  });
  if (!res.ok) throw new Error(await problemTitle(res));
}

async function problemTitle(res: Response): Promise<string> {
  try {
    const d = (await res.json()) as { title?: unknown };
    if (typeof d?.title === "string" && d.title.trim() !== "") return d.title;
  } catch {
    // body không phải JSON
  }
  return NETWORK_ERROR_TEXT;
}
