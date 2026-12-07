import json

import httpx
import pytest

from tdmu_eval import runlog
from tdmu_eval.dataset import Question
from tdmu_eval.text_runner import ask, run


def make_q(i="q1", text="Điểm chuẩn?"):
    return Question(id=i, chu_de="x", loai="so_lieu", cau_hoi=text, dap_an="d", so_lieu=(),
                    tool_mong_doi=(), nguon="n", hoi_quy=False)


def sse(*events):
    return "".join(f"event: {n}\ndata: {json.dumps(d)}\n\n" for n, d in events).encode()


OK_BODY = sse(
    ("tool_status", {"name": "tra_diem_chuan", "state": "start"}),
    ("delta", {"text": "Xin "}),
    ("tool_status", {"name": "tra_diem_chuan", "state": "end"}),
    ("delta", {"text": "chào"}),
    ("citations", {"items": [{"title": "T"}]}),
    ("done", {"conversationId": "c1", "messageId": "m1"}),
)


def client_for(handler):
    return httpx.Client(transport=httpx.MockTransport(handler))


def ok_handler(request):
    return httpx.Response(200, headers={"content-type": "text/event-stream"}, content=OK_BODY)


def test_ask_collects_text_tools_citations_and_latency():
    ticks = iter([0.0, 0.4, 1.0])
    rec = ask(client_for(ok_handler), "http://t", make_q(), clock=lambda: next(ticks))
    assert rec["tra_loi"] == "Xin chào"
    assert rec["tools"] == ["tra_diem_chuan"]
    assert rec["nguon"] == [{"title": "T"}]
    assert rec["latency_first_ms"] == pytest.approx(400)
    assert rec["latency_total_ms"] == pytest.approx(1000)
    assert rec["conversation_id"] == "c1"
    assert rec["error"] is None


def test_ask_sends_expected_body():
    seen = {}

    def handler(request):
        seen["body"] = json.loads(request.content)
        seen["url"] = str(request.url)
        return ok_handler(request)

    ask(client_for(handler), "http://t/", make_q())
    assert seen["body"] == {"conversationId": None, "message": "Điểm chuẩn?", "scope": "published"}
    assert seen["url"] == "http://t/api/chat"


def test_ask_records_error_event_title():
    body = sse(("error", {"title": "Hết hạn mức"}), ("done", {"conversationId": "c2"}))
    c = client_for(lambda r: httpx.Response(200, content=body))
    rec = ask(c, "http://t", make_q())
    assert rec["error"] == "Hết hạn mức"


def test_run_retries_429_after_60s_up_to_3_times_then_records_error(tmp_path):
    calls = []

    def handler(request):
        calls.append(1)
        return httpx.Response(429, json={"title": "Too many"})

    sleeps = []
    n = run([make_q()], tmp_path / "r.jsonl", client_for(handler), "http://t", "hybrid-tool",
            rpm=15, server_config=None, sleep=sleeps.append)
    assert n == 1
    assert len(calls) == 4
    assert sleeps.count(60) == 3
    _, recs = runlog.read_run(tmp_path / "r.jsonl")
    assert "429" in recs[0]["error"]


def test_run_paces_by_rpm(tmp_path):
    now = [0.0]
    starts = []

    def handler(request):
        starts.append(now[0])
        return ok_handler(request)

    def sleep(s):
        now[0] += s

    run([make_q("q1"), make_q("q2"), make_q("q3")], tmp_path / "r.jsonl", client_for(handler),
        "http://t", "c", rpm=30, server_config=None, sleep=sleep, clock=lambda: now[0])
    assert len(starts) == 3
    assert starts[1] - starts[0] >= 2.0
    assert starts[2] - starts[1] >= 2.0


def test_run_skips_done_ids_and_writes_meta_once(tmp_path):
    calls = []

    def handler(request):
        calls.append(1)
        return ok_handler(request)

    p = tmp_path / "r.jsonl"
    qs = [make_q("q1"), make_q("q2")]
    kw = dict(rpm=600, server_config={"retrievalMode": "hybrid"}, sleep=lambda s: None)
    assert run(qs, p, client_for(handler), "http://t", "c", **kw) == 2
    assert run(qs, p, client_for(handler), "http://t", "c", **kw) == 0
    assert len(calls) == 2
    lines = [json.loads(x) for x in p.read_text().splitlines()]
    assert sum("_meta" in x for x in lines) == 1
    assert lines[0]["_meta"]["cau_hinh_may_chu"] == {"retrievalMode": "hybrid"}
    assert lines[0]["_meta"]["bat_dau"].endswith("Z")


def test_run_rejects_mixed_configuration(tmp_path):
    p = tmp_path / "r.jsonl"
    kw = dict(rpm=600, server_config=None, sleep=lambda s: None)
    run([make_q()], p, client_for(ok_handler), "http://t", "a", **kw)
    with pytest.raises(ValueError):
        run([make_q("q2")], p, client_for(ok_handler), "http://t", "b", **kw)


def test_run_records_network_error_and_continues(tmp_path):
    def handler(request):
        if json.loads(request.content)["message"] == "boom":
            raise httpx.ConnectError("không kết nối được")
        return ok_handler(request)

    p = tmp_path / "r.jsonl"
    run([make_q("q1", "boom"), make_q("q2")], p, client_for(handler), "http://t", "c",
        rpm=600, server_config=None, sleep=lambda s: None)
    _, recs = runlog.read_run(p)
    assert recs[0]["error"] and recs[0]["id"] == "q1"
    assert recs[1]["error"] is None


def test_ask_flags_stream_without_done_as_error():
    body = sse(("delta", {"text": "dở dang"}))
    rec = ask(client_for(lambda r: httpx.Response(200, content=body)), "http://t", make_q())
    assert rec["tra_loi"] == "dở dang"
    assert rec["error"] == "stream ended without done"


def test_run_records_malformed_json_and_continues(tmp_path):
    def handler(request):
        if json.loads(request.content)["message"] == "bad":
            return httpx.Response(200, content=b"event: delta\ndata: {not json\n\n")
        return ok_handler(request)

    p = tmp_path / "r.jsonl"
    n = run([make_q("q1", "bad"), make_q("q2")], p, client_for(handler), "http://t", "c",
            rpm=600, server_config=None, sleep=lambda s: None)
    assert n == 2
    _, recs = runlog.read_run(p)
    assert recs[0]["error"] and "JSONDecodeError" in recs[0]["error"]
    assert recs[1]["error"] is None
    _, done = runlog.open_run(p)
    assert done == {"q2"}
