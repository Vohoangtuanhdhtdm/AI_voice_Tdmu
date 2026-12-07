"""Tính chỉ số từ kết quả thô và ghi eval/results/<ngay>_<cauHinh>.json cho showcase.

    score.py text  runs/A.jsonl [runs/B.jsonl ...] [--ngay yyyy-MM-dd] [--mo-ta "..."] [--ghi-de]
    score.py voice runs/V.jsonl ...

Mỗi file thô cần file điểm `<tên>.grades.jsonl` cạnh nó (tạo bằng `judge.py llm`); riêng voice thì không bắt buộc.
"""

from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

from tdmu_eval.dataset import DatasetError, load_questions
from tdmu_eval.metrics import text_metrics, voice_metrics
from tdmu_eval.results import write_result
from tdmu_eval.runlog import read_run

HERE = Path(__file__).resolve().parent
VN = timezone(timedelta(hours=7))  # Asia/Ho_Chi_Minh, không có DST


class ScoreError(Exception):
    pass


def _ngay_vn(bat_dau: str) -> str:
    t = datetime.fromisoformat(bat_dau.replace("Z", "+00:00"))
    if t.tzinfo is None:
        t = t.replace(tzinfo=timezone.utc)
    return t.astimezone(VN).strftime("%Y-%m-%d")


def _read_grades(path: Path) -> list[dict]:
    return [json.loads(x) for x in path.read_text(encoding="utf-8").splitlines() if x.strip()]


def _check_grades(kenh: str, records: list[dict], grades: list[dict], questions: dict) -> None:
    """Điểm phải khớp bản ghi hiện tại: đủ id, và nhãn `loi` đúng với việc bản ghi có `error`."""
    by_id = {g["id"]: g for g in grades}
    bad = []
    for r in records:
        qid = r["id"] if kenh == "text" else r.get("question_id")
        if qid not in questions:
            continue
        g = by_id.get(r["id"])
        if g is None or bool(r.get("error")) != (g.get("nguon_cham") == "loi"):
            bad.append(r["id"])
    if bad:
        shown = ", ".join(bad[:10]) + (f" (và {len(bad) - 10} id khác)" if len(bad) > 10 else "")
        raise ScoreError("File chấm điểm đã cũ hoặc thiếu — chạy lại `judge.py llm`. Id lệch: " + shown)


def _load(kenh: str, runs: list[str]):
    """Gộp các file thô: bản ghi/điểm của file sau thắng. Trả (meta đầu, ngày sớm nhất, bản ghi, điểm|None)."""
    metas, records, grades = [], {}, {}
    have_grades = True
    missing: list[Path] = []
    for r in runs:
        path = Path(r)
        meta, recs = read_run(path)
        if meta.kenh != kenh:
            raise ScoreError(f"{r}: kênh '{meta.kenh}' không khớp lệnh '{kenh}'")
        metas.append(meta)
        records.update({x["id"]: x for x in recs})
        gp = path.with_suffix(".grades.jsonl")
        if gp.exists():
            grades.update({g["id"]: g for g in _read_grades(gp)})
        else:
            have_grades = False
            missing.append(gp)
            if kenh == "text":
                raise ScoreError(f"chưa có {gp}; chạy `judge.py llm {r}` trước")
    first = metas[0]
    if any(m.cau_hinh != first.cau_hinh for m in metas):
        raise ScoreError("các file có cau_hinh khác nhau: " + ", ".join(sorted({m.cau_hinh for m in metas})))
    if any(m.cau_hinh_may_chu != first.cau_hinh_may_chu for m in metas):
        raise ScoreError("các file có cau_hinh_may_chu khác nhau; không trộn kết quả của hai máy chủ")
    if grades and missing:
        print("Cảnh báo: chỉ một số file voice có điểm chấm; bỏ qua các chỉ số chấm (tyLeDung, ...). "
              "Thiếu: " + ", ".join(str(p) for p in missing), file=sys.stderr)
    earliest = min(metas, key=lambda m: m.bat_dau)
    return first, earliest, list(records.values()), (list(grades.values()) if have_grades else None)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("kenh", choices=["text", "voice"])
    ap.add_argument("runs", nargs="+")
    ap.add_argument("--ngay")
    ap.add_argument("--mo-ta")
    ap.add_argument("--ghi-de", action="store_true")
    ap.add_argument("--questions", default=str(HERE / "questions.jsonl"))
    ap.add_argument("--out-dir", default=str(HERE / "results"))
    args = ap.parse_args(argv)
    try:
        questions = {q.id: q for q in load_questions(args.questions)}
        meta, earliest, records, grades = _load(args.kenh, args.runs)
        if grades is not None:
            _check_grades(args.kenh, records, grades, questions)
        if args.kenh == "text":
            chi_so, chi_tiet = text_metrics(records, grades, questions)
        else:
            chi_so, chi_tiet = voice_metrics(records, grades, questions)
        if chi_tiet.get("canChamTay"):
            print(f"Cảnh báo: còn {chi_tiet['canChamTay']} câu can_cham_tay không tính vào tyLeDung; "
                  "chạy lại `judge.py llm` hoặc chấm tay (`xuat-mau` luôn kèm các câu này) rồi `nhap-tay`.",
                  file=sys.stderr)
        if meta.cau_hinh_may_chu is not None:
            chi_tiet["cauHinhMayChu"] = meta.cau_hinh_may_chu
        path = write_result(args.out_dir, args.ngay or _ngay_vn(earliest.bat_dau), meta.cau_hinh,
                            chi_so, args.mo_ta, chi_tiet, overwrite=args.ghi_de)
    except DatasetError as e:
        print(f"questions.jsonl không hợp lệ:\n{e}", file=sys.stderr)
        return 2
    except (ScoreError, ValueError, FileNotFoundError, FileExistsError) as e:
        print(f"Lỗi: {e}", file=sys.stderr)
        return 2
    print(f"Đã ghi {path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
