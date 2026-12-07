import { describe, expect, it } from "vitest";
import { Downsampler, FrameChunker, floatToPcm16, pcm16ToFloat } from "./pcm";

function ramp(n: number): Float32Array {
  return Float32Array.from({ length: n }, (_, i) => Math.sin(i / 7));
}

describe("pcm", () => {
  it("Downsample_48k_to_16k_halves_length_by_three", () => {
    const out = new Downsampler(48000).push(ramp(4800));
    expect(out.length).toBe(1600);
  });

  it("Downsample_44100_streamed_in_pieces_equals_whole", () => {
    const input = ramp(44100);
    const whole = new Downsampler(44100).push(input);
    const d = new Downsampler(44100);
    const parts: number[] = [];
    for (let off = 0, step = 1; off < input.length; off += step, step = (step * 3) % 997 + 1) {
      parts.push(...d.push(input.subarray(off, off + step)));
    }
    expect(parts.length).toBe(whole.length);
    expect(Math.abs(parts.length - 16000)).toBeLessThanOrEqual(1);
    for (let i = 0; i < whole.length; i++) expect(parts[i]).toBeCloseTo(whole[i], 6);
  });

  it("Downsample_constant_signal_preserved", () => {
    const out = new Downsampler(44100).push(new Float32Array(4410).fill(0.5));
    expect(out.length).toBeGreaterThan(1000);
    for (const v of out) expect(v).toBeCloseTo(0.5, 5);
  });

  it("Float_to_pcm16_clamps", () => {
    const out = floatToPcm16(Float32Array.from([2, -2, 1, -1, 0, 0.5]));
    expect(Array.from(out)).toEqual([32767, -32767, 32767, -32767, 0, 16384]);
  });

  it("Pcm16_roundtrip_little_endian", () => {
    const buf = new Uint8Array([0x00, 0x40, 0x00, 0xc0, 0xff, 0x7f]).buffer; // 0x4000, 0xc000, 0x7fff
    const f = pcm16ToFloat(buf);
    expect(f[0]).toBeCloseTo(0.5, 5);
    expect(f[1]).toBeCloseTo(-0.5, 5);
    expect(f[2]).toBeCloseTo(1, 3);
    const back = floatToPcm16(Float32Array.from([0.5]));
    expect(new Uint8Array(new FrameChunker(1).push(back)[0])).toEqual(new Uint8Array([0x00, 0x40]));
  });

  it("Chunker_emits_640_sample_frames_and_keeps_rest", () => {
    const c = new FrameChunker();
    expect(c.push(new Int16Array(500))).toHaveLength(0);
    const frames = c.push(new Int16Array(800)); // 1300 -> 2 frames, 20 dư
    expect(frames).toHaveLength(2);
    expect(frames[0].byteLength).toBe(1280);
    expect(c.push(new Int16Array(620))).toHaveLength(1); // 20 + 620 = 640
  });
});
