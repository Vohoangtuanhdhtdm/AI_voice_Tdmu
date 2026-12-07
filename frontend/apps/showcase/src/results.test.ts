import { describe, expect, it } from "vitest";
import { METRICS, loadResults, parseResult } from "./results";

const m = (key: string) => METRICS.find((x) => x.key === key)!;
const ok = (ngay: string, cauHinh: string) => ({ ngay, cauHinh, chiSo: { tyLeDung: 0.9 } });
const res = (body: unknown, status = 200) => new Response(typeof body === "string" ? body : JSON.stringify(body), { status });

describe("parseResult", () => {
  it("accepts a valid object", () => {
    expect(parseResult(ok("2026-12-01", "a"))).toEqual(ok("2026-12-01", "a"));
  });
  it("returns null when ngay, cauHinh or chiSo is missing", () => {
    expect(parseResult({ cauHinh: "a", chiSo: {} })).toBeNull();
    expect(parseResult({ ngay: "2026-12-01", chiSo: {} })).toBeNull();
    expect(parseResult({ ngay: "2026-12-01", cauHinh: "a" })).toBeNull();
  });
  it("returns null when chiSo is not an object", () => {
    for (const chiSo of ["x", [1], null, 5]) {
      expect(parseResult({ ngay: "2026-12-01", cauHinh: "a", chiSo })).toBeNull();
    }
  });
  it("returns null for empty ngay or cauHinh", () => {
    expect(parseResult({ ngay: "", cauHinh: "a", chiSo: {} })).toBeNull();
    expect(parseResult({ ngay: "2026-12-01", cauHinh: "", chiSo: {} })).toBeNull();
  });
  it("drops non-numeric, NaN and Infinity metric values", () => {
    const r = parseResult({
      ngay: "2026-12-01",
      cauHinh: "a",
      chiSo: { tyLeDung: "0.9", wer: Number.NaN, sus: Infinity, latencyP50Ms: null, latencyP95Ms: 3000, khac: 1 },
    });
    expect(r?.chiSo).toEqual({ latencyP95Ms: 3000 });
  });
  it("returns null for non-objects", () => {
    expect(parseResult(null)).toBeNull();
    expect(parseResult("x")).toBeNull();
    expect(parseResult([1])).toBeNull();
  });
});

describe("loadResults", () => {
  it("skips 404 and broken JSON, sorts by ngay descending", async () => {
    const files: Record<string, () => Response> = {
      "/results/index.json": () => res(["a.json", "b.json", "c.json", "d.json"]),
      "/results/a.json": () => res(ok("2026-11-01", "cu")),
      "/results/b.json": () => res("", 404),
      "/results/c.json": () => res("{not json"),
      "/results/d.json": () => res(ok("2026-12-01", "moi")),
    };
    const fetchFn = async (u: RequestInfo | URL) => files[String(u)]();
    const list = await loadResults(fetchFn as typeof fetch);
    expect(list.map((r) => r.cauHinh)).toEqual(["moi", "cu"]);
  });
  it("rejects when index.json fails", async () => {
    await expect(loadResults((async () => res("", 500)) as typeof fetch)).rejects.toThrow();
  });
});

describe("METRICS", () => {
  it("has 8 metrics in contract order", () => {
    expect(METRICS.map((x) => x.key)).toEqual([
      "tyLeDung", "tyLeGoiToolDung", "soCauSaiSoLieu", "tyLeTuChoiDung", "wer", "latencyP50Ms", "latencyP95Ms", "sus",
    ]);
  });
  it("evaluates targets", () => {
    expect(m("tyLeDung").dat(0.86)).toBe(true);
    expect(m("tyLeDung").dat(0.84)).toBe(false);
    expect(m("soCauSaiSoLieu").dat(0)).toBe(true);
    expect(m("soCauSaiSoLieu").dat(1)).toBe(false);
    expect(m("wer").dat(0.149)).toBe(true);
    expect(m("wer").dat(0.15)).toBe(false);
    expect(m("latencyP95Ms").dat(3499)).toBe(true);
    expect(m("latencyP95Ms").dat(3500)).toBe(false);
    expect(m("sus").dat(70)).toBe(true);
  });
});
