import { afterEach, describe, expect, it, vi } from "vitest";
import { MicError, startMicCapture } from "./capture";

const ctx = {} as AudioContext;

afterEach(() => {
  vi.unstubAllGlobals();
  Object.defineProperty(navigator, "mediaDevices", { value: undefined, configurable: true });
});

function stubMedia(getUserMedia: () => Promise<unknown>) {
  Object.defineProperty(navigator, "mediaDevices", { value: { getUserMedia }, configurable: true });
}

describe("startMicCapture", () => {
  it("Capture_maps_permission_errors", async () => {
    stubMedia(() => Promise.reject(new DOMException("", "NotAllowedError")));
    await expect(startMicCapture(ctx, () => {})).rejects.toMatchObject({ code: "tu_choi" });
    stubMedia(() => Promise.reject(new DOMException("", "NotFoundError")));
    await expect(startMicCapture(ctx, () => {})).rejects.toMatchObject({ code: "khong_co_mic" });
    stubMedia(() => Promise.reject(new DOMException("", "NotReadableError")));
    await expect(startMicCapture(ctx, () => {})).rejects.toMatchObject({ code: "khong_ho_tro" });
  });

  it("Capture_without_mediaDevices_is_khong_ho_tro", async () => {
    Object.defineProperty(navigator, "mediaDevices", { value: undefined, configurable: true });
    const err = await startMicCapture(ctx, () => {}).catch((e) => e);
    expect(err).toBeInstanceOf(MicError);
    expect(err.code).toBe("khong_ho_tro");
  });

  it("Capture_releases_tracks_and_blob_url_when_addModule_fails", async () => {
    const track = { stop: vi.fn() };
    stubMedia(() => Promise.resolve({ getTracks: () => [track] }));
    const revoke = vi.fn();
    URL.createObjectURL = vi.fn(() => "blob:x");
    URL.revokeObjectURL = revoke;
    const bad = { audioWorklet: { addModule: () => Promise.reject(new Error("boom")) } } as unknown as AudioContext;
    await expect(startMicCapture(bad, () => {})).rejects.toMatchObject({ code: "khong_ho_tro" });
    expect(track.stop).toHaveBeenCalledTimes(1);
    expect(revoke).toHaveBeenCalledWith("blob:x");
  });

  it("Capture_loads_worklet_once_per_context_across_restarts", async () => {
    const track = { stop: vi.fn() };
    stubMedia(() => Promise.resolve({ getTracks: () => [track] }));
    URL.createObjectURL = vi.fn(() => "blob:y");
    URL.revokeObjectURL = vi.fn();
    class FakeNode {
      port: { onmessage: unknown } = { onmessage: null };
      connect = vi.fn();
      disconnect = vi.fn();
    }
    vi.stubGlobal("AudioWorkletNode", FakeNode);
    const addModule = vi.fn(() => Promise.resolve());
    const node = () => ({ connect: vi.fn(), disconnect: vi.fn(), gain: { value: 1 } });
    const fake = {
      sampleRate: 48000,
      destination: {},
      audioWorklet: { addModule },
      createMediaStreamSource: node,
      createGain: node,
    } as unknown as AudioContext;
    const first = await startMicCapture(fake, () => {});
    await first.stop();
    const second = await startMicCapture(fake, () => {});
    await second.stop();
    expect(addModule).toHaveBeenCalledTimes(1);
    expect(track.stop).toHaveBeenCalledTimes(2);
  });
});
