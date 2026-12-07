import asyncio
import json
import wave
from contextlib import asynccontextmanager

import pytest
from websockets.asyncio.server import serve

from tdmu_eval import runlog
from tdmu_eval.dataset import AudioSample
from tdmu_eval.voice_runner import ask, http_base_from_ws, read_wav_pcm16k, run

FRAME = 1280
SAMPLE = AudioSample("a001", "a001.wav", "điểm chuẩn", "NV01", "nam", "yen_tinh", "q1")


def write_wav(path, rate=16000, channels=1, width=2, frames=800):
    with wave.open(str(path), "wb") as w:
        w.setnchannels(channels)
        w.setsampwidth(width)
        w.setframerate(rate)
        w.writeframes(b"\x01\x00" * channels * frames)


@asynccontextmanager
async def fake_server(scenario):
    """Server giả: nhận start, gửi ready, rồi chạy kịch bản. Ghi lại những gì client gửi."""
    seen = {"start": None, "audio": bytearray(), "stop": False, "frame_sizes": set()}

    async def handler(ws):
        seen["start"] = json.loads(await ws.recv())
        await ws.send(json.dumps({"type": "ready", "conversationId": "c1", "model": "m1"}))
        await scenario(ws, seen)

    async with serve(handler, "127.0.0.1", 0, max_queue=None) as server:  # không chặn đọc khi kịch bản không recv
        port = server.sockets[0].getsockname()[1]
        yield f"ws://127.0.0.1:{port}/ws/live", seen


async def read_until_silence_done(ws, seen, total):
    """Đọc cho tới khi đủ `total` byte audio."""
    while len(seen["audio"]) < total:
        m = await ws.recv()
        if isinstance(m, bytes):
            seen["audio"] += m
            seen["frame_sizes"].add(len(m))


async def wait_stop(ws, seen):
    try:
        async for m in ws:
            if isinstance(m, str) and json.loads(m).get("type") == "stop":
                seen["stop"] = True
                return
    except Exception:
        pass


def j(**kw):
    return json.dumps(kw)


def test_read_wav_rejects_wrong_rate_and_stereo(tmp_path):
    ok = tmp_path / "ok.wav"
    write_wav(ok)
    assert len(read_wav_pcm16k(ok)) == 1600
    bad_rate = tmp_path / "r.wav"
    write_wav(bad_rate, rate=44100)
    stereo = tmp_path / "s.wav"
    write_wav(stereo, channels=2)
    eight = tmp_path / "w.wav"
    write_wav(eight, width=1)
    for p in (bad_rate, stereo, eight):
        with pytest.raises(ValueError):
            read_wav_pcm16k(p)


@pytest.mark.parametrize("content", [b"", b"RIFF"])
def test_read_wav_rejects_empty_and_truncated_files(tmp_path, content):
    p = tmp_path / "bad.wav"
    p.write_bytes(content)
    with pytest.raises(ValueError):
        read_wav_pcm16k(p)


def test_run_records_corrupt_wav_as_error_and_continues(tmp_path):
    (tmp_path / "bad.wav").write_bytes(b"")
    out = tmp_path / "r.jsonl"
    samples = [AudioSample("a001", "bad.wav", "x", "NV01", "nam", "on", None)]
    assert asyncio.run(run(samples, tmp_path, out, "ws://127.0.0.1:1/ws/live", "c",
                           per_minute=60, server_config=None, realtime=False)) == 1
    assert runlog.read_run(out)[1][0]["error"]


def test_http_base_from_ws():
    assert http_base_from_ws("ws://localhost:5000/ws/live") == "http://localhost:5000"
    assert http_base_from_ws("wss://x.vn/ws/live") == "https://x.vn"
    assert http_base_from_ws("wss://x.vn/api/ws/live/") == "https://x.vn/api"


def test_ask_streams_all_audio_in_1280_byte_frames_plus_1s_silence():
    pcm = b"\x07\x00" * 1000  # 2000 byte: 1 khung đầy + 1 khung lẻ 720 byte
    total = 2 * FRAME + 25 * FRAME

    async def scenario(ws, seen):
        await read_until_silence_done(ws, seen, total)
        await ws.send(j(type="turn_end", messageId="m"))
        await wait_stop(ws, seen)

    async def go():
        async with fake_server(scenario) as (url, seen):
            rec = await ask(url, SAMPLE, pcm, realtime=False, timeout_s=5)
            return rec, seen

    rec, seen = asyncio.run(go())
    assert rec["error"] is None
    assert seen["start"] == {"type": "start", "consent": True, "scope": "published"}
    assert seen["frame_sizes"] == {FRAME}
    audio = bytes(seen["audio"])
    assert audio[:2000] == pcm
    assert audio[2000:2 * FRAME] == b"\x00" * (2 * FRAME - 2000)  # khung cuối đệm 0
    assert audio[2 * FRAME:] == b"\x00" * (25 * FRAME)  # 1 s im lặng


