import json

from tdmu_eval.runlog import RunMeta, append_meta, append_record, open_run, read_run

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
