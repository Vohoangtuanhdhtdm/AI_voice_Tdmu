import { Downsampler, FrameChunker, floatToPcm16 } from "./pcm";

export type MicErrorCode = "tu_choi" | "khong_co_mic" | "khong_ho_tro";

export class MicError extends Error {
  code: MicErrorCode;
  constructor(code: MicErrorCode, message?: string) {
    super(message ?? code);
    this.name = "MicError";
    this.code = code;
  }
}

export interface MicCapture {
  stop(): Promise<void>;
}

const WORKLET_NAME = "tdmu-mic-capture";

/** Mã worklet: gửi mỗi khối 128 mẫu kênh 0 về luồng chính dưới dạng Float32Array. */
const WORKLET_SOURCE = `
class TdmuMicCapture extends AudioWorkletProcessor {
  process(inputs) {
    const ch = inputs[0] && inputs[0][0];
    if (ch && ch.length) this.port.postMessage(new Float32Array(ch));
    return true;
  }
}
registerProcessor("${WORKLET_NAME}", TdmuMicCapture);
`;

/** Mỗi AudioContext chỉ nạp worklet một lần (registerProcessor trùng tên sẽ ném NotSupportedError). */
const moduleLoads = new WeakMap<AudioContext, Promise<void>>();

function loadWorklet(ctx: AudioContext): Promise<void> {
  let p = moduleLoads.get(ctx);
  if (!p) {
    const url = URL.createObjectURL(new Blob([WORKLET_SOURCE], { type: "application/javascript" }));
    p = ctx.audioWorklet.addModule(url).finally(() => URL.revokeObjectURL(url));
    moduleLoads.set(ctx, p);
    // Nạp lỗi thì bỏ khỏi cache để lần sau thử lại.
    const cached = p;
    cached.catch(() => {
      if (moduleLoads.get(ctx) === cached) moduleLoads.delete(ctx);
    });
  }
  return p;
}

/**
 * Ánh xạ lỗi getUserMedia:
 * NotAllowedError/SecurityError -> tu_choi; NotFoundError -> khong_co_mic;
 * mọi lỗi khác (NotReadableError, OverconstrainedError, lỗi worklet...) -> khong_ho_tro.
 */
function mapError(e: unknown): MicError {
  if (e instanceof MicError) return e;
  const name = (e as { name?: string } | null)?.name;
  if (name === "NotAllowedError" || name === "SecurityError") return new MicError("tu_choi");
  if (name === "NotFoundError") return new MicError("khong_co_mic");
  return new MicError("khong_ho_tro");
}

export async function startMicCapture(
  ctx: AudioContext,
  onFrame: (pcm16k: ArrayBuffer) => void,
): Promise<MicCapture> {
  if (typeof navigator === "undefined" || !navigator.mediaDevices?.getUserMedia) {
    throw new MicError("khong_ho_tro");
  }

  let stream: MediaStream;
  try {
    stream = await navigator.mediaDevices.getUserMedia({
      audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true },
    });
  } catch (e) {
    throw mapError(e);
  }

  let source: MediaStreamAudioSourceNode | null = null;
  let node: AudioWorkletNode | null = null;
  let sink: GainNode | null = null;
  const release = () => {
    stream.getTracks().forEach((t) => t.stop());
    try {
      source?.disconnect();
      node?.disconnect();
      sink?.disconnect();
    } catch {
      // đã ngắt: bỏ qua.
    }
    if (node) node.port.onmessage = null;
  };

  try {
    await loadWorklet(ctx);
    source = ctx.createMediaStreamSource(stream);
    node = new AudioWorkletNode(ctx, WORKLET_NAME);
    const down = new Downsampler(ctx.sampleRate);
    const chunker = new FrameChunker();
    node.port.onmessage = (ev: MessageEvent<Float32Array>) => {
      const pcm = floatToPcm16(down.push(ev.data));
      for (const frame of chunker.push(pcm)) onFrame(frame);
    };
    // Nối tới đích với gain 0 để trình duyệt chắc chắn chạy worklet mà không phát tiếng mic ra loa.
    sink = ctx.createGain();
    sink.gain.value = 0;
    source.connect(node);
    node.connect(sink);
    sink.connect(ctx.destination);
  } catch (e) {
    release();
    throw mapError(e);
  }

  let stopped = false;
  return {
    async stop() {
      if (stopped) return;
      stopped = true;
      release();
    },
  };
}