def test_ask_collects_transcripts_tools_model_and_latency():
    pcm = b"\x01\x00" * 640

    async def scenario(ws, seen):
        await read_until_silence_done(ws, seen, FRAME + 25 * FRAME)
        await ws.send(j(type="transcript_in", text="điểm "))
        await ws.send(j(type="transcript_in", text="chuẩn"))
        await ws.send(j(type="tool_status", name="tra_diem_chuan", state="start"))
        await ws.send(j(type="tool_status", name="tra_diem_chuan", state="end"))
        await asyncio.sleep(0.05)
        await ws.send(b"\x00\x01" * 100)
        await ws.send(j(type="transcript_out", text="Điểm chuẩn "))
        await ws.send(j(type="transcript_out", text="là 21,5"))
        await ws.send(j(type="turn_end", messageId="m1"))
        await wait_stop(ws, seen)

    async def go():
        async with fake_server(scenario) as (url, _):
            return await ask(url, SAMPLE, pcm, realtime=False, timeout_s=5)

    rec = asyncio.run(go())
    assert rec["error"] is None
    assert rec["id"] == "a001"
    assert rec["transcript_chuan"] == "điểm chuẩn"
    assert rec["transcript_in"] == "điểm chuẩn"
    assert rec["transcript_out"] == "Điểm chuẩn là 21,5"
    assert rec["tools"] == ["tra_diem_chuan"]
    assert rec["model"] == "m1"
    assert rec["latency_ms"] is not None and rec["latency_ms"] >= 0
    assert (rec["mien"], rec["tap_am"], rec["nguoi_noi"], rec["question_id"]) == (
        "nam", "yen_tinh", "NV01", "q1")


def test_latency_is_measured_from_last_speech_frame_to_first_audio_frame():
    ticks = iter([5.0, 7.5])  # clock chỉ được gọi 2 lần: hết giọng nói, khung audio đầu
    pcm = b"\x01\x00" * 640

    async def scenario(ws, seen):
        await read_until_silence_done(ws, seen, FRAME + 25 * FRAME)
        await ws.send(b"\x00\x01")
        await ws.send(b"\x00\x01")
        await ws.send(j(type="turn_end", messageId="m1"))
        await wait_stop(ws, seen)

    async def go():
        async with fake_server(scenario) as (url, _):
            return await ask(url, SAMPLE, pcm, realtime=False, timeout_s=5,
                             clock=lambda: next(ticks))

    assert asyncio.run(go())["latency_ms"] == pytest.approx(2500.0)


def test_ask_sends_stop_after_turn_end():
    async def scenario(ws, seen):
        await read_until_silence_done(ws, seen, FRAME + 25 * FRAME)
        await ws.send(j(type="turn_end", messageId="m"))
        await wait_stop(ws, seen)

    async def go():
        async with fake_server(scenario) as (url, seen):
            await ask(url, SAMPLE, b"\x01\x00" * 100, realtime=False, timeout_s=5)
            await asyncio.sleep(0.1)
            return seen

    assert asyncio.run(go())["stop"] is True


def test_ask_records_error_frame():
    async def scenario(ws, seen):
        await ws.send(j(type="error", code="het_ngan_sach", title="Hết ngân sách"))
        await asyncio.sleep(0.2)

    async def go():
        async with fake_server(scenario) as (url, _):
            return await ask(url, SAMPLE, b"\x01\x00" * 100, realtime=False, timeout_s=5)

    rec = asyncio.run(go())
    assert "het_ngan_sach" in rec["error"]


def test_ask_records_fallback_to_chat_as_error():
    async def scenario(ws, seen):
        await ws.send(j(type="fallback_to_chat", reason="live_down"))
        await asyncio.sleep(0.2)

    async def go():
        async with fake_server(scenario) as (url, _):
            return await ask(url, SAMPLE, b"\x01\x00" * 100, realtime=False, timeout_s=5)

    rec = asyncio.run(go())
    assert "fallback_to_chat" in rec["error"] and "live_down" in rec["error"]


def test_ask_times_out_without_turn_end():
    async def scenario(ws, seen):
        await asyncio.sleep(1)

    async def go():
        async with fake_server(scenario) as (url, _):
            return await ask(url, SAMPLE, b"\x01\x00" * 100, realtime=False, timeout_s=0.5)

    rec = asyncio.run(go())
    assert rec["error"] == "timeout"
    assert rec["model"] == "m1"


def test_ask_connect_failure_is_recorded_not_raised():
    async def go():
        return await ask("ws://127.0.0.1:1/ws/live", SAMPLE, b"\x01\x00" * 100,
                         realtime=False, timeout_s=2)

    rec = asyncio.run(go())
    assert rec["error"] and rec["model"] is None


def test_run_skips_done_and_records_missing_file_as_error(tmp_path):
    audio = tmp_path / "audio"
    audio.mkdir()
    write_wav(audio / "a002.wav")
    samples = [
        AudioSample("a001", "a001.wav", "x", "NV01", "nam", "on", None),  # đã xong
        AudioSample("a002", "a002.wav", "điểm chuẩn", "NV01", "nam", "on", None),
        AudioSample("a003", "thieu.wav", "y", "NV02", "bac", "on", None),  # thiếu file
    ]
    out = tmp_path / "r.jsonl"

    async def scenario(ws, seen):
        await read_until_silence_done(ws, seen, 1280 + 25 * FRAME)
        await ws.send(j(type="turn_end", messageId="m"))
        await wait_stop(ws, seen)

    async def go():
        async with fake_server(scenario) as (url, _):
            # Lần chạy trước cùng máy chủ (resume từ chối base_url khác)
            runlog.begin_run(out, "voice", "live-3-8", url, None)
            runlog.append_record(out, {"id": "a001", "error": None})
            return await run(samples, audio, out, url, "live-3-8", per_minute=60000,
                             server_config=None, realtime=False)

    assert asyncio.run(go()) == 2
    _, records = runlog.read_run(out)
    by_id = {r["id"]: r for r in records}
    assert by_id["a002"]["error"] is None and by_id["a002"]["model"] == "m1"
    assert by_id["a003"]["error"] and "thieu.wav" in by_id["a003"]["error"]
    assert by_id["a003"]["transcript_chuan"] == "y"


def test_run_rejects_mixed_configuration(tmp_path):
    out = tmp_path / "r.jsonl"
    runlog.begin_run(out, "voice", "a", "ws://x", None)
    with pytest.raises(ValueError):
        asyncio.run(run([], tmp_path, out, "ws://x", "b", per_minute=8, server_config=None))
