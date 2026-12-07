"""Chấm câu trả lời bằng giám khảo LLM, xuất/nhập mẫu chấm tay và tính độ đồng thuận.

    judge.py llm runs/X.jsonl [--model M]     -> runs/X.grades.jsonl
    judge.py xuat-mau runs/X.jsonl [--ghi-de] -> runs/X.manual.csv
    judge.py nhap-tay runs/X.jsonl            -> gộp điểm tay vào X.grades.jsonl, in độ đồng thuận
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path

from dotenv import load_dotenv

from tdmu_eval.dataset import DatasetError, load_questions
from tdmu_eval.judge import (
    DEFAULT_JUDGE_MODEL, GeminiJudge, agreement, export_manual_csv, grade_run,
    import_manual_csv, merge, sample_for_manual,
)
from tdmu_eval.runlog import read_run

HERE = Path(__file__).resolve().parent


def _write_grades(path: Path, grades: list[dict]) -> None:
    with path.open("w", encoding="utf-8") as f:
        for g in grades:
            f.write(json.dumps(g, ensure_ascii=False) + "\n")


def _read_grades(path: Path) -> list[dict]:
    if not path.exists():
        raise FileNotFoundError(f"chưa có {path}; chạy `judge.py llm` trước")
    return [json.loads(x) for x in path.read_text(encoding="utf-8").splitlines() if x.strip()]


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="lenh", required=True)
    p = sub.add_parser("llm")
    p.add_argument("run")
    p.add_argument("--model")
    p = sub.add_parser("xuat-mau")
    p.add_argument("run")
    p.add_argument("--ghi-de", action="store_true", help="cho phép ghi đè file CSV đã có (mất điểm tay chưa nhập)")
    p.add_argument("--ty-le", type=float, default=0.2)
    p.add_argument("--seed", type=int, default=42)
    p = sub.add_parser("nhap-tay")
    p.add_argument("run")
    args = ap.parse_args(argv)

    run = Path(args.run)
    grades_path = run.with_suffix(".grades.jsonl")
    csv_path = run.with_suffix(".manual.csv")
    try:
        questions = {q.id: q for q in load_questions(HERE / "questions.jsonl")}
    except DatasetError as e:
        print(e, file=sys.stderr)
        return 1
    _, records = read_run(run)

    if args.lenh == "llm":
        load_dotenv(HERE / ".env")
        key = os.environ.get("GEMINI_API_KEY")
        if not key:
            print("Thiếu GEMINI_API_KEY: đặt trong eval/.env", file=sys.stderr)
            return 2
        model = args.model or os.environ.get("EVAL_JUDGE_MODEL") or DEFAULT_JUDGE_MODEL
        grades = grade_run(records, questions, GeminiJudge(model, key))
        _write_grades(grades_path, grades)
        tay = sum(g["nguon_cham"] == "can_cham_tay" for g in grades)
        print(f"Đã chấm {len(grades)} câu bằng {model} -> {grades_path}; {tay} câu cần chấm tay")
        return 0

    grades = _read_grades(grades_path)
    if args.lenh == "xuat-mau":
        if csv_path.exists() and not args.ghi_de:
            print(f"{csv_path} đã tồn tại; dùng --ghi-de nếu chắc chắn muốn ghi đè", file=sys.stderr)
            return 1
        ids = sample_for_manual(grades, questions, frac=args.ty_le, seed=args.seed)
        export_manual_csv(csv_path, ids, records, questions)
        print(f"Đã xuất {len(ids)} câu -> {csv_path}")
        return 0

    # nhap-tay
    if not csv_path.exists():
        print(f"Không thấy {csv_path}; chạy `judge.py xuat-mau` trước", file=sys.stderr)
        return 1
    try:
        manual = import_manual_csv(csv_path)
    except ValueError as e:
        print(e, file=sys.stderr)
        return 1
    merged = merge(grades, manual)
    _write_grades(grades_path, merged)
    llm = {g["id"]: g.get("dung_llm", g["dung"]) for g in merged if g["id"] in manual}
    res = agreement(llm, {i: v.dung for i, v in manual.items()})
    print(f"Đã gộp {len(manual)} điểm tay vào {grades_path}")
    kappa = "n/a" if res["kappa"] is None else f"{res['kappa']:.3f}"
    ty_le = "n/a" if res["tyLeTrung"] is None else f"{res['tyLeTrung']:.3f}"
    print(f"Đồng thuận: soMau={res['soMau']} tyLeTrung={ty_le} kappa={kappa}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
