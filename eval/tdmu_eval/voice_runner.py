"""Phát audio mẫu qua /ws/live (PCM16 16 kHz mono) và ghi transcript, tool, độ trễ."""

from __future__ import annotations

import asyncio
import json
import time
import wave
from pathlib import Path
from urllib.parse import urlsplit, urlunsplit

from websockets.asyncio.client import connect
from websockets.exceptions import WebSocketException

from . import runlog
from .dataset import AudioSample

VoiceRecord = dict

FRAME_BYTES = 1280  # 40 ms PCM16 16 kHz mono
FRAME_S = 0.04
SILENCE_FRAMES = 25  # 1 s im lặng để VAD phía server nhận biết hết câu


def read_wav_pcm16k(path) -> bytes:
    """Đọc WAV 16-bit mono 16 kHz, trả PCM thô. Ném ValueError nếu sai định dạng."""
    try:
        with wave.open(str(path), "rb") as w:
            ch, width, rate = w.getnchannels(), w.getsampwidth(), w.getframerate()
            if (ch, width, rate) != (1, 2, 16000):
                raise ValueError(
                    f"{path}: cần 16-bit mono 16 kHz, file có {width * 8}-bit, {ch} kênh, {rate} Hz")
            return w.readframes(w.getnframes())
    except (wave.Error, EOFError) as e:
        raise ValueError(f"{path}: không đọc được WAV ({e})") from e


def http_base_from_ws(ws_url: str) -> str:
    """ws://h:p/ws/live -> http://h:p (wss -> https), bỏ đuôi /ws/live."""
    u = urlsplit(ws_url)
    scheme = {"ws": "http", "wss": "https"}.get(u.scheme)
    if scheme is None:
        raise ValueError(f"URL WebSocket phải bắt đầu bằng ws:// hoặc wss://: {ws_url}")
    path = u.path.rstrip("/")
    if path.endswith("/ws/live"):
        path = path[: -len("/ws/live")]
    return urlunsplit((scheme, u.netloc, path, "", ""))


def _frames(pcm: bytes):
    for i in range(0, len(pcm), FRAME_BYTES):
        yield pcm[i:i + FRAME_BYTES].ljust(FRAME_BYTES, b"\x00")


def _record(s: AudioSample) -> VoiceRecord:
    return {"id": s.id, "transcript_chuan": s.transcript, "transcript_in": "", "transcript_out": "",
            "tools": [], "model": None, "latency_ms": None, "mien": s.mien, "tap_am": s.tap_am,
            "nguoi_noi": s.nguoi_noi, "question_id": s.question_id, "error": None}


async def _recv_json(ws) -> dict | None:
    """Nhận khung kế tiếp; khung nhị phân trả None."""
    m = await ws.recv()
    return None if isinstance(m, bytes) else json.loads(m)


async def ask(ws_url: str, s: AudioSample, pcm: bytes, realtime: bool = True,
              timeout_s: float = 30, clock=time.perf_counter) -> VoiceRecord:
    """Phát một mẫu. `timeout_s` áp cho việc chờ `ready` và chờ `turn_end` sau khung cuối.
    Mọi lỗi kết nối/giao thức được ghi vào `error`, không ném ra."""
    rec = _record(s)
    state = {"t_end": None, "first_audio": None}
    try:
        # Không gửi Origin: server chấp nhận client không phải trình duyệt.
        async with connect(ws_url, open_timeout=timeout_s, max_size=None) as ws:
            await ws.send(json.dumps({"type": "start", "consent": True, "scope": "published"}))
            await asyncio.wait_for(_wait_ready(ws, rec), timeout_s)
            if rec["error"]:
                return rec
            await _converse(ws, rec, state, pcm, realtime, timeout_s, clock)
    except TimeoutError:
        rec["error"] = "timeout"
    except (OSError, WebSocketException) as e:
        rec["error"] = f"{type(e).__name__}: {e}"
    except ValueError as e:  # JSON hỏng từ server
        rec["error"] = f"{type(e).__name__}: {e}"
    if state["t_end"] is not None and state["first_audio"] is not None:
        rec["latency_ms"] = max(0.0, (state["first_audio"] - state["t_end"]) * 1000)
    return rec


