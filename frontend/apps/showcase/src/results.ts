export interface EvalResult {
  ngay: string;
  cauHinh: string;
  moTa?: string;
  chiSo: Partial<Record<MetricKey, number>>;
}

export type MetricKey =
  | "tyLeDung"
  | "tyLeGoiToolDung"
  | "soCauSaiSoLieu"
  | "tyLeTuChoiDung"
  | "wer"
  | "latencyP50Ms"
  | "latencyP95Ms"
  | "sus";

export interface Metric {
  key: MetricKey;
  label: string;
  /** Mục tiêu hiển thị (spec 1.2). */
  target: string;
  dat: (v: number) => boolean;
  format: (v: number) => string;
}

const pct = (v: number) => `${Math.round(v * 1000) / 10}%`;
const ms = (v: number) => `${Math.round(v)} ms`;

export const METRICS: Metric[] = [
  { key: "tyLeDung", label: "Tỉ lệ trả lời đúng", target: "≥ 85%", dat: (v) => v >= 0.85, format: pct },
  { key: "tyLeGoiToolDung", label: "Tỉ lệ gọi tool đúng", target: "≥ 95%", dat: (v) => v >= 0.95, format: pct },
  { key: "soCauSaiSoLieu", label: "Số câu sai số liệu", target: "= 0", dat: (v) => v === 0, format: (v) => String(v) },
  { key: "tyLeTuChoiDung", label: "Tỉ lệ từ chối đúng", target: "≥ 90%", dat: (v) => v >= 0.9, format: pct },
  { key: "wer", label: "WER (lỗi nhận dạng giọng nói)", target: "< 15%", dat: (v) => v < 0.15, format: pct },
  { key: "latencyP50Ms", label: "Độ trễ trung vị (p50)", target: "< 2000 ms", dat: (v) => v < 2000, format: ms },
  { key: "latencyP95Ms", label: "Độ trễ p95", target: "< 3500 ms", dat: (v) => v < 3500, format: ms },
  { key: "sus", label: "SUS (khả năng sử dụng)", target: "≥ 70", dat: (v) => v >= 70, format: (v) => String(Math.round(v * 10) / 10) },
];

/** "2026-12-02" -> "02/12/2026"; giá trị không đúng dạng ISO giữ nguyên. */
export function formatNgay(ngay: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(ngay);
  return m ? `${m[3]}/${m[2]}/${m[1]}` : ngay;
}

export function parseResult(json: unknown): EvalResult | null {
  if (typeof json !== "object" || json === null || Array.isArray(json)) return null;
  const o = json as Record<string, unknown>;
  if (typeof o.ngay !== "string" || !o.ngay) return null;
  if (typeof o.cauHinh !== "string" || !o.cauHinh) return null;
  if (typeof o.chiSo !== "object" || o.chiSo === null || Array.isArray(o.chiSo)) return null;
  const raw = o.chiSo as Record<string, unknown>;
  const chiSo: EvalResult["chiSo"] = {};
  for (const m of METRICS) {
    const v = raw[m.key];
    if (typeof v === "number" && Number.isFinite(v)) chiSo[m.key] = v;
  }
  const r: EvalResult = { ngay: o.ngay, cauHinh: o.cauHinh, chiSo };
  if (typeof o.moTa === "string") r.moTa = o.moTa;
  return r;
}

// Đường dẫn tương đối gốc site; môi trường test cần URL tuyệt đối.
const defaultFetch: typeof fetch = (input, init) => {
  const url = typeof input === "string" && input.startsWith("/") ? new URL(input, window.location.origin).href : input;
  return fetch(url, init);
};

export async function loadResults(fetchFn: typeof fetch = defaultFetch): Promise<EvalResult[]> {
  const res = await fetchFn("/results/index.json");
  if (!res.ok) throw new Error(`Lỗi tải danh sách kết quả (${res.status})`);
  const names: unknown = await res.json();
  if (!Array.isArray(names)) throw new Error("index.json không hợp lệ");
  const loaded = await Promise.all(
    names
      .filter((n): n is string => typeof n === "string")
      .map(async (n) => {
        try {
          const r = await fetchFn(`/results/${encodeURIComponent(n)}`);
          if (!r.ok) return null;
          return parseResult(await r.json());
        } catch {
          return null;
        }
      }),
  );
  return loaded.filter((r): r is EvalResult => r !== null).sort((a, b) => b.ngay.localeCompare(a.ngay));
}
