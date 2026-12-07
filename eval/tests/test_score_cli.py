import json
from pathlib import Path

import score
from tdmu_eval.runlog import RunMeta, append_meta, append_record

QUESTIONS = [
    {"id": "q1", "chu_de": "x", "loai": "so_lieu", "cau_hoi": "?", "dap_an": "a", "so_lieu": [],
     "tool_mong_doi": ["tra_diem_chuan"], "nguon": "n", "hoi_quy": False},
    {"id": "q2", "chu_de": "x", "loai": "ngoai_pham_vi", "cau_hoi": "?", "dap_an": "a", "so_lieu": [],
     "tool_mong_doi": [], "nguon": "n", "hoi_quy": False},
]


def write_jsonl(path, rows):
    path.write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in rows), encoding="utf-8")


def make_run(tmp_path, name="A", kenh="text", cau_hinh="hybrid-tool", bat_dau="2027-03-01T10:00:00Z",
             server=None, grades=True, ids=("q1", "q2")):
    p = tmp_path / f"{name}.jsonl"
    append_meta(p, RunMeta(kenh, cau_hinh, bat_dau, "http://x", server))
    for i in ids:
        append_record(p, {"id": i, "cau_hoi": "?", "tra_loi": "t", "error": None,
                          "tools": ["tra_diem_chuan"] if i == "q1" else [],
                          "latency_first_ms": 1000.0, "latency_total_ms": 2000.0})
    if grades:
        write_jsonl(tmp_path / f"{name}.grades.jsonl", [
            {"id": i, "question_id": i, "dung": True, "sai_so_lieu": False, "tu_choi": i == "q2",
             "ly_do": "", "nguon_cham": "llm"} for i in ids])
    return p


def run(tmp_path, *args):
    qp = tmp_path / "questions.jsonl"
    write_jsonl(qp, QUESTIONS)
    out = tmp_path / "results"
    code = score.main([*map(str, args), "--questions", str(qp), "--out-dir", str(out)])
    return code, out


def test_text_end_to_end_writes_result(tmp_path):
    a = make_run(tmp_path, server={"retrieval": "hybrid"})
    code, out = run(tmp_path, "text", a, "--mo-ta", "thử")
    assert code == 0
    d = json.loads((out / "2027-03-01_hybrid-tool.json").read_text(encoding="utf-8"))
    assert d["chiSo"]["tyLeDung"] == 1.0
    assert d["chiSo"]["tyLeTuChoiDung"] == 1.0
    assert d["moTa"] == "thử"
    assert d["chiTiet"]["cauHinhMayChu"] == {"retrieval": "hybrid"}
    code, _ = run(tmp_path, "text", a)
    assert code == 2  # đã có file, cần --ghi-de
    code, _ = run(tmp_path, "text", a, "--ghi-de")
    assert code == 0


def test_merges_files_later_wins(tmp_path):
    a = make_run(tmp_path, "A", ids=("q1",))
    b = make_run(tmp_path, "B", ids=("q1", "q2"))
    code, out = run(tmp_path, "text", a, b)
    assert code == 0
    d = json.loads((out / "2027-03-01_hybrid-tool.json").read_text(encoding="utf-8"))
    assert d["chiTiet"]["soCau"] == 2


def test_mixed_server_configs_exit_2(tmp_path, capsys):
    a = make_run(tmp_path, "A", server={"m": 1})
    b = make_run(tmp_path, "B", server={"m": 2})
    code, out = run(tmp_path, "text", a, b)
    assert code == 2 and not out.exists()
    assert "cau_hinh_may_chu" in capsys.readouterr().err


def test_mixed_cau_hinh_and_kenh_exit_2(tmp_path):
    a = make_run(tmp_path, "A")
    b = make_run(tmp_path, "B", cau_hinh="dense")
    assert run(tmp_path, "text", a, b)[0] == 2
    v = make_run(tmp_path, "V", kenh="voice")
    assert run(tmp_path, "text", v)[0] == 2


def test_missing_grades_exit_2(tmp_path, capsys):
    a = make_run(tmp_path, grades=False)
    code, _ = run(tmp_path, "text", a)
    assert code == 2
    assert "judge.py llm" in capsys.readouterr().err


def test_ngay_defaults_to_vietnam_date(tmp_path):
    a = make_run(tmp_path, bat_dau="2027-03-01T18:30:00Z")
    code, out = run(tmp_path, "text", a)
    assert code == 0 and (out / "2027-03-02_hybrid-tool.json").exists()
    a2 = make_run(tmp_path, "A2", bat_dau="2027-03-01T18:30:00Z")
    code, out = run(tmp_path, "text", a2, "--ngay", "2027-04-01")
    assert (out / "2027-04-01_hybrid-tool.json").exists()


def test_voice_without_grades_continues(tmp_path):
    p = tmp_path / "V.jsonl"
    append_meta(p, RunMeta("voice", "live-a", "2027-03-01T10:00:00Z", "http://x", None))
    append_record(p, {"id": "v1", "transcript_chuan": "xin chào", "transcript_in": "xin chào",
                      "transcript_out": "x", "tools": [], "latency_ms": 900.0, "mien": "bac",
                      "tap_am": "on", "nguoi_noi": "N1", "question_id": None, "error": None})
    code, out = run(tmp_path, "voice", p)
    assert code == 0
    d = json.loads((out / "2027-03-01_live-a.json").read_text(encoding="utf-8"))
    assert d["chiSo"]["wer"] == 0.0 and d["chiTiet"]["soMau"] == 1


def _rewrite_grades(tmp_path, rows):
    write_jsonl(tmp_path / "A.grades.jsonl", rows)


def _g(i, nguon="llm"):
    return {"id": i, "question_id": i, "dung": True, "sai_so_lieu": False, "tu_choi": False,
            "ly_do": "", "nguon_cham": nguon}


def test_grade_missing_for_record_exit_2(tmp_path, capsys):
    a = make_run(tmp_path)
    _rewrite_grades(tmp_path, [_g("q1")])
    code, _ = run(tmp_path, "text", a)
    assert code == 2
    err = capsys.readouterr().err
    assert "judge.py llm" in err and "q2" in err


def test_stale_loi_grade_without_error_exit_2(tmp_path):
    a = make_run(tmp_path)
    _rewrite_grades(tmp_path, [_g("q1", "loi"), _g("q2")])
    assert run(tmp_path, "text", a)[0] == 2


def test_error_record_without_loi_grade_exit_2(tmp_path):
    a = make_run(tmp_path)
    append_record(a, {"id": "q1", "cau_hoi": "?", "tra_loi": "", "error": "timeout", "tools": [],
                      "latency_first_ms": None, "latency_total_ms": 1.0})
    assert run(tmp_path, "text", a)[0] == 2
