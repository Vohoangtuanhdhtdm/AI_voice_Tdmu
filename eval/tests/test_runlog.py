import json

import pytest

from tdmu_eval.runlog import RunMeta, append_meta, append_record, begin_run, open_run, read_run

META = RunMeta(kenh="text", cau_hinh="hybrid-tool", bat_dau="2026-12-07T01:00:00Z",
               base_url="http://x", cau_hinh_may_chu=None)


def test_open_run_on_missing_file_returns_none_and_empty_set(tmp_path):
    assert open_run(tmp_path / "a.jsonl") == (None, set())


def test_resume_returns_done_ids(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    append_record(p, {"id": "q1", "error": None})
    append_record(p, {"id": "q2", "error": None})
    meta, done = open_run(p)
    assert meta == META
    assert done == {"q1", "q2"}
    assert json.loads(p.read_text().splitlines()[0])["_meta"]["kenh"] == "text"


def test_records_with_error_are_not_counted_done(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    append_record(p, {"id": "q1", "error": "boom", "v": 1})
    append_record(p, {"id": "q2", "error": None})
    _, done = open_run(p)
    assert done == {"q2"}
    append_record(p, {"id": "q1", "error": None, "v": 2})
    meta, records = read_run(p)
    assert meta == META
    assert [r["id"] for r in records] == ["q1", "q2"]
    assert records[0]["v"] == 2


def test_read_run_skips_torn_trailing_line(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    append_record(p, {"id": "q1", "error": None})
    with p.open("a", encoding="utf-8") as f:
        f.write('{"id": "q2", "tra_l')  # crash giữa lúc ghi, không có xuống dòng
    meta, records = read_run(p)
    assert meta == META
    assert [r["id"] for r in records] == ["q1"]
    assert open_run(p)[1] == {"q1"}


def test_read_run_skips_torn_trailing_line_followed_by_blank_lines(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    with p.open("a", encoding="utf-8") as f:
        f.write('{"id": "q2", \n\n')
    assert read_run(p)[1] == []


def test_read_run_raises_on_malformed_line_in_the_middle(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    with p.open("a", encoding="utf-8") as f:
        f.write("không phải json\n")
    append_record(p, {"id": "q1", "error": None})
    with pytest.raises(json.JSONDecodeError):
        read_run(p)


def test_append_after_torn_line_starts_on_new_line_and_file_stays_readable(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    append_record(p, {"id": "q1", "error": None})
    with p.open("a", encoding="utf-8") as f:
        f.write('{"id": "q2", "tra_l')
    append_record(p, {"id": "q3", "error": None})
    _, records = read_run(p)
    assert [r["id"] for r in records] == ["q1", "q3"]


def test_append_after_complete_line_missing_newline_keeps_that_record(tmp_path):
    p = tmp_path / "a.jsonl"
    append_meta(p, META)
    with p.open("a", encoding="utf-8") as f:
        f.write(json.dumps({"id": "q1", "error": None}))  # đủ JSON nhưng thiếu "\n"
    append_record(p, {"id": "q2", "error": None})
    _, records = read_run(p)
    assert [r["id"] for r in records] == ["q1", "q2"]


def test_begin_run_writes_meta_once_and_returns_done_ids(tmp_path):
    p = tmp_path / "a.jsonl"
    assert begin_run(p, "voice", "live-3-8", "ws://x/ws/live", {"k": 1}) == set()
    append_record(p, {"id": "m1", "error": None})
    assert begin_run(p, "voice", "live-3-8", "ws://x/ws/live", {"k": 1}) == {"m1"}
    lines = [json.loads(x) for x in p.read_text().splitlines()]
    assert sum("_meta" in x for x in lines) == 1
    meta = lines[0]["_meta"]
    assert meta["kenh"] == "voice" and meta["bat_dau"].endswith("Z")
    assert meta["cau_hinh_may_chu"] == {"k": 1}


def test_begin_run_rejects_mixed_configuration(tmp_path):
    p = tmp_path / "a.jsonl"
    begin_run(p, "voice", "a", "ws://x", None)
    with pytest.raises(ValueError):
        begin_run(p, "voice", "b", "ws://x", None)


def test_begin_run_rejects_different_server_config_on_resume(tmp_path):
    p = tmp_path / "a.jsonl"
    begin_run(p, "text", "a", "http://x", {"Rag": "hybrid"})
    with pytest.raises(ValueError, match="cấu hình máy chủ"):
        begin_run(p, "text", "a", "http://x", {"Rag": "dense"})
    # Một bên null (không lấy được cấu hình) thì không so được: cho chạy tiếp
    assert begin_run(p, "text", "a", "http://x", None) == set()


def test_begin_run_rejects_different_base_url_on_resume(tmp_path):
    p = tmp_path / "a.jsonl"
    begin_run(p, "text", "a", "http://x", None)
    with pytest.raises(ValueError, match="http://y"):
        begin_run(p, "text", "a", "http://y", None)
