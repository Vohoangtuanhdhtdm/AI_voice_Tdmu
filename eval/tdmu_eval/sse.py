"""Phân tích luồng Server-Sent Events: `event: <tên>` + `data: <json>`, kết thúc bằng dòng trống."""

from __future__ import annotations

import json
from collections.abc import Iterable, Iterator


def parse_sse(lines: Iterable[str]) -> Iterator[tuple[str, dict]]:
    """Trả (tên sự kiện, dữ liệu JSON) cho từng sự kiện; bỏ qua chú thích và sự kiện không có data."""
    name = "message"
    data: list[str] = []

    def flush():
        if not data:
            return None
        return name, json.loads("\n".join(data))

    for raw in lines:
        line = raw.rstrip("\r\n")
        if line == "":
            item = flush()
            name, data = "message", []
            if item is not None:
                yield item
        elif line.startswith(":"):
            continue
        elif line.startswith("event:"):
            name = line[6:].strip()
        elif line.startswith("data:"):
            value = line[5:]
            data.append(value[1:] if value.startswith(" ") else value)
    item = flush()
    if item is not None:
        yield item
