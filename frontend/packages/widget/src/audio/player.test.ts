import { describe, expect, it, vi } from "vitest";
import { PcmPlayer } from "./player";

class FakeSource {
  buffer: { duration: number } | null = null;
  onended: (() => void) | null = null;
  startedAt: number | null = null;
  stopped = false;
  connect = vi.fn();
  disconnect = vi.fn();
  start(t: number) {
    this.startedAt = t;
  }
  stop() {
    this.stopped = true;
  }
}

function makeCtx() {
  const sources: FakeSource[] = [];
  const ctx = {
    currentTime: 1,
    destination: {},
    createBuffer: (_c: number, n: number, rate: number) => ({
      duration: n / rate,
      getChannelData: () => new Float32Array(n),
    }),
    createBufferSource: () => {
      const s = new FakeSource();
      sources.push(s);
      return s;
    },
  };
  return { ctx: ctx as unknown as AudioContext, raw: ctx, sources };
}

describe("PcmPlayer", () => {
  it("Player_schedules_back_to_back_and_clear_stops_all", () => {
    const { ctx, raw, sources } = makeCtx();
    const p = new PcmPlayer(ctx);
    expect(p.playing).toBe(false);
    p.clear(); // an toàn khi chưa có gì
    p.enqueue(new ArrayBuffer(4800)); // 2400 mẫu = 0.1 s
    p.enqueue(new ArrayBuffer(4800));
    expect(sources[0].startedAt).toBeCloseTo(1, 6);
    expect(sources[1].startedAt).toBeCloseTo(1.1, 6);
    expect(p.playing).toBe(true);

    sources[0].onended?.();
    expect(p.playing).toBe(true);

    p.clear();
    expect(sources[0].stopped).toBe(false); // đã kết thúc trước đó
    expect(sources[1].stopped).toBe(true);
    expect(p.playing).toBe(false);

    raw.currentTime = 5;
    p.enqueue(new ArrayBuffer(4800));
    expect(sources[2].startedAt).toBeCloseTo(5, 6);
    sources[2].onended?.();
    expect(p.playing).toBe(false);
  });
});
