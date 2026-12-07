"""Chạy bộ câu hỏi qua /api/chat. KHÔNG chạy vào máy chủ production (tạo hội thoại và ticket thật)."""

from __future__ import annotations

import argparse
import os
import re
import sys
from datetime import datetime, timezone
from pathlib import Path

import httpx
from dotenv import load_dotenv

from tdmu_eval.dataset import DatasetError, load_questions
from tdmu_eval.server import fetch_server_config
from tdmu_eval.text_runner import run

HERE = Path(__file__).resolve().parent
CAU_HINH_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--base-url", required=True)
    ap.add_argument("--cau-hinh", required=True)
    ap.add_argument("--subset", choices=["hoi-quy"])
    ap.add_argument("--ids", help="danh sách id, cách nhau bằng dấu phẩy")
    ap.add_argument("--limit", type=int)
    ap.add_argument("--rpm", type=int, default=15)
    ap.add_argument("--out")
    args = ap.parse_args(argv)

    if not CAU_HINH_RE.match(args.cau_hinh):
        ap.error("--cau-hinh phải khớp ^[a-z0-9]+(-[a-z0-9]+)*$")
    if args.rpm < 1:
        ap.error("--rpm phải >= 1")

    try:
        questions = load_questions(HERE / "questions.jsonl")
    except DatasetError as e:
        print(e, file=sys.stderr)
        return 1
    if args.subset == "hoi-quy":
        questions = [q for q in questions if q.hoi_quy]
    if args.ids:
        wanted = {s.strip() for s in args.ids.split(",") if s.strip()}
        questions = [q for q in questions if q.id in wanted]
    if args.limit:
        questions = questions[: args.limit]

    out = Path(args.out) if args.out else HERE / "runs" / (
        f"{datetime.now(timezone.utc):%Y%m%d-%H%M}_{args.cau_hinh}_text.jsonl")

    load_dotenv(HERE / ".env")
    email, password = os.getenv("EVAL_ADMIN_EMAIL"), os.getenv("EVAL_ADMIN_PASSWORD")
    with httpx.Client(timeout=90) as client:
        server_config = None
        if email and password:
            try:
                server_config = fetch_server_config(client, args.base_url, email, password)
            except (RuntimeError, httpx.HTTPError) as e:
                print(f"Cảnh báo: không lấy được cấu hình máy chủ ({e}); ghi null.", file=sys.stderr)
        else:
            print("Cảnh báo: thiếu EVAL_ADMIN_EMAIL/EVAL_ADMIN_PASSWORD; ghi cau_hinh_may_chu: null.",
                  file=sys.stderr)
        n = run(questions, out, client, args.base_url, args.cau_hinh, args.rpm, server_config)
    print(f"Đã chạy {n} câu, kết quả: {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
