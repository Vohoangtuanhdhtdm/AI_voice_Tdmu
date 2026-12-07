import csv
import json

import pytest

import user_study
from tdmu_eval.sus import load_responses, summarize, sus_score

HEADER = ["ma", *[f"q{i}" for i in range(1, 11)], "csat", "ghi_chu"]


def write_csv(path, rows):
    with path.open("w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(HEADER)
        w.writerows(rows)


def row(ma, answers, csat="", ghi_chu=""):
    return [ma, *answers, csat, ghi_chu]


def test_sus_all_neutral_is_50():
    assert sus_score([3] * 10) == 50.0


def test_sus_best_is_100():
    assert sus_score([5, 1] * 5) == 100.0
    assert sus_score([1, 5] * 5) == 0.0


def test_sus_rejects_wrong_length_and_out_of_range():
    with pytest.raises(ValueError):
        sus_score([3] * 9)
    with pytest.raises(ValueError):
        sus_score([3] * 11)
    with pytest.raises(ValueError):
        sus_score([3] * 9 + [6])
    with pytest.raises(ValueError):
        sus_score([0] + [3] * 9)
    with pytest.raises(ValueError):
        sus_score([3] * 9 + [2.5])


def test_load_rejects_non_anonymous_code(tmp_path):
    p = tmp_path / "kq.csv"
    write_csv(p, [row("ND01", [3] * 10), row("Nguyễn Văn A", [3] * 10)])
    with pytest.raises(ValueError, match="dòng 3"):
        load_responses(p)


def test_load_reports_line_for_bad_answer_and_missing_columns(tmp_path):
    p = tmp_path / "kq.csv"
    write_csv(p, [row("ND01", [3] * 9 + [7])])
    with pytest.raises(ValueError, match="dòng 2"):
        load_responses(p)
    p.write_text("ma,q1\nND01,3\n", encoding="utf-8")
    with pytest.raises(ValueError, match="cột"):
        load_responses(p)


def test_summarize_csat_optional():
    rows = [{"ma": "ND01", "answers": [3] * 10, "csat": None, "ghi_chu": ""},
            {"ma": "ND02", "answers": [5, 1] * 5, "csat": None, "ghi_chu": ""}]
    chi_so, chi_tiet = summarize(rows)
    assert chi_so == {"sus": 75.0}
    assert chi_tiet["soNguoi"] == 2 and chi_tiet["susTrungVi"] == 75.0
    assert "csatTrungBinh" not in chi_tiet and "tyLeCsatHaiLong" not in chi_tiet
    rows[0]["csat"], rows[1]["csat"] = 3, 5
    _, chi_tiet = summarize(rows)
    assert chi_tiet["csatTrungBinh"] == 4.0 and chi_tiet["tyLeCsatHaiLong"] == 0.5


def test_user_study_cli_flags_under_30(tmp_path, capsys):
    p = tmp_path / "kq.csv"
    write_csv(p, [row(f"ND{i:02d}", [4, 2] * 5, "5") for i in range(1, 4)])
    out = tmp_path / "results"
    code = user_study.main([str(p), "--ngay", "2027-03-01", "--out-dir", str(out)])
    assert code == 0
    assert "30" in capsys.readouterr().err
    doc = json.loads((out / "2027-03-01_nguoi-dung.json").read_text(encoding="utf-8"))
    assert doc["chiSo"] == {"sus": 75.0}
    assert doc["chiTiet"]["duMauToiThieu"] is False and doc["chiTiet"]["soNguoi"] == 3
    assert user_study.main([str(p), "--ngay", "2027-03-01", "--out-dir", str(out)]) == 2
    assert user_study.main([str(p), "--ngay", "2027-03-01", "--out-dir", str(out), "--ghi-de"]) == 0


def test_user_study_cli_30_people_and_errors(tmp_path, capsys):
    p = tmp_path / "kq.csv"
    write_csv(p, [row(f"ND{i:02d}", [3] * 10) for i in range(1, 31)])
    out = tmp_path / "results"
    assert user_study.main([str(p), "--ngay", "2027-03-01", "--out-dir", str(out)]) == 0
    doc = json.loads((out / "2027-03-01_nguoi-dung.json").read_text(encoding="utf-8"))
    assert doc["chiTiet"]["duMauToiThieu"] is True
    assert user_study.main([str(tmp_path / "none.csv"), "--out-dir", str(out)]) == 2
    write_csv(p, [])
    assert user_study.main([str(p), "--out-dir", str(out)]) == 2


def test_load_rejects_example_row_from_template(tmp_path):
    p = tmp_path / "kq.csv"
    write_csv(p, [row("ND02", [3] * 10), row("ND01", [3] * 10, ghi_chu="Dòng ví dụ: xóa trước khi dùng.")])
    with pytest.raises(ValueError, match="dòng 3.*xóa dòng ví dụ"):
        load_responses(p)


def test_template_example_row_is_rejected():
    from pathlib import Path
    with pytest.raises(ValueError, match="dòng 2"):
        load_responses(Path(user_study.__file__).parent / "user_study" / "sus_mau.csv")
