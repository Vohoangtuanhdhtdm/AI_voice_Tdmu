"""Tính SUS + CSAT từ phiếu thử nghiệm người dùng và ghi eval/results/<ngay>_nguoi-dung.json.

    user_study.py user_study/ket_qua.csv [--ngay yyyy-MM-dd] [--mo-ta "..."] [--ghi-de]

CSV có các cột `ma,q1..q10,csat,ghi_chu` (xem user_study/sus_mau.csv); `ma` là mã ẩn danh ND01...
Dưới 30 người thì cảnh báo nhưng vẫn ghi, kèm `chiTiet.duMauToiThieu = false`.
"""

from __future__ import annotations

import argparse
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

from tdmu_eval.results import write_result
from tdmu_eval.sus import load_responses, summarize

HERE = Path(__file__).resolve().parent
VN = timezone(timedelta(hours=7))
CAU_HINH = "nguoi-dung"
MAU_TOI_THIEU = 30


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("csv")
    ap.add_argument("--ngay", help="yyyy-MM-dd; mặc định là hôm nay (giờ Việt Nam)")
    ap.add_argument("--mo-ta")
    ap.add_argument("--ghi-de", action="store_true")
    ap.add_argument("--out-dir", default=str(HERE / "results"))
    args = ap.parse_args(argv)
    try:
        rows = load_responses(args.csv)
        chi_so, chi_tiet = summarize(rows)
        chi_tiet["duMauToiThieu"] = len(rows) >= MAU_TOI_THIEU
        if len(rows) < MAU_TOI_THIEU:
            print(f"Cảnh báo: mới có {len(rows)} người, cần ít nhất {MAU_TOI_THIEU}.", file=sys.stderr)
        ngay = args.ngay or datetime.now(VN).strftime("%Y-%m-%d")
        path = write_result(args.out_dir, ngay, CAU_HINH, chi_so, args.mo_ta, chi_tiet, overwrite=args.ghi_de)
    except (ValueError, FileNotFoundError, FileExistsError) as e:
        print(f"Lỗi: {e}", file=sys.stderr)
        return 2
    print(f"Đã ghi {path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
