"""Ghi file kết quả `eval/results/<ngay>_<cauHinh>.json` đúng hợp đồng showcase."""

from __future__ import annotations

import json
import math
import re
from datetime import date
from pathlib import Path

CAU_HINH_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
NGAY_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
CHI_SO_KEYS = ("tyLeDung", "tyLeGoiToolDung", "soCauSaiSoLieu", "tyLeTuChoiDung",
               "wer", "latencyP50Ms", "latencyP95Ms", "sus")


def write_result(dir, ngay: str, cau_hinh: str, chi_so: dict, mo_ta: str | None = None,
                 chi_tiet: dict | None = None, overwrite: bool = False) -> Path:
    if not NGAY_RE.match(ngay):
        raise ValueError(f"ngay '{ngay}' phải có dạng yyyy-MM-dd")
    try:
        date.fromisoformat(ngay)
    except ValueError:
        raise ValueError(f"ngay '{ngay}' không phải ngày hợp lệ") from None
    if not CAU_HINH_RE.match(cau_hinh):
        raise ValueError(f"cauHinh '{cau_hinh}' phải khớp {CAU_HINH_RE.pattern}")
    for k, v in chi_so.items():
        if k not in CHI_SO_KEYS:
            raise ValueError(f"chỉ số '{k}' không có trong hợp đồng")
        if isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v):
            raise ValueError(f"chỉ số '{k}' phải là số hữu hạn, nhận {v!r}")
    doc: dict = {"ngay": ngay, "cauHinh": cau_hinh}
    if mo_ta:
        doc["moTa"] = mo_ta
    doc["chiSo"] = chi_so
    if chi_tiet:
        doc["chiTiet"] = chi_tiet
    try:
        text = json.dumps(doc, ensure_ascii=False, indent=2, allow_nan=False)
    except ValueError:
        raise ValueError("chiTiet chứa giá trị NaN/vô hạn") from None
    d = Path(dir)
    d.mkdir(parents=True, exist_ok=True)
    path = d / f"{ngay}_{cau_hinh}.json"
    if path.exists() and not overwrite:
        raise FileExistsError(f"{path} đã có; dùng --ghi-de để ghi đè")
    path.write_text(text + "\n", encoding="utf-8")
    return path
