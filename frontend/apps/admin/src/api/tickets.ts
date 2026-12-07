import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { apiFetch } from "./client";
import type { TicketList, TicketStatus, TicketView } from "./types";

const base = "/api/admin/tickets";
export const TICKET_PAGE_SIZE = 20;

export function useTickets(trangThai: TicketStatus | undefined, page: number) {
  return useQuery({
    queryKey: ["tickets", trangThai ?? null, page],
    queryFn: () => {
      const p = new URLSearchParams();
      if (trangThai) p.set("trangThai", trangThai);
      p.set("page", String(page));
      p.set("pageSize", String(TICKET_PAGE_SIZE));
      return apiFetch<TicketList>(`${base}?${p}`);
    },
  });
}

export function useSetTicketStatus() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, trangThai }: { id: string; trangThai: TicketStatus }) =>
      apiFetch<TicketView>(`${base}/${encodeURIComponent(id)}`, { method: "PATCH", json: { trangThai } }),
    // Ticket hiện cả ở chi tiết hội thoại và cờ "Ticket" ở danh sách hội thoại.
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: ["tickets"] }),
        qc.invalidateQueries({ queryKey: ["conversations"] }),
        qc.invalidateQueries({ queryKey: ["conversation"] }),
      ]),
  });
}
