import json

import pytest

from tdmu_eval.results import write_result

CONTRACT = {"tyLeDung", "tyLeGoiToolDung", "soCauSaiSoLieu", "tyLeTuChoiDung",
            "wer", "latencyP50Ms", "latencyP95Ms", "sus"}


def test_write_result_matches_contract(tmp_path):
    p = write_result(tmp_path, "2027-03-01", "hybrid-tool", {"tyLeDung": 0.9, "latencyP50Ms": 1200.5},
                     "Mô tả tiếng Việt", {"soCau": 3})
    assert p.name == "2027-03-01_hybrid-tool.json"
    d = json.loads(p.read_text(encoding="utf-8"))
    assert set(d["chiSo"]) <= CONTRACT
    assert d["ngay"] == "2027-03-01" and d["cauHinh"] == "hybrid-tool"
    assert d["moTa"] == "Mô tả tiếng Việt" and d["chiTiet"] == {"soCau": 3}
    assert "Mô tả" in p.read_text(encoding="utf-8")


def test_optional_fields_omitted(tmp_path):
    p = write_result(tmp_path, "2027-03-01", "a", {}, None, None)
    assert set(json.loads(p.read_text(encoding="utf-8"))) == {"ngay", "cauHinh", "chiSo"}


@pytest.mark.parametrize("ngay,ch,chi_so", [
    ("2027-03-01", "Hybrid", {}), ("2027-03-01", "a_b", {}), ("2027-03-01", "-a", {}),
    ("01/03/2027", "a", {}), ("2027-13-01", "a", {}),
    ("2027-03-01", "a", {"wer": float("nan")}), ("2027-03-01", "a", {"wer": float("inf")}),
    ("2027-03-01", "a", {"khacLa": 1}),
])
def test_rejects_bad_cau_hinh_and_nan(tmp_path, ngay, ch, chi_so):
    with pytest.raises(ValueError):
        write_result(tmp_path, ngay, ch, chi_so, None, None)


def test_refuses_overwrite_without_flag(tmp_path):
    write_result(tmp_path, "2027-03-01", "a", {"wer": 0.1}, None, None)
    with pytest.raises(FileExistsError):
        write_result(tmp_path, "2027-03-01", "a", {"wer": 0.2}, None, None)
    p = write_result(tmp_path, "2027-03-01", "a", {"wer": 0.2}, None, None, overwrite=True)
    assert json.loads(p.read_text(encoding="utf-8"))["chiSo"]["wer"] == 0.2
