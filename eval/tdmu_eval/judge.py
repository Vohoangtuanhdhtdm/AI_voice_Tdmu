"""Giám khảo LLM, mẫu chấm tay (CSV) và độ đồng thuận Cohen's kappa."""

from __future__ import annotations

import csv
import json
import math
import random
import re
import time
import unicodedata
from dataclasses import dataclass
from typing import Protocol

from tdmu_eval.dataset import Question

DEFAULT_JUDGE_MODEL = "gemini-3.5-flash"
# Chờ trước lần thử thứ 2 và thứ 3; tổng cộng 3 lần rồi mới đánh dấu can_cham_tay.
BACKOFF_S = (5, 30)
CSV_COLUMNS = ["id", "loai", "cau_hoi", "dap_an", "tra_loi", "dung", "sai_so_lieu", "tu_choi", "ghi_chu"]

JUDGE_PROMPT = """Bạn là giám khảo chấm câu trả lời của trợ lý tuyển sinh Trường Đại học Thủ Dầu Một (TDMU).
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


def _ask(judge: Judge, q: Question, tra_loi: str, sleep=time.sleep) -> tuple[Verdict | None, str]:
    """Hỏi giám khảo tối đa 3 lần, chờ theo BACKOFF_S giữa các lần.
    Trả (Verdict, "") hoặc (None, lý do ngắn: tên loại lỗi)."""
    reason = "khong_phan_tich_duoc"
    for attempt in range(len(BACKOFF_S) + 1):
        if attempt:
            sleep(BACKOFF_S[attempt - 1])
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


def grade_is_current(rec: dict, g: dict | None) -> bool:
    """Điểm còn dùng được: nhãn `loi` khớp việc bản ghi có `error`, và không phải `can_cham_tay`."""
    if g is None or g.get("nguon_cham") == "can_cham_tay":
        return False
    return bool(rec.get("error")) == (g.get("nguon_cham") == "loi")


def grade_run(records: list[dict], questions_by_id: dict[str, Question], judge: Judge, *,
              existing: dict[str, dict] | None = None, on_grade=None, rpm: float | None = None,
              sleep=time.sleep, clock=time.perf_counter) -> list[dict]:
    """Chấm các bản ghi; trả điểm theo thứ tự bản ghi.

    - `existing`: điểm đã có theo id; điểm còn khớp (xem `grade_is_current`, kể cả điểm tay) được giữ nguyên.
    - `on_grade`: gọi với từng điểm mới ngay khi có (để ghi dần ra file).
    - `rpm`: giới hạn số lần gọi giám khảo mỗi phút (None = không giới hạn)."""
    existing = existing or {}
    interval = 60.0 / rpm if rpm else 0.0
    last_start = None
    out = []
    for rec in records:
        pair = _pair(rec, questions_by_id)
        if pair is None:
            continue
        q, tra_loi = pair
        old = existing.get(rec["id"])
        if grade_is_current(rec, old):
            out.append(old)
            continue
        base = {"id": rec["id"], "question_id": q.id}
        if rec.get("error"):
            g = {**base, "dung": False, "sai_so_lieu": False, "tu_choi": False,
                 "ly_do": str(rec["error"]), "nguon_cham": "loi"}
        else:
            if last_start is not None and interval:
                wait = interval - (clock() - last_start)
                if wait > 0:
                    sleep(wait)
            last_start = clock()
            v, reason = _ask(judge, q, tra_loi, sleep)
            if v is None:
                g = {**base, "dung": None, "sai_so_lieu": None, "tu_choi": None,
                     "ly_do": reason, "nguon_cham": "can_cham_tay"}
            else:
                g = {**base, "dung": v.dung, "sai_so_lieu": v.sai_so_lieu, "tu_choi": v.tu_choi,
                     "ly_do": v.ly_do, "nguon_cham": "llm"}
        if on_grade is not None:
            on_grade(g)
        out.append(g)
    return out


def sample_for_manual(grades: list[dict], questions_by_id: dict[str, Question],
                      frac: float = 0.2, seed: int = 42) -> list[str]:
    """Lấy mẫu phân tầng theo `loai`: mỗi tầng ceil(frac*n) id, ổn định theo seed.

    Bỏ qua câu lỗi (`loi`, không có câu trả lời để chấm) và `can_cham_tay` (xuất riêng, không theo mẫu)."""
    strata: dict[str, list[str]] = {}
    for g in grades:
        if g.get("nguon_cham") in ("loi", "can_cham_tay"):
            continue
        q = questions_by_id.get(g.get("question_id", g["id"]))
        if q:
            strata.setdefault(q.loai, []).append(g["id"])
    rng = random.Random(seed)
    chosen: set[str] = set()
    for loai in sorted(strata):
        ids = sorted(strata[loai])
        chosen.update(rng.sample(ids, min(len(ids), math.ceil(frac * len(ids)))))
    return [g["id"] for g in grades if g["id"] in chosen]


HINT_ID = "#huong_dan"
HINT_TEXT = ("Dòng hướng dẫn, không cần xóa (được bỏ qua khi nhập). Điền cả ba cột dung, sai_so_lieu, tu_choi "
             "cho mỗi câu: 1/x/đúng = có, 0/sai = không. Để trống sai_so_lieu hoặc tu_choi nghĩa là không; "
             "để trống dung thì câu đó coi như chưa chấm.")


def export_manual_csv(path, ids: list[str], records: list[dict], questions_by_id: dict[str, Question]) -> None:
    """Ghi CSV UTF-8 có BOM (Excel đọc đúng tiếng Việt); ba cột nhãn để trống cho người chấm.
    Dòng đầu sau tiêu đề là dòng hướng dẫn (id `#huong_dan`), `import_manual_csv` bỏ qua nó."""
    by_id = {r["id"]: r for r in records}
    with open(path, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(CSV_COLUMNS)
        w.writerow([HINT_ID, "", HINT_TEXT, "", "", "", "", "", ""])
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
    """Dòng chưa điền `dung` và dòng có id bắt đầu bằng `#` (hướng dẫn) bị bỏ qua;
    `sai_so_lieu`/`tu_choi` để trống được hiểu là False."""
    out: dict[str, Verdict] = {}
    with open(path, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            rid = (row["id"] or "").strip()
            if rid.startswith("#"):
                continue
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
    """Điểm tay thắng, trừ điểm `loi` (bản ghi lỗi luôn giữ nhãn `loi` để khớp với trường `error`).
    Nhãn LLM gốc giữ ở `dung_llm` để tính đồng thuận được lặp lại."""
    out = []
    for g in grades:
        v = manual.get(g["id"])
        if v is None or g.get("nguon_cham") == "loi":
            out.append(dict(g))
            continue
        out.append({**g, "dung_llm": g.get("dung_llm", g["dung"]), "dung": v.dung,
                    "sai_so_lieu": v.sai_so_lieu, "tu_choi": v.tu_choi,
                    "ly_do": v.ly_do, "nguon_cham": "tay"})
    return out
