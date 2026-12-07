"""Tính chỉ số từ bản ghi thô và điểm chấm: đúng, gọi tool, sai số liệu, từ chối, WER/CER, độ trễ."""

from __future__ import annotations

import unicodedata

import jiwer

from tdmu_eval.dataset import LOAI_TU_CHOI, MIEN, TAP_AM, Question
from tdmu_eval.judge import agreement

RATE_DIGITS = 4
LATENCY_DIGITS = 1


def normalize(text: str) -> str:
    """NFC, chữ thường, dấu câu Unicode thành khoảng trắng, gộp khoảng trắng."""
    s = unicodedata.normalize("NFC", text or "").casefold()
    s = "".join(" " if unicodedata.category(c).startswith("P") else c for c in s)
    return " ".join(s.split())


def wer_cer(refs: list[str], hyps: list[str]) -> tuple[float, float]:
    """WER và CER cấp corpus trên văn bản đã chuẩn hóa. Cặp có tham chiếu rỗng bị bỏ qua
    (jiwer không nhận); hypothesis rỗng được giữ và bị tính lỗi bằng toàn bộ số từ."""
    pairs = [(normalize(r), normalize(h or "")) for r, h in zip(refs, hyps)]
    pairs = [(r, h) for r, h in pairs if r]
    if not pairs:
        raise ValueError("không có cặp tham chiếu/giả thuyết hợp lệ để tính WER")
    rs, hs = [p[0] for p in pairs], [p[1] for p in pairs]
    return float(jiwer.wer(rs, hs)), float(jiwer.cer(rs, hs))


def percentile(values: list[float], q: float) -> float:
    if not values:
        raise ValueError("danh sách rỗng")
    s = sorted(values)
    idx = (len(s) - 1) * q
    lo = int(idx)
    hi = min(lo + 1, len(s) - 1)
    return s[lo] + (s[hi] - s[lo]) * (idx - lo)


def _rate(num: int, den: int) -> float | None:
    return round(num / den, RATE_DIGITS) if den else None


def _latency(chi_so: dict, values: list[float]) -> None:
    if values:
        chi_so["latencyP50Ms"] = round(percentile(values, 0.5), LATENCY_DIGITS)
        chi_so["latencyP95Ms"] = round(percentile(values, 0.95), LATENCY_DIGITS)


def _graded(pairs: list[tuple[dict, Question]], grades: list[dict]) -> tuple[dict, dict]:
    """Bốn chỉ số chấm trên các cặp (bản ghi, câu hỏi). Điểm khớp bản ghi qua `id` của bản ghi."""
    by_id = {g["id"]: g for g in grades}
    chi_so: dict = {}
    dung_n = dung_d = sai = labeled = tc_n = tc_d = tool_n = tool_d = tool_all_n = tool_all_d = tay = 0
    per_loai: dict[str, dict[str, int]] = {}
    for rec, q in pairs:
        g = by_id.get(rec["id"], {})
        if g.get("nguon_cham") == "can_cham_tay":
            tay += 1
        err = bool(rec.get("error"))
        # Câu lỗi tính là sai dù thiếu điểm; câu chưa có điểm (hoặc cần chấm tay) bị loại khỏi mẫu số.
        dung = False if err else g.get("dung")
        tu_choi = False if err else g.get("tu_choi")
        sai_so = False if err else g.get("sai_so_lieu")
        if dung is not None:
            dung_d += 1
            dung_n += bool(dung)
            labeled += 1
            sai += bool(sai_so)
            st = per_loai.setdefault(q.loai, {"soCau": 0, "d": 0, "n": 0})
            st["d"] += 1
            st["n"] += bool(dung)
        if q.loai in LOAI_TU_CHOI and tu_choi is not None:
            tc_d += 1
            tc_n += bool(tu_choi)
        if q.tool_mong_doi:
            # Spec 1.2: chỉ số chính tính trên câu hỏi số liệu; số trên mọi câu có tool để ở chiTiet.
            ok_tool = (not err) and set(q.tool_mong_doi) <= set(rec.get("tools") or [])
            tool_all_d += 1
            tool_all_n += ok_tool
            if q.loai == "so_lieu":
                tool_d += 1
                tool_n += ok_tool
    for rec, q in pairs:
        per_loai.setdefault(q.loai, {"soCau": 0, "d": 0, "n": 0})["soCau"] += 1
    for key, val in (("tyLeDung", _rate(dung_n, dung_d)), ("tyLeGoiToolDung", _rate(tool_n, tool_d)),
                     ("tyLeTuChoiDung", _rate(tc_n, tc_d))):
        if val is not None:
            chi_so[key] = val
    if labeled:
        chi_so["soCauSaiSoLieu"] = sai
    theo_loai = {}
    for loai, st in sorted(per_loai.items()):
        e = {"soCau": st["soCau"]}
        r = _rate(st["n"], st["d"])
        if r is not None:
            e["tyLeDung"] = r
        theo_loai[loai] = e
    chi_tiet = {"canChamTay": tay, "theoLoai": theo_loai}
    tool_all = _rate(tool_all_n, tool_all_d)
    if tool_all is not None:
        chi_tiet["tyLeGoiToolDungTatCa"] = tool_all
    manual = [g for g in grades if g.get("nguon_cham") == "tay" and isinstance(g.get("dung_llm"), bool)
              and g["id"] in {r["id"] for r, _ in pairs}]
    if manual:
        ag = agreement({g["id"]: g["dung_llm"] for g in manual}, {g["id"]: g["dung"] for g in manual})
        chi_tiet["dongThuan"] = {
            "soMau": ag["soMau"],
            "tyLeTrung": None if ag["tyLeTrung"] is None else round(ag["tyLeTrung"], RATE_DIGITS),
            "kappa": None if ag["kappa"] is None else round(ag["kappa"], RATE_DIGITS),
        }
    return chi_so, chi_tiet


