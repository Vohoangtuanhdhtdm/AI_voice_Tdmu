"""File kết quả JSONL dùng chung cho các kênh: dòng đầu `{"_meta": ...}`, sau đó mỗi dòng một bản ghi."""

from __future__ import annotations

import json
from dataclasses import asdict, dataclass
from pathlib import Path


@dataclass
class RunMeta:
    kenh: str
    cau_hinh: str
    bat_dau: str  # ISO-8601 UTC, hậu tố Z
    base_url: str
    cau_hinh_may_chu: dict | None


def _append(path, obj) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a", encoding="utf-8") as f:
        f.write(json.dumps(obj, ensure_ascii=False) + "\n")


def append_meta(path, meta: RunMeta) -> None:
    _append(path, {"_meta": asdict(meta)})


def append_record(path, record: dict) -> None:
    _append(path, record)


def read_run(path) -> tuple[RunMeta, list[dict]]:
    """Đọc file, gộp theo `id`: bản ghi sau thắng, thứ tự theo lần xuất hiện đầu tiên."""
    meta = None
    merged: dict[str, dict] = {}
    for line in Path(path).read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        obj = json.loads(line)
        if "_meta" in obj:
            meta = RunMeta(**obj["_meta"])
        else:
            merged[obj["id"]] = obj
    if meta is None:
        raise ValueError(f"{path}: thiếu dòng _meta")
    return meta, list(merged.values())


def open_run(path) -> tuple[RunMeta | None, set[str]]:
    """Trả (meta, các id đã xong). Bản ghi có lỗi không tính là xong nên sẽ được chạy lại."""
    if not Path(path).exists():
        return None, set()
    meta, records = read_run(path)
    return meta, {r["id"] for r in records if not r.get("error")}
