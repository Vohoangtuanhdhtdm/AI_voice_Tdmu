"""Phát audio mẫu qua /ws/live. KHÔNG chạy vào máy chủ production (tạo hội thoại thật, tiêu ngân sách phút Live)."""

from __future__ import annotations

import argparse
import asyncio
import os
import re
import sys
from datetime import datetime, timezone
from pathlib import Path

import httpx
from dotenv import load_dotenv

from tdmu_eval.dataset import DatasetError, load_manifest
from tdmu_eval.server import fetch_server_config
from tdmu_eval.voice_runner import http_base_from_ws, run

HERE = Path(__file__).resolve().parent
CAU_HINH_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--ws-url", required=True, help="ví dụ ws://localhost:5000/ws/live")
    ap.add_argument("--base-url", help="gốc HTTP để lấy cấu hình máy chủ (mặc định suy từ --ws-url)")
    ap.add_argument("--cau-hinh", required=True)
    ap.add_argument("--audio-dir", default=str(HERE / "audio"))
    ap.add_argument("--manifest", default=str(HERE / "audio" / "manifest.jsonl"))
    ap.add_argument("--ids", help="danh sách id, cách nhau bằng dấu phẩy")
    ap.add_argument("--limit", type=int)
    ap.add_argument("--per-minute", type=int, default=8,
                    help="số mẫu mỗi phút, nhỏ hơn LivePermitsPerMinute=10 (mặc định 8)")
    ap.add_argument("--out")
    args = ap.parse_args(argv)

    if not CAU_HINH_RE.match(args.cau_hinh):
        ap.error("--cau-hinh phải khớp ^[a-z0-9]+(-[a-z0-9]+)*$")
    if args.per_minute < 1:
        ap.error("--per-minute phải >= 1")
    try:
        base_url = args.base_url or http_base_from_ws(args.ws_url)
        samples = load_manifest(args.manifest)
    except (DatasetError, ValueError) as e:
        print(e, file=sys.stderr)
        return 1
    if args.ids:
        wanted = {s.strip() for s in args.ids.split(",") if s.strip()}
        samples = [s for s in samples if s.id in wanted]
    if args.limit:
        samples = samples[: args.limit]

    out = Path(args.out) if args.out else HERE / "runs" / (
        f"{datetime.now(timezone.utc):%Y%m%d-%H%M}_{args.cau_hinh}_voice.jsonl")

    print("Cảnh báo ngân sách phút Live: 200 mẫu cỡ 10 s, tính cả câu trả lời, mất khoảng 60–100 phút "
          "trên DailyMinuteBudget mặc định 300. Dùng --limit/--ids khi thử.", file=sys.stderr)

    load_dotenv(HERE / ".env")
    email, password = os.getenv("EVAL_ADMIN_EMAIL"), os.getenv("EVAL_ADMIN_PASSWORD")
    server_config = None
    if email and password:
        try:
            with httpx.Client(timeout=90) as client:
                server_config = fetch_server_config(client, base_url, email, password)
        except (RuntimeError, httpx.HTTPError) as e:
            print(f"Cảnh báo: không lấy được cấu hình máy chủ ({e}); ghi null.", file=sys.stderr)
    else:
        print("Cảnh báo: thiếu EVAL_ADMIN_EMAIL/EVAL_ADMIN_PASSWORD; ghi cau_hinh_may_chu: null.",
              file=sys.stderr)

    n = asyncio.run(run(samples, Path(args.audio_dir), out, args.ws_url, args.cau_hinh,
                        args.per_minute, server_config))
    print(f"Đã chạy {n} mẫu, kết quả: {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
