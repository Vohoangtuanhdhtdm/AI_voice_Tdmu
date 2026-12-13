"""Đọc và kiểm tra bộ dữ liệu đánh giá: câu hỏi (questions.jsonl) và mẫu audio (manifest.jsonl)."""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path

LOAI = ("so_lieu", "thong_tin", "khau_ngu", "khong_co_du_lieu", "ngoai_pham_vi", "chuyen_can_bo")
# Loại câu mà trợ lý phải từ chối: không được gọi tool nào.
LOAI_TU_CHOI = ("khong_co_du_lieu", "ngoai_pham_vi")
TOOLS = (
    "tra_lich_tuyen_sinh",
    "chuyen_tiep_can_bo",
    "tra_diem_chuan",
    "tra_to_hop",
    "tim_nganh",
    "tra_hoc_phi",
    "tim_kiem_tri_thuc",
    "tra_chi_tieu",
)
MIEN = ("bac", "trung", "nam")
TAP_AM = ("yen_tinh", "on")

# Ngưỡng độ phủ theo spec.
MIN_CAU_HOI = 300
MIN_MAU_AUDIO = 200
MIN_NGUOI_NOI = 20
HOI_QUY_MIN, HOI_QUY_MAX = 40, 60


class DatasetError(Exception):
    """Gom mọi lỗi định dạng của một file, mỗi lỗi kèm số dòng."""

    def __init__(self, errors: list[str]):
        super().__init__("\n".join(errors))
        self.errors = errors


@dataclass(frozen=True)
class Question:
    id: str
    chu_de: str
    loai: str
    cau_hoi: str
    dap_an: str
    so_lieu: tuple[str, ...]
    tool_mong_doi: tuple[str, ...]
    nguon: str
    hoi_quy: bool


@dataclass(frozen=True)
class AudioSample:
    id: str
    file: str
    transcript: str
    nguoi_noi: str
    mien: str
    tap_am: str
    question_id: str | None


def _read_lines(path):
    """Trả (số dòng bắt đầu từ 1, đối tượng JSON hoặc None, lỗi) cho mọi dòng không trống."""
    with open(path, encoding="utf-8") as f:
        for n, raw in enumerate(f, start=1):
            if not raw.strip():
                continue
            try:
                obj = json.loads(raw)
            except json.JSONDecodeError as e:
                yield n, None, f"dòng {n}: JSON không hợp lệ ({e.msg})"
                continue
            if not isinstance(obj, dict):
                yield n, None, f"dòng {n}: mỗi dòng phải là một đối tượng JSON"
                continue
            yield n, obj, None


def _text(obj, key, n, errors, allow_empty=False):
    v = obj.get(key)
    if not isinstance(v, str):
        errors.append(f"dòng {n}: '{key}' phải là chuỗi")
        return ""
    if not allow_empty and not v.strip():
        errors.append(f"dòng {n}: '{key}' không được để trống")
    return v


def _str_list(obj, key, n, errors):
    v = obj.get(key)
    if not isinstance(v, list) or not all(isinstance(x, str) for x in v):
        errors.append(f"dòng {n}: '{key}' phải là danh sách chuỗi")
        return ()
    return tuple(v)


