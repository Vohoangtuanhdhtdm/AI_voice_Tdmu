"""Chấm điểm SUS (Brooke, 1996) và CSAT từ phiếu thử nghiệm người dùng."""

from __future__ import annotations

import csv
import re
import statistics
from pathlib import Path

MA_RE = re.compile(r"^ND\d{2,}$")
COT_SUS = tuple(f"q{i}" for i in range(1, 11))
COT = ("ma", *COT_SUS, "csat", "ghi_chu")
CSAT_HAI_LONG = 4
DIGITS = 4


def sus_score(answers: list[int]) -> float:
    """Câu lẻ tính `a-1`, câu chẵn tính `5-a`; tổng nhân 2,5 (thang 0–100)."""
    if len(answers) != 10:
        raise ValueError(f"SUS cần đúng 10 câu, nhận {len(answers)}")
    for i, a in enumerate(answers, 1):
        if isinstance(a, bool) or not isinstance(a, int) or not 1 <= a <= 5:
            raise ValueError(f"câu {i}: giá trị {a!r} phải là số nguyên 1–5")
    return sum((a - 1) if i % 2 == 1 else (5 - a) for i, a in enumerate(answers, 1)) * 2.5


def _int_1_5(text: str, ten: str, dong: int) -> int:
    try:
        v = int(text.strip())
    except ValueError:
        raise ValueError(f"dòng {dong}: {ten} '{text}' phải là số nguyên 1–5") from None
    if not 1 <= v <= 5:
        raise ValueError(f"dòng {dong}: {ten} = {v} nằm ngoài 1–5")
    return v


def load_responses(path) -> list[dict]:
    """Đọc CSV `ma,q1..q10,csat,ghi_chu`. Trả list `{ma, answers, csat|None, ghi_chu}`."""
    with Path(path).open(encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        thieu = [c for c in COT if c not in (reader.fieldnames or [])]
        if thieu:
            raise ValueError(f"thiếu cột: {', '.join(thieu)}")
        rows, seen = [], set()
        for dong, r in enumerate(reader, 2):
            if (r["ghi_chu"] or "").strip().startswith("Dòng ví dụ"):
                raise ValueError(f"dòng {dong}: đây là dòng ví dụ của sus_mau.csv; hãy xóa dòng ví dụ trước khi nhập")
            ma = (r["ma"] or "").strip()
            if not MA_RE.match(ma):
                raise ValueError(f"dòng {dong}: mã '{ma}' phải là mã ẩn danh dạng ND01 (không ghi họ tên)")
            if ma in seen:
                raise ValueError(f"dòng {dong}: mã {ma} bị lặp")
            seen.add(ma)
            answers = [_int_1_5(r[c] or "", c, dong) for c in COT_SUS]
            csat = (r["csat"] or "").strip()
            rows.append({"ma": ma, "answers": answers,
                         "csat": _int_1_5(csat, "csat", dong) if csat else None,
                         "ghi_chu": (r["ghi_chu"] or "").strip()})
    return rows


def summarize(rows: list[dict]) -> tuple[dict, dict]:
    if not rows:
        raise ValueError("không có phiếu nào")
    scores = [sus_score(r["answers"]) for r in rows]
    chi_so = {"sus": round(statistics.fmean(scores), 2)}
    chi_tiet: dict = {"soNguoi": len(rows), "susTrungVi": round(statistics.median(scores), 2)}
    csat = [r["csat"] for r in rows if r.get("csat") is not None]
    if csat:
        chi_tiet["csatTrungBinh"] = round(statistics.fmean(csat), 2)
        chi_tiet["tyLeCsatHaiLong"] = round(sum(c >= CSAT_HAI_LONG for c in csat) / len(csat), DIGITS)
    return chi_so, chi_tiet
