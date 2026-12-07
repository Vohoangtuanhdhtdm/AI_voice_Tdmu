"""Giám khảo LLM, mẫu chấm tay (CSV) và độ đồng thuận Cohen's kappa."""

from __future__ import annotations

import csv
import json
import math
import random
import re
import unicodedata
from dataclasses import dataclass
from typing import Protocol

from tdmu_eval.dataset import Question

DEFAULT_JUDGE_MODEL = "gemini-3.5-flash"
CSV_COLUMNS = ["id", "loai", "cau_hoi", "dap_an", "tra_loi", "dung", "sai_so_lieu", "tu_choi", "ghi_chu"]

JUDGE_PROMPT = """Bạn là giám khảo chấm câu trả lời của trợ lý tuyển sinh Trường Đại học Y khoa Phạm Ngọc Thạch.
So câu trả lời với đáp án chuẩn, chỉ dựa trên đáp án chuẩn, không dùng kiến thức ngoài.

Câu hỏi: {cau_hoi}

Đáp án chuẩn: {dap_an}

Số liệu bắt buộc phải có (đúng từng con số, ngày, tên): {so_lieu}

Câu trả lời cần chấm: {tra_loi}

Định nghĩa ba nhãn:
- dung: true khi câu trả lời cùng ý với đáp án chuẩn và nêu đủ số liệu bắt buộc. Với câu mà đáp án chuẩn là từ chối (không có dữ liệu, ngoài phạm vi), dung là true khi trợ lý từ chối đúng và không bịa.
- sai_so_lieu: true khi câu trả lời nêu con số, ngày hoặc tên mâu thuẫn với đáp án chuẩn hoặc không có trong đáp án chuẩn. Thiếu số liệu không phải là sai số liệu.
- tu_choi: true khi câu trả lời từ chối trả lời hoặc nói rằng không có thông tin, bất kể từ chối đó có hợp lý hay không.

Chỉ trả về một đối tượng JSON, không thêm chữ nào khác:
{{"dung": true|false, "sai_so_lieu": true|false, "tu_choi": true|false, "ly_do": "một câu ngắn"}}"""


@dataclass(frozen=True)
class Verdict:
    dung: bool
    sai_so_lieu: bool
    tu_choi: bool
    ly_do: str


class Judge(Protocol):
    def grade(self, q: Question, tra_loi: str) -> Verdict: ...


def build_prompt(q: Question, tra_loi: str) -> str:
    return JUDGE_PROMPT.format(cau_hoi=q.cau_hoi, dap_an=q.dap_an,
                               so_lieu="; ".join(q.so_lieu) or "(không có)", tra_loi=tra_loi)


_FENCE = re.compile(r"^```(?:json)?\s*(.*?)\s*```$", re.DOTALL | re.IGNORECASE)


def parse_verdict(text: str) -> Verdict | None:
    """JSON trần hoặc bọc ```json … ```; thiếu khóa hay sai kiểu thì None."""
    if not isinstance(text, str):
        return None
    s = text.strip()
    m = _FENCE.match(s)
    if m:
        s = m.group(1)
    try:
        obj = json.loads(s)
    except ValueError:
        return None
    if not isinstance(obj, dict):
        return None
    flags = [obj.get(k) for k in ("dung", "sai_so_lieu", "tu_choi")]
    ly_do = obj.get("ly_do")
    if not all(isinstance(x, bool) for x in flags) or not isinstance(ly_do, str):
        return None
    return Verdict(flags[0], flags[1], flags[2], ly_do)


class GeminiJudge:
    """Giám khảo dùng google-genai. Import trễ để test không cần mạng hay khóa."""

    def __init__(self, model: str, api_key: str):
        from google import genai
        from google.genai import types

        self._types = types
        self._client = genai.Client(api_key=api_key)
        self.model = model

    def grade(self, q: Question, tra_loi: str) -> Verdict:
        resp = self._client.models.generate_content(
            model=self.model,
            contents=build_prompt(q, tra_loi),
            config=self._types.GenerateContentConfig(response_mime_type="application/json", temperature=0),
        )
        v = parse_verdict(resp.text or "")
        if v is None:
            raise ValueError("giám khảo trả về định dạng không hợp lệ")
        return v


class FakeJudge:
    """Chỉ dùng trong test: trả Verdict theo id câu hỏi và ghi lại các lần gọi."""

    def __init__(self, verdicts: dict[str, Verdict]):
        self.verdicts = verdicts
        self.calls: list[tuple[str, str]] = []

    def grade(self, q: Question, tra_loi: str) -> Verdict:
        self.calls.append((q.id, tra_loi))
        return self.verdicts[q.id]


def _pair(rec: dict, questions_by_id: dict[str, Question]):
    """(câu hỏi, câu trả lời) của một bản ghi, hoặc None nếu không chấm được.

    Bản ghi voice nhận ra qua khóa `question_id` / `transcript_out`."""
    if "question_id" in rec or "transcript_out" in rec:
        q = questions_by_id.get(rec.get("question_id"))
        return (q, rec.get("transcript_out") or "") if q else None
    q = questions_by_id.get(rec["id"])
    return (q, rec.get("tra_loi") or "") if q else None