def load_questions(path) -> list[Question]:
    errors: list[str] = []
    out: list[Question] = []
    seen: set[str] = set()
    for n, obj, err in _read_lines(path):
        if err:
            errors.append(err)
            continue
        e: list[str] = []
        qid = _text(obj, "id", n, e)
        chu_de = _text(obj, "chu_de", n, e)
        loai = _text(obj, "loai", n, e)
        cau_hoi = _text(obj, "cau_hoi", n, e)
        dap_an = _text(obj, "dap_an", n, e)
        nguon = _text(obj, "nguon", n, e)
        so_lieu = _str_list(obj, "so_lieu", n, e)
        tools = _str_list(obj, "tool_mong_doi", n, e)
        hoi_quy = obj.get("hoi_quy")
        if not isinstance(hoi_quy, bool):
            e.append(f"dòng {n}: 'hoi_quy' phải là true/false")
            hoi_quy = False
        if loai and loai not in LOAI:
            e.append(f"dòng {n}: loai '{loai}' không hợp lệ (cho phép: {', '.join(LOAI)})")
        for t in tools:
            if t not in TOOLS:
                e.append(f"dòng {n}: tool '{t}' không có trong backend")
        if loai in LOAI_TU_CHOI and tools:
            e.append(f"dòng {n}: câu loại '{loai}' là câu từ chối nên tool_mong_doi phải rỗng")
        if qid:
            if qid in seen:
                e.append(f"dòng {n}: id '{qid}' bị trùng")
            seen.add(qid)
        errors += e
        if not e:
            out.append(Question(qid, chu_de, loai, cau_hoi, dap_an, so_lieu, tools, nguon, hoi_quy))
    if errors:
        raise DatasetError(errors)
    return out


def load_manifest(path) -> list[AudioSample]:
    errors: list[str] = []
    out: list[AudioSample] = []
    seen: set[str] = set()
    for n, obj, err in _read_lines(path):
        if err:
            errors.append(err)
            continue
        e: list[str] = []
        sid = _text(obj, "id", n, e)
        file = _text(obj, "file", n, e)
        transcript = _text(obj, "transcript", n, e)
        nguoi = _text(obj, "nguoi_noi", n, e)
        mien = _text(obj, "mien", n, e)
        tap_am = _text(obj, "tap_am", n, e)
        qid = obj.get("question_id")
        if qid is not None and not isinstance(qid, str):
            e.append(f"dòng {n}: 'question_id' phải là chuỗi hoặc null")
            qid = None
        if transcript.strip() and not any(c.isalnum() for c in transcript):
            e.append(f"dòng {n}: transcript chỉ có dấu câu")
        if mien and mien not in MIEN:
            e.append(f"dòng {n}: mien '{mien}' không hợp lệ (cho phép: {', '.join(MIEN)})")
        if tap_am and tap_am not in TAP_AM:
            e.append(f"dòng {n}: tap_am '{tap_am}' không hợp lệ (cho phép: {', '.join(TAP_AM)})")
        if sid:
            if sid in seen:
                e.append(f"dòng {n}: id '{sid}' bị trùng")
            seen.add(sid)
        errors += e
        if not e:
            out.append(AudioSample(sid, file, transcript, nguoi, mien, tap_am, qid))
    if errors:
        raise DatasetError(errors)
    return out


def coverage_report(questions: list[Question], samples: list[AudioSample]) -> list[str]:
    """Liệt kê điều còn thiếu so với ngưỡng spec. Rỗng nghĩa là đủ."""
    gaps: list[str] = []
    if len(questions) < MIN_CAU_HOI:
        gaps.append(f"Thiếu câu hỏi: {len(questions)}/{MIN_CAU_HOI}")
    if len(samples) < MIN_MAU_AUDIO:
        gaps.append(f"Thiếu mẫu audio: {len(samples)}/{MIN_MAU_AUDIO}")
    nguoi = {s.nguoi_noi for s in samples}
    if len(nguoi) < MIN_NGUOI_NOI:
        gaps.append(f"Thiếu người nói: {len(nguoi)}/{MIN_NGUOI_NOI}")
    thieu_mien = [m for m in MIEN if m not in {s.mien for s in samples}]
    if thieu_mien:
        gaps.append(f"Thiếu giọng miền: {', '.join(thieu_mien)}")
    thieu_am = [t for t in TAP_AM if t not in {s.tap_am for s in samples}]
    if thieu_am:
        gaps.append(f"Thiếu điều kiện tạp âm: {', '.join(thieu_am)}")
    hq = sum(1 for x in questions if x.hoi_quy)
    if not HOI_QUY_MIN <= hq <= HOI_QUY_MAX:
        gaps.append(f"Bộ hồi quy cần {HOI_QUY_MIN}–{HOI_QUY_MAX} câu, hiện có {hq}")
    return gaps
