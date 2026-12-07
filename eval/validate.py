"""Kiểm tra định dạng questions.jsonl và audio/manifest.jsonl, in báo cáo độ phủ.

Thoát 1 nếu có lỗi định dạng. Với --strict, còn thiếu độ phủ hoặc thiếu file audio cũng thoát 1.
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

from tdmu_eval.dataset import DatasetError, coverage_report, load_manifest, load_questions


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--questions", default="questions.jsonl")
    ap.add_argument("--manifest", default="audio/manifest.jsonl")
    ap.add_argument("--strict", action="store_true", help="thiếu độ phủ hoặc thiếu file audio cũng là lỗi")
    args = ap.parse_args(argv)

    failed = False
    questions, samples = [], []
    for label, path, loader in (
        ("câu hỏi", args.questions, load_questions),
        ("manifest", args.manifest, load_manifest),
    ):
        try:
            data = loader(path)
        except DatasetError as e:
            failed = True
            print(f"LỖI định dạng {label} ({path}):")
            for err in e.errors:
                print(f"  - {err}")
            continue
        except FileNotFoundError:
            failed = True
            print(f"LỖI: không thấy file {path}")
            continue
        if label == "câu hỏi":
            questions = data
        else:
            samples = data

    base = Path(args.manifest).parent
    thieu_file = [s.file for s in samples if not (base / s.file).is_file()]
    if thieu_file:
        print(f"{'LỖI' if args.strict else 'CẢNH BÁO'}: {len(thieu_file)} file audio trong manifest không tồn tại:")
        for f in thieu_file[:20]:
            print(f"  - {f}")
        if len(thieu_file) > 20:
            print(f"  ... và {len(thieu_file) - 20} file khác")
        failed = failed or args.strict

    print(f"Đã đọc {len(questions)} câu hỏi, {len(samples)} mẫu audio.")
    gaps = coverage_report(questions, samples)
    if gaps:
        print("Còn thiếu so với ngưỡng:")
        for g in gaps:
            print(f"  - {g}")
        failed = failed or args.strict
    else:
        print("Độ phủ đạt đủ ngưỡng.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