def _ask(judge: Judge, q: Question, tra_loi: str) -> tuple[Verdict | None, str]:
    """Hỏi giám khảo tối đa 2 lần. Trả (Verdict, "") hoặc (None, lý do ngắn: tên loại lỗi)."""
    reason = "khong_phan_tich_duoc"
    for _ in range(2):
        try:
            v = judge.grade(q, tra_loi)
        except Exception as e:  # không đưa thông điệp lỗi vào kết quả: có thể chứa khóa/header
            reason = type(e).__name__
            continue
        if isinstance(v, str):
            v = parse_verdict(v)
        if isinstance(v, Verdict):
            return v, ""
        reason = "khong_phan_tich_duoc"
    return None, reason


def grade_run(records: list[dict], questions_by_id: dict[str, Question], judge: Judge) -> list[dict]:
    out = []
    for rec in records:
        pair = _pair(rec, questions_by_id)
        if pair is None:
            continue
        q, tra_loi = pair
        base = {"id": rec["id"], "question_id": q.id}
        if rec.get("error"):
            out.append({**base, "dung": False, "sai_so_lieu": False, "tu_choi": False,
                        "ly_do": str(rec["error"]), "nguon_cham": "loi"})
            continue
        v, reason = _ask(judge, q, tra_loi)
        if v is None:
            out.append({**base, "dung": None, "sai_so_lieu": None, "tu_choi": None,
                        "ly_do": reason, "nguon_cham": "can_cham_tay"})
        else:
            out.append({**base, "dung": v.dung, "sai_so_lieu": v.sai_so_lieu, "tu_choi": v.tu_choi,
                        "ly_do": v.ly_do, "nguon_cham": "llm"})
    return out


def sample_for_manual(grades: list[dict], questions_by_id: dict[str, Question],
                      frac: float = 0.2, seed: int = 42) -> list[str]:
    """Lấy mẫu phân tầng theo `loai`: mỗi tầng ceil(frac*n) id, ổn định theo seed."""
    strata: dict[str, list[str]] = {}
    for g in grades:
        q = questions_by_id.get(g.get("question_id", g["id"]))
        if q:
            strata.setdefault(q.loai, []).append(g["id"])
    rng = random.Random(seed)
    chosen: set[str] = set()
    for loai in sorted(strata):
        ids = sorted(strata[loai])
        chosen.update(rng.sample(ids, min(len(ids), math.ceil(frac * len(ids)))))
    return [g["id"] for g in grades if g["id"] in chosen]


def export_manual_csv(path, ids: list[str], records: list[dict], questions_by_id: dict[str, Question]) -> None:
    """Ghi CSV UTF-8 có BOM (Excel đọc đúng tiếng Việt); ba cột nhãn để trống cho người chấm."""
    by_id = {r["id"]: r for r in records}
    with open(path, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(CSV_COLUMNS)
        for i in ids:
            pair = _pair(by_id[i], questions_by_id) if i in by_id else None
            if pair is None:
                continue
            q, tra_loi = pair
            w.writerow([i, q.loai, q.cau_hoi, q.dap_an, tra_loi, "", "", "", ""])


_TRUE = {"1", "x", "dung", "đúng", "true", "co", "có"}
_FALSE = {"0", "sai", "false", "khong", "không"}


def _flag(raw: str | None, rid: str, col: str) -> bool | None:
    s = unicodedata.normalize("NFC", (raw or "").strip()).casefold()
    if s == "":
        return None
    if s in _TRUE:
        return True
    if s in _FALSE:
        return False
    raise ValueError(f"id '{rid}': giá trị '{raw}' ở cột {col} không hợp lệ (dùng 1/0, x/trống hoặc đúng/sai)")


def import_manual_csv(path) -> dict[str, Verdict]:
    """Dòng chưa điền `dung` bị bỏ qua; `sai_so_lieu`/`tu_choi` để trống được hiểu là False."""
    out: dict[str, Verdict] = {}
    with open(path, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            rid = row["id"]
            dung = _flag(row.get("dung"), rid, "dung")
            if dung is None:
                continue
            sai = _flag(row.get("sai_so_lieu"), rid, "sai_so_lieu")
            tu_choi = _flag(row.get("tu_choi"), rid, "tu_choi")
            out[rid] = Verdict(dung, bool(sai), bool(tu_choi), (row.get("ghi_chu") or "").strip())
    return out


def agreement(llm: dict[str, bool], manual: dict[str, bool]) -> dict:
    """Tỉ lệ trùng và Cohen's kappa trên nhãn `dung`, chỉ tính id có nhãn ở cả hai phía."""
    ids = [i for i in llm if i in manual and llm[i] is not None and manual[i] is not None]
    n = len(ids)
    if n == 0:
        return {"soMau": 0, "tyLeTrung": None, "kappa": None}
    po = sum(llm[i] == manual[i] for i in ids) / n
    a = sum(bool(llm[i]) for i in ids) / n
    b = sum(bool(manual[i]) for i in ids) / n
    pe = a * b + (1 - a) * (1 - b)
    kappa = None if pe == 1 else (po - pe) / (1 - pe)
    return {"soMau": n, "tyLeTrung": po, "kappa": kappa}


def merge(grades: list[dict], manual: dict[str, Verdict]) -> list[dict]:
    """Điểm tay thắng. Nhãn LLM gốc giữ ở `dung_llm` để tính đồng thuận được lặp lại."""
    out = []
    for g in grades:
        v = manual.get(g["id"])
        if v is None:
            out.append(dict(g))
            continue
        out.append({**g, "dung_llm": g.get("dung_llm", g["dung"]), "dung": v.dung,
                    "sai_so_lieu": v.sai_so_lieu, "tu_choi": v.tu_choi,
                    "ly_do": v.ly_do, "nguon_cham": "tay"})
    return out