def text_metrics(records: list[dict], grades: list[dict],
                 questions_by_id: dict[str, Question]) -> tuple[dict, dict]:
    pairs = [(r, questions_by_id[r["id"]]) for r in records if r["id"] in questions_by_id]
    chi_so, chi_tiet = _graded(pairs, grades)
    _latency(chi_so, [r["latency_first_ms"] for r, _ in pairs
                      if not r.get("error") and r.get("latency_first_ms") is not None])
    chi_tiet = {"soCau": len(pairs), "soLoi": sum(bool(r.get("error")) for r, _ in pairs), **chi_tiet}
    return chi_so, chi_tiet


def _group_wer(ok: list[dict], key: str, values: tuple[str, ...]) -> dict[str, float]:
    out = {}
    for v in values:
        grp = [r for r in ok if r.get(key) == v]
        if grp:
            try:
                out[v] = round(wer_cer([r["transcript_chuan"] for r in grp],
                                       [r.get("transcript_in") or "" for r in grp])[0], RATE_DIGITS)
            except ValueError:
                pass
    return out


def voice_metrics(records: list[dict], grades: list[dict] | None,
                  questions_by_id: dict[str, Question]) -> tuple[dict, dict]:
    ok = [r for r in records if not r.get("error")]
    chi_so: dict = {}
    chi_tiet: dict = {"soMau": len(records), "soLoi": len(records) - len(ok)}
    try:
        wer, cer = wer_cer([r["transcript_chuan"] for r in ok], [r.get("transcript_in") or "" for r in ok])
        chi_so["wer"] = round(wer, RATE_DIGITS)
        chi_tiet["cer"] = round(cer, RATE_DIGITS)
    except ValueError:
        pass
    chi_tiet["werTheoMien"] = _group_wer(ok, "mien", MIEN)
    chi_tiet["werTheoTapAm"] = _group_wer(ok, "tap_am", TAP_AM)
    _latency(chi_so, [r["latency_ms"] for r in ok if r.get("latency_ms") is not None])
    if grades is not None:
        pairs = [(r, questions_by_id[r["question_id"]]) for r in records
                 if r.get("question_id") in questions_by_id]
        graded, detail = _graded(pairs, grades)
        chi_so.update(graded)
        chi_tiet.update({k: v for k, v in detail.items()})
    return chi_so, chi_tiet
