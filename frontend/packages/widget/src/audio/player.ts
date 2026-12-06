import { pcm16ToFloat } from "./pcm";

/** Hàng đợi phát PCM16 24 kHz mono; các gói được xếp lịch nối liền nhau. */
export class PcmPlayer {
  private nextTime = 0;
  private sources = new Set<AudioBufferSourceNode>();

  constructor(
    private readonly ctx: AudioContext,
    private readonly sampleRate = 24000,
  ) {}

  /** true khi còn ít nhất một source đã lên lịch mà chưa kết thúc. */
  get playing(): boolean {
    return this.sources.size > 0;
  }

  enqueue(pcm: ArrayBuffer): void {
    const samples = pcm16ToFloat(pcm);
    if (samples.length === 0) return;
    const buffer = this.ctx.createBuffer(1, samples.length, this.sampleRate);
    buffer.getChannelData(0).set(samples);
    const src = this.ctx.createBufferSource();
    src.buffer = buffer;
    src.connect(this.ctx.destination);
    const at = Math.max(this.ctx.currentTime, this.nextTime);
    this.nextTime = at + buffer.duration;
    this.sources.add(src);
    src.onended = () => {
      this.sources.delete(src);
    };
    src.start(at);
  }

  /** Dừng mọi source và đặt lại lịch (barge-in). An toàn khi không có gì đang xếp lịch. */
  clear(): void {
    const pending = [...this.sources];
    this.sources.clear();
    this.nextTime = 0;
    for (const src of pending) {
      src.onended = null;
      try {
        src.stop();
      } catch {
        // source chưa start hoặc đã dừng: bỏ qua.
      }
      try {
        src.disconnect();
      } catch {
        // đã ngắt: bỏ qua.
      }
    }
  }
}
