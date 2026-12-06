/**
 * Bộ lấy mẫu xuống bằng bộ lọc trung bình (box filter) trên khoảng inRate/outRate mẫu.
 * Hỗ trợ tỉ lệ lẻ (44.100 -> 16.000) bằng trọng số phần mẫu ở hai đầu cửa sổ.
 * Chỉ số tuyệt đối (số nguyên) được giữ giữa các lần push nên kết quả
 * không phụ thuộc cách cắt chunk đầu vào.
 */
export class Downsampler {
  private readonly ratio: number;
  private buf: number[] = [];
  /** Chỉ số tuyệt đối của buf[0] trong luồng đầu vào. */
  private base = 0;
  /** Số mẫu đầu ra đã phát. */
  private outCount = 0;

  constructor(inRate: number, outRate = 16000) {
    this.ratio = inRate / outRate;
  }

  push(chunk: Float32Array): Float32Array {
    for (let i = 0; i < chunk.length; i++) this.buf.push(chunk[i]);
    const total = this.base + this.buf.length;
    const out: number[] = [];
    for (;;) {
      const start = this.outCount * this.ratio;
      const end = start + this.ratio;
      if (end > total + 1e-9) break;
      let sum = 0;
      const first = Math.floor(start);
      const last = Math.min(Math.ceil(end) - 1, total - 1);
      for (let i = first; i <= last; i++) {
        const w = Math.min(i + 1, end) - Math.max(i, start);
        if (w > 0) sum += this.buf[i - this.base] * w;
      }
      out.push(sum / this.ratio);
      this.outCount++;
    }
    // Bỏ các mẫu không còn cần cho cửa sổ kế tiếp.
    const keepFrom = Math.floor(this.outCount * this.ratio);
    const drop = keepFrom - this.base;
    if (drop > 0) {
      this.buf = this.buf.slice(drop);
      this.base = keepFrom;
    }
    return Float32Array.from(out);
  }
}

export function floatToPcm16(x: Float32Array): Int16Array {
  const out = new Int16Array(x.length);
  for (let i = 0; i < x.length; i++) {
    const v = Math.max(-1, Math.min(1, x[i]));
    out[i] = Math.round(v * 0x7fff);
  }
  return out;
}

export function pcm16ToFloat(buf: ArrayBuffer): Float32Array {
  const n = buf.byteLength >> 1;
  const view = new DataView(buf);
  const out = new Float32Array(n);
  for (let i = 0; i < n; i++) out[i] = view.getInt16(i * 2, true) / 0x8000;
  return out;
}

/** Gom mẫu PCM16 thành các frame cố định (mặc định 640 mẫu = 40 ms @ 16 kHz), little-endian. */
export class FrameChunker {
  private rest = new Int16Array(0);

  constructor(private readonly frameSamples = 640) {}

  push(x: Int16Array): ArrayBuffer[] {
    const all = new Int16Array(this.rest.length + x.length);
    all.set(this.rest, 0);
    all.set(x, this.rest.length);
    const frames: ArrayBuffer[] = [];
    let off = 0;
    while (all.length - off >= this.frameSamples) {
      const buf = new ArrayBuffer(this.frameSamples * 2);
      const view = new DataView(buf);
      for (let i = 0; i < this.frameSamples; i++) view.setInt16(i * 2, all[off + i], true);
      frames.push(buf);
      off += this.frameSamples;
    }
    this.rest = all.slice(off);
    return frames;
  }
}
