"""File kết quả JSONL dùng chung cho các kênh: dòng đầu `{"_meta": ...}`, sau đó mỗi dòng một bản ghi."""

from __future__ import annotations

import json
from dataclasses import asdict, dataclass
from datetime import datetime, timezone
from pathlib import Path


@dataclass
class RunMeta:
    kenh: str
    cau_hinh: str
    bat_dau: str  # ISO-8601 UTC, hậu tố Z
    base_url: str
    cau_hinh_may_chu: dict | None


def _drop_torn_tail(path: Path) -> None:
    """Nếu file không kết thúc bằng xuống dòng (crash giữa lúc ghi): giữ dòng cuối khi nó là JSON đủ,
    còn không thì cắt bỏ mảnh dở, để bản ghi kế tiếp không dính vào nó."""
    if not path.exists() or path.stat().st_size == 0:
        return
    data = path.read_bytes()
    if data.endswith(b"\n"):
        return
    head, _, tail = data.rpartition(b"\n")
    try:
        json.loads(tail)
        fixed = data + b"\n"
    except ValueError:
        fixed = head + b"\n" if head else b""
    path.write_bytes(fixed)


def _append(path, obj) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    _drop_torn_tail(path)
    with path.open("a", encoding="utf-8") as f:
        f.write(json.dumps(obj, ensure_ascii=False) + "\n")


def append_meta(path, meta: RunMeta) -> None:
    _append(path, {"_meta": asdict(meta)})


def append_record(path, record: dict) -> None:
    _append(path, record)


def read_run(path) -> tuple[RunMeta, list[dict]]:
    """Đọc file, gộp theo `id`: bản ghi sau thắng, thứ tự theo lần xuất hiện đầu tiên.

    Dòng cuối không phải JSON hợp lệ (crash giữa lúc ghi) bị bỏ qua; dòng hỏng ở giữa vẫn ném lỗi."""
    meta = None
    merged: dict[str, dict] = {}
    lines = [x for x in Path(path).read_text(encoding="utf-8").splitlines() if x.strip()]
    for i, line in enumerate(lines):
        try:
            obj = json.loads(line)
        except json.JSONDecodeError:
            if i == len(lines) - 1:
                break  # dòng cuối dở dang do crash khi ghi; chỉ dòng cuối mới được bỏ qua
            raise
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


def begin_run(path, kenh: str, cau_hinh: str, base_url: str, server_config: dict | None) -> set[str]:
    """Mở hoặc tạo file kết quả cho một lần chạy, trả các id đã xong.

    File mới thì ghi dòng `_meta`. File cũ thì ném ValueError (không trộn cấu hình) khi `cau_hinh` khác,
    `base_url` khác, hoặc cấu hình máy chủ vừa lấy khác cấu hình đã ghi (chỉ so khi cả hai khác null)."""
    meta, done = open_run(path)
    if meta is None:
        append_meta(path, RunMeta(
            kenh=kenh, cau_hinh=cau_hinh,
            bat_dau=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            base_url=base_url, cau_hinh_may_chu=server_config))
    elif meta.cau_hinh != cau_hinh:
        raise ValueError(
            f"{path} đã chạy với cấu hình '{meta.cau_hinh}', không trộn với '{cau_hinh}'")
    elif meta.base_url != base_url:
        raise ValueError(
            f"{path} đã chạy với máy chủ '{meta.base_url}', không trộn với '{base_url}'")
    elif meta.cau_hinh_may_chu is not None and server_config is not None \
            and meta.cau_hinh_may_chu != server_config:
        raise ValueError(
            f"{path}: cấu hình máy chủ hiện tại khác cấu hình đã ghi trong file "
            f"({meta.cau_hinh_may_chu} ≠ {server_config}); không trộn kết quả, hãy ghi ra file mới")
    return done
