import { useQuery } from "@tanstack/react-query";
import { apiFetch } from "./client";
import type { ConversationDetail, ConversationList } from "./types";

export type ConversationFilter = {
  tu?: string;
  den?: string;
  kenh?: "chat" | "live";
  danhGiaXau?: boolean;
  khongTimThay?: boolean;
};

const base = "/api/admin/conversations";

export function useConversations(filter: ConversationFilter, page: number, pageSize: number) {
  return useQuery({
    queryKey: ["conversations", filter, page],
    queryFn: () => {
      const p = new URLSearchParams();
      if (filter.tu) p.set("tu", filter.tu);
      if (filter.den) p.set("den", filter.den);
      if (filter.kenh) p.set("kenh", filter.kenh);
      if (filter.danhGiaXau) p.set("danhGiaXau", "true");
      if (filter.khongTimThay) p.set("khongTimThay", "true");
      p.set("page", String(page));
      p.set("pageSize", String(pageSize));
      return apiFetch<ConversationList>(`${base}?${p}`);
    },
  });
}

export function useConversation(id: string) {
  return useQuery({
    queryKey: ["conversation", id],
    queryFn: () => apiFetch<ConversationDetail>(`${base}/${encodeURIComponent(id)}`),
  });
}
