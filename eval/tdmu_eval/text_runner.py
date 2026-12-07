"""Chạy bộ câu hỏi qua /api/chat (SSE), có giới hạn tốc độ, thử lại 429 và resume."""

from __future__ import annotations

import time
from datetime import datetime, timezone

import httpx

from . import runlog
from .dataset import Question
from .sse import parse_sse

TextRecord = dict

RETRY_429_SLEEP_S = 60
RETRY_429_MAX = 3


class ChatHttpError(Exception):
    def __init__(self, status: int):
        super().__init__(f"HTTP {status}")
        self.status = status


def ask(client: httpx.Client, base_url: str, q: Question, clock=time.perf_counter) -> TextRecord:
    """Hỏi một câu. Ném ChatHttpError nếu /api/chat trả lỗi trước khi mở luồng."""
    body = {"conversationId": None, "message": q.cau_hoi, "scope": "published"}
    parts: list[str] = []
    tools: list[str] = []
    nguon: list[dict] = []
    conversation_id = None
    error = None
    seen_done = False
    first = None
    t0 = clock()
    with client.stream("POST", f"{base_url.rstrip('/')}/api/chat", json=body) as resp:
        if resp.status_code != 200:
            raise ChatHttpError(resp.status_code)
        for name, data in parse_sse(resp.iter_lines()):
            if name == "delta":
                if first is None:
                    first = clock()
                parts.append(data.get("text", ""))
            elif name == "tool_status":
                tool = data.get("name")
                if tool and tool not in tools:
                    tools.append(tool)
            elif name == "citations":
                nguon = list(data.get("items") or [])
            elif name == "error":
                error = data.get("title") or "error"
            elif name == "done":
                conversation_id = data.get("conversationId")
                seen_done = True
                break
    if not seen_done and error is None:
        error = "stream ended without done"
    t1 = clock()
    return {
        "id": q.id,
        "cau_hoi": q.cau_hoi,
        "tra_loi": "".join(parts),
        "tools": tools,
        "nguon": nguon,
        "latency_first_ms": None if first is None else (first - t0) * 1000,
        "latency_total_ms": (t1 - t0) * 1000,
        "conversation_id": conversation_id,
        "error": error,
    }


def _error_record(q: Question, message: str) -> TextRecord:
    return {"id": q.id, "cau_hoi": q.cau_hoi, "tra_loi": "", "tools": [], "nguon": [],
            "latency_first_ms": None, "latency_total_ms": 0.0, "conversation_id": None,
            "error": message}


def _ask_with_retry(client, base_url, q, sleep, clock) -> TextRecord:
    retries = 0
    while True:
        try:
            return ask(client, base_url, q, clock)
        except ChatHttpError as e:
            if e.status == 429 and retries < RETRY_429_MAX:
                retries += 1
                sleep(RETRY_429_SLEEP_S)
                continue
            return _error_record(q, f"HTTP {e.status}")
        except (httpx.HTTPError, ValueError) as e:
            # ValueError gồm JSONDecodeError khi dòng data không phải JSON.
            return _error_record(q, f"{type(e).__name__}: {e}")


def run(questions, out_path, client: httpx.Client, base_url: str, cau_hinh: str, rpm: int,
        server_config: dict | None, sleep=time.sleep, clock=time.perf_counter) -> int:
    """Chạy các câu chưa xong, ghi từng bản ghi ngay. Trả số câu đã chạy trong lần này."""
    meta, done = runlog.open_run(out_path)
    if meta is None:
        meta = runlog.RunMeta(
            kenh="text", cau_hinh=cau_hinh,
            bat_dau=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            base_url=base_url, cau_hinh_may_chu=server_config)
        runlog.append_meta(out_path, meta)
    elif meta.cau_hinh != cau_hinh:
        raise ValueError(
            f"{out_path} đã chạy với cấu hình '{meta.cau_hinh}', không trộn với '{cau_hinh}'")

    interval = 60.0 / rpm
    last_start = None
    count = 0
    for q in questions:
        if q.id in done:
            continue
        if last_start is not None:
            wait = interval - (clock() - last_start)
            if wait > 0:
                sleep(wait)
        last_start = clock()
        runlog.append_record(out_path, _ask_with_retry(client, base_url, q, sleep, clock))
        count += 1
    return count
