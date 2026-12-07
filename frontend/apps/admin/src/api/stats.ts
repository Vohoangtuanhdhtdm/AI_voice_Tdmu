import { useQuery } from "@tanstack/react-query";
import { apiFetch } from "./client";

export type DailyCount = { ngay: string; chat: number; live: number };

export type Stats = {
  tu: string;
  den: string;
  tongHoiThoai: number;
  hoiThoaiTheoNgay: DailyCount[];
  tyLeChuyenCanBo: number | null;
  soDanhGiaTot: number;
  soDanhGiaXau: number;
  tyLeDanhGiaXau: number | null;
  chuDeHayHoi: { tool: string; soLan: number }[];
  cauChuaTraLoiDuoc: { conversationId: string; cauHoi: string; taoLuc: string }[];
  phutLiveTrongKhoang: number;
  phutLiveHomNay: number;
  nganSachPhutNgay: number;
};

/** 0.25 → "25%"; null (hoặc không phải số hữu hạn) → "—". */
export function formatRate(v: number | null | undefined): string {
  return v == null || !Number.isFinite(v) ? "—" : `${Math.round(v * 100)}%`;
}

export function useStats(tu?: string, den?: string) {
  return useQuery({
    queryKey: ["stats", tu ?? null, den ?? null],
    queryFn: () => {
      const p = new URLSearchParams();
      if (tu) p.set("tu", tu);
      if (den) p.set("den", den);
      const qs = p.toString();
      return apiFetch<Stats>(`/api/admin/thong-ke${qs ? `?${qs}` : ""}`);
    },
  });
}
