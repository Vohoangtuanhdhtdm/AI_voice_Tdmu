"""Chấm câu trả lời bằng giám khảo LLM, xuất/nhập mẫu chấm tay và tính độ đồng thuận.

    judge.py llm runs/X.jsonl [--model M] [--rpm N] [--lam-lai] -> runs/X.grades.jsonl
        ghi từng điểm ngay khi chấm; chạy lại thì bỏ qua câu đã có điểm còn khớp (kể cả điểm tay),
        chấm lại câu `can_cham_tay` và câu có nhãn lỗi lệch; --lam-lai chấm lại toàn bộ
    judge.py xuat-mau runs/X.jsonl [--ghi-de] -> runs/X.manual.csv (mẫu phân tầng + mọi câu can_cham_tay)
    judge.py nhap-tay runs/X.jsonl            -> gộp điểm tay vào X.grades.jsonl, in độ đồng thuận
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from pathlib import Path

from dotenv import load_dotenv

from tdmu_eval.dataset import DatasetError, load_questions
from tdmu_eval.judge import (
    DEFAULT_JUDGE_MODEL, GeminiJudge, agreement, export_manual_csv, grade_run,
    import_manual_csv, merge, sample_for_manual,
)
from tdmu_eval.runlog import append_record, read_run

HERE = Path(__file__).resolve().parent


def _write_grades(path: Path, grades: list[dict]) -> None:
    with path.open("w", encoding="utf-8") as f:
        for g in grades:
            f.write(json.dumps(g, ensure_ascii=False) + "\n")


def _read_grades(path: Path) -> list[dict]:
    if not path.exists():
        raise FileNotFoundError(f"chưa có {path}; chạy `judge.py llm` trước")
    return [json.loads(x) for x in path.read_text(encoding="utf-8").splitlines() if x.strip()]


def _read_partial_grades(path: Path) -> dict[str, dict]:
    """Điểm đã ghi dần của lần chấm trước (có thể bị ngắt): điểm sau thắng, bỏ dòng cuối dở dang."""
    if not path.exists():
        return {}
    out: dict[str, dict] = {}
    lines = [x for x in path.read_text(encoding="utf-8").splitlines() if x.strip()]
    for i, line in enumerate(lines):
        try:
            g = json.loads(line)
        except json.JSONDecodeError:
            if i == len(lines) - 1:
                break
            raise
        out[g["id"]] = g
    return out


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="lenh", required=True)
    p = sub.add_parser("llm")
    p.add_argument("run")
    p.add_argument("--model")
    p.add_argument("--rpm", type=float, default=30, help="số lần gọi giám khảo tối đa mỗi phút (mặc định 30)")
    p.add_argument("--lam-lai", action="store_true", help="bỏ điểm cũ (kể cả điểm tay đã gộp), chấm lại toàn bộ")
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
        if args.lam_lai:
            grades_path.unlink(missing_ok=True)
        existing = _read_partial_grades(grades_path)
        judge = GeminiJudge(model, key)
        grades = grade_run(records, questions, judge, existing=existing,
                           on_grade=lambda g: append_record(grades_path, g),
                           rpm=args.rpm, sleep=time.sleep)
        _write_grades(grades_path, grades)  # viết lại gọn: mỗi id một dòng, theo thứ tự bản ghi
        giu = sum(1 for g in grades if existing.get(g["id"]) is g)
        tay = sum(g["nguon_cham"] == "can_cham_tay" for g in grades)
        print(f"Đã chấm {len(grades) - giu} câu bằng {model}, giữ {giu} điểm cũ -> {grades_path}; "
              f"{tay} câu cần chấm tay")
        return 0

    grades = _read_grades(grades_path)
    if args.lenh == "xuat-mau":
        if csv_path.exists() and not args.ghi_de:
            print(f"{csv_path} đã tồn tại; dùng --ghi-de nếu chắc chắn muốn ghi đè", file=sys.stderr)
            return 1
        ids = sample_for_manual(grades, questions, frac=args.ty_le, seed=args.seed)
        # Câu giám khảo không chấm được luôn cần người chấm; chúng không thuộc mẫu ngẫu nhiên
        # (nhãn LLM là null nên cũng không tính vào độ đồng thuận).
        chua_cham = [g["id"] for g in grades if g.get("nguon_cham") == "can_cham_tay" and g["id"] not in ids]
        export_manual_csv(csv_path, ids + chua_cham, records, questions)
        print(f"Đã xuất {len(ids) + len(chua_cham)} câu -> {csv_path}: {len(ids)} câu mẫu phân tầng "
              f"và {len(chua_cham)} câu can_cham_tay (giám khảo LLM không chấm được)")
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