async def _wait_ready(ws, rec) -> None:
    while True:
        msg = await _recv_json(ws)
        if msg is None:
            continue
        if msg.get("type") == "ready":
            rec["model"] = msg.get("model")
            return
        if _apply_terminal(msg, rec):
            return


def _apply_terminal(msg: dict, rec) -> bool:
    """Ghi lỗi từ khung `error`/`fallback_to_chat`. Trả True nếu khung đó kết thúc lượt."""
    t = msg.get("type")
    if t == "error":
        rec["error"] = f"{msg.get('code') or 'error'}: {msg.get('title') or ''}".rstrip(": ")
        return True
    if t == "fallback_to_chat":
        rec["error"] = f"fallback_to_chat: {msg.get('reason') or ''}".rstrip(": ")
        return True
    return False


async def _send_audio(ws, pcm, realtime, state, clock) -> None:
    for frame in _frames(pcm):
        await ws.send(frame)
        if realtime:
            await asyncio.sleep(FRAME_S)
    state["t_end"] = clock()
    for _ in range(SILENCE_FRAMES):
        await ws.send(bytes(FRAME_BYTES))
        if realtime:
            await asyncio.sleep(FRAME_S)


async def _receive(ws, rec, state, clock) -> bool:
    """Đọc tới `turn_end` (True) hoặc khung lỗi (False)."""
    in_parts: list[str] = []
    out_parts: list[str] = []
    try:
        while True:
            msg = await _recv_json(ws)
            if msg is None:
                if state["first_audio"] is None and state["t_end"] is not None:
                    state["first_audio"] = clock()
                continue
            t = msg.get("type")
            if t == "transcript_in":
                in_parts.append(msg.get("text", ""))
            elif t == "transcript_out":
                out_parts.append(msg.get("text", ""))
            elif t == "tool_status":
                name = msg.get("name")
                if name and name not in rec["tools"]:
                    rec["tools"].append(name)
            elif t == "turn_end":
                return True
            elif _apply_terminal(msg, rec):
                return False
    finally:
        rec["transcript_in"] = "".join(in_parts)
        rec["transcript_out"] = "".join(out_parts)


async def _converse(ws, rec, state, pcm, realtime, timeout_s, clock) -> None:
    send_task = asyncio.ensure_future(_send_audio(ws, pcm, realtime, state, clock))
    recv_task = asyncio.ensure_future(_receive(ws, rec, state, clock))
    try:
        await asyncio.wait({send_task, recv_task}, return_when=asyncio.FIRST_COMPLETED)
        if send_task.done():
            send_task.result()  # ném lỗi gửi nếu có
            # Hết khung cuối: từ đây mới tính hạn chờ turn_end.
            await asyncio.wait_for(recv_task, timeout_s)
        elif recv_task.done():
            recv_task.result()
        if recv_task.result():
            await ws.send(json.dumps({"type": "stop"}))
    finally:
        for t in (send_task, recv_task):
            if not t.done():
                t.cancel()
        await asyncio.gather(send_task, recv_task, return_exceptions=True)


def _error_record(s: AudioSample, message: str) -> VoiceRecord:
    rec = _record(s)
    rec["error"] = message
    return rec


async def run(samples, audio_dir, out_path, ws_url: str, cau_hinh: str, per_minute: int,
              server_config: dict | None, realtime: bool = True,
              sleep=asyncio.sleep, clock=time.monotonic) -> int:
    """Chạy các mẫu chưa xong, ghi từng bản ghi ngay. Trả số mẫu đã xử lý trong lần này."""
    done = runlog.begin_run(out_path, "voice", cau_hinh, ws_url, server_config)
    interval = 60.0 / per_minute
    last_start = None
    count = 0
    for s in samples:
        if s.id in done:
            continue
        try:
            pcm = read_wav_pcm16k(Path(audio_dir) / s.file)
        except (OSError, ValueError) as e:
            runlog.append_record(out_path, _error_record(s, f"{type(e).__name__}: {e}"))
            count += 1
            continue
        if last_start is not None:
            wait = interval - (clock() - last_start)
            if wait > 0:
                await sleep(wait)
        last_start = clock()
        runlog.append_record(out_path, await ask(ws_url, s, pcm, realtime))
        count += 1
    return count
