import csv

import pytest

from tdmu_eval.dataset import Question
from tdmu_eval.judge import (
    FakeJudge, Verdict, agreement, build_prompt, export_manual_csv, grade_run,
    import_manual_csv, merge, parse_verdict, sample_for_manual,
)


def no_sleep(_s):
    pass


def q(qid, loai="so_lieu", so_lieu=("25,5",)):
    return Question(qid, "diem_chuan", loai, f"Câu hỏi {qid}?", f"Đáp án {qid}", tuple(so_lieu), (), "nguon", False)


V_OK = Verdict(True, False, False, "ổn")


def text_rec(qid, **kw):
    return {"id": qid, "cau_hoi": "x", "tra_loi": f"Trả lời {qid}", "tools": [], "error": None, **kw}


def test_parse_verdict_accepts_fenced_json():
    raw = '```json\n{"dung": true, "sai_so_lieu": false, "tu_choi": false, "ly_do": "khớp"}\n```'
    assert parse_verdict(raw) == Verdict(True, False, False, "khớp")
    assert parse_verdict('{"dung": false, "sai_so_lieu": true, "tu_choi": false, "ly_do": ""}').sai_so_lieu is True


@pytest.mark.parametrize("raw", [
    "", "rác", "[1]", '{"dung": true}',
    '{"dung": "true", "sai_so_lieu": false, "tu_choi": false, "ly_do": "x"}',
    '{"dung": 1, "sai_so_lieu": false, "tu_choi": false, "ly_do": "x"}',
    '{"dung": true, "sai_so_lieu": false, "tu_choi": false, "ly_do": 5}',
])
def test_parse_verdict_rejects_missing_keys_and_non_bool(raw):
    assert parse_verdict(raw) is None


def test_prompt_contains_question_reference_figures_and_answer():
    cau = q("a", so_lieu=("25,5", "A00"))
    p = build_prompt(cau, "TL-XYZ")
    for s in ("Câu hỏi a?", "Đáp án a", "25,5; A00", "TL-XYZ", "sai_so_lieu", "tu_choi"):
        assert s in p


def test_prompt_names_tdmu():
    p = build_prompt(q("a"), "x")
    assert "Thủ Dầu Một" in p
    assert "Phạm Ngọc Thạch" not in p


class Boom(FakeJudge):
    def grade(self, qq, tra_loi):
        raise AssertionError("không được gọi giám khảo")


def test_grade_run_skips_error_records_without_calling_judge():
    qs = {"a": q("a")}
    out = grade_run([text_rec("a", error="HTTP 500")], qs, Boom({}))
    assert out == [{"id": "a", "question_id": "a", "dung": False, "sai_so_lieu": False, "tu_choi": False,
                    "ly_do": "HTTP 500", "nguon_cham": "loi"}]


def test_grade_run_text_and_voice_records():
    qs = {"a": q("a"), "b": q("b")}
    judge = FakeJudge({"a": V_OK, "b": Verdict(False, True, False, "sai số")})
    voice = {"id": "au1", "question_id": "b", "transcript_out": "Trả lời b", "error": None}
    skipped = [
        {"id": "au2", "question_id": None, "transcript_out": "x", "error": None},
        {"id": "au3", "question_id": "zzz", "transcript_out": "x", "error": None},
    ]
    out = grade_run([text_rec("a"), voice, *skipped], qs, judge)
    assert [g["id"] for g in out] == ["a", "au1"]
    assert out[1]["dung"] is False and out[1]["sai_so_lieu"] is True and out[1]["nguon_cham"] == "llm"
    assert out[0]["question_id"] == "a" and out[1]["question_id"] == "b"
    assert judge.calls == [("a", "Trả lời a"), ("b", "Trả lời b")]


def test_grade_run_retries_once_then_succeeds():
    class Flaky:
        n = 0

        def grade(self, qq, tra_loi):
            self.n += 1
            if self.n == 1:
                raise TimeoutError("secret-key-123")
            return V_OK

    out = grade_run([text_rec("a")], {"a": q("a")}, Flaky(), sleep=no_sleep)
    assert out[0]["nguon_cham"] == "llm" and out[0]["dung"] is True


def test_grade_run_marks_can_cham_tay_after_three_bad_responses():
    class Garbage:
        n = 0

        def grade(self, qq, tra_loi):
            self.n += 1
            return "không phải json"

    class Raises:
        def grade(self, qq, tra_loi):
            raise RuntimeError("Authorization: Bearer secret-key-123")

    g = Garbage()
    out = grade_run([text_rec("a")], {"a": q("a")}, g, sleep=no_sleep)
    assert g.n == 3
    assert out[0]["nguon_cham"] == "can_cham_tay"
    assert out[0]["dung"] is None and out[0]["sai_so_lieu"] is None and out[0]["tu_choi"] is None
    out = grade_run([text_rec("a")], {"a": q("a")}, Raises(), sleep=no_sleep)
    assert out[0]["ly_do"] == "RuntimeError"
    assert "secret" not in str(out)


def test_backoff_waits_5_then_30_seconds_over_three_attempts():
    class Raises:
        n = 0

        def grade(self, qq, tra_loi):
            self.n += 1
            raise TimeoutError("quá hạn")

    waits = []
    j = Raises()
    out = grade_run([text_rec("a")], {"a": q("a")}, j, sleep=waits.append)
    assert j.n == 3
    assert waits == [5, 30]
    assert out[0]["nguon_cham"] == "can_cham_tay"


def test_backoff_stops_sleeping_after_success():
    class Flaky:
        n = 0

        def grade(self, qq, tra_loi):
            self.n += 1
            if self.n < 3:
                raise TimeoutError("x")
            return V_OK

    waits = []
    out = grade_run([text_rec("a")], {"a": q("a")}, Flaky(), sleep=waits.append)
    assert waits == [5, 30] and out[0]["nguon_cham"] == "llm"


def test_grade_run_paces_judge_calls_by_rpm():
    now = [0.0]
    waits = []

    def sleep(s):
        waits.append(s)
        now[0] += s

    qs = {i: q(i) for i in "abc"}
    recs = [text_rec("a"), text_rec("b", error="HTTP 500"), text_rec("c")]
    grade_run(recs, qs, FakeJudge({"a": V_OK, "c": V_OK}), rpm=30, sleep=sleep, clock=lambda: now[0])
    assert waits == [2.0]  # chỉ giãn giữa hai lần gọi giám khảo; câu lỗi không gọi


def _llm(i, nguon="llm", dung=True):
    return {"id": i, "question_id": i, "dung": dung, "sai_so_lieu": False, "tu_choi": False,
            "ly_do": "", "nguon_cham": nguon}


def test_grade_run_resume_skips_consistent_grades_and_reports_new_ones():
    qs = {i: q(i) for i in "abcde"}
    recs = [text_rec("a"), text_rec("b"), text_rec("c"), text_rec("d"), text_rec("e", error="HTTP 500")]
    existing = {
        "a": _llm("a"),                                    # đã chấm, khớp: giữ
        "b": {**_llm("b", "tay", dung=False), "dung_llm": True},  # điểm tay khớp: giữ, không chấm lại
        "c": {**_llm("c", "can_cham_tay"), "dung": None},   # cần chấm tay: chấm lại
        "d": _llm("d", "loi"),                             # nhãn loi nhưng bản ghi hết lỗi: chấm lại
        "e": _llm("e"),                                    # bản ghi lỗi nhưng điểm llm: chấm lại thành loi
    }
    judge = FakeJudge({"c": V_OK, "d": Verdict(False, False, True, "từ chối")})
    new = []
    out = grade_run(recs, qs, judge, existing=existing, on_grade=new.append, sleep=no_sleep)
    assert [c[0] for c in judge.calls] == ["c", "d"]
    assert [g["id"] for g in out] == ["a", "b", "c", "d", "e"]
    assert out[0] == existing["a"] and out[1] == existing["b"]
    assert out[2]["nguon_cham"] == "llm" and out[3]["tu_choi"] is True
    assert out[4]["nguon_cham"] == "loi"
    assert [g["id"] for g in new] == ["c", "d", "e"]


def make_grades(spec):
    qs, grades = {}, []
    for loai, n in spec:
        for i in range(n):
            cau = q(f"{loai}-{i}", loai)
            qs[cau.id] = cau
            grades.append({"id": cau.id, "dung": True, "nguon_cham": "llm"})
    return qs, grades


def test_sample_for_manual_is_stratified_deterministic_and_at_least_one_per_loai():
    qs, grades = make_grades([("so_lieu", 10), ("ngoai_pham_vi", 3)])
    ids = sample_for_manual(grades, qs, frac=0.2, seed=42)
    assert sum(i.startswith("so_lieu") for i in ids) == 2
    assert sum(i.startswith("ngoai_pham_vi") for i in ids) == 1
    assert ids == sample_for_manual(grades, qs, frac=0.2, seed=42)
    qs1, grades1 = make_grades([("khau_ngu", 1)])
    assert len(sample_for_manual(grades1, qs1)) == 1


def test_sample_for_manual_excludes_error_and_can_cham_tay_grades():
    qs = {i: q(i, "khau_ngu") for i in ("loi1", "tay1", "ok1")}
    grades = [{"id": "loi1", "dung": False, "nguon_cham": "loi"},
              {"id": "tay1", "dung": None, "nguon_cham": "can_cham_tay"},
              {"id": "ok1", "dung": True, "nguon_cham": "llm"}]
    assert sample_for_manual(grades, qs, frac=1.0) == ["ok1"]


def test_sample_for_manual_voice_grades_use_question_id():
    qs = {"a": q("a")}
    grades = [{"id": "au1", "question_id": "a", "dung": True}]
    assert sample_for_manual(grades, qs) == ["au1"]


def test_manual_csv_roundtrip_with_vietnamese_and_blank_rows(tmp_path):
    qs = {"a": q("a"), "b": q("b", "ngoai_pham_vi"), "c": q("c")}
    recs = [text_rec("a", tra_loi="Điểm chuẩn, \"CNTT\" là 25,5\nxuống dòng"), text_rec("b"),
            {"id": "au1", "question_id": "c", "transcript_out": "Giọng nói", "error": None}]
    path = tmp_path / "x.manual.csv"
    export_manual_csv(path, ["a", "b", "au1"], recs, qs)
    raw = path.read_bytes()
    assert raw.startswith(b"\xef\xbb\xbf")
    with open(path, encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    hint = rows.pop(0)  # dòng hướng dẫn ngay dưới tiêu đề
    assert hint["id"].startswith("#")
    assert "trống" in hint["cau_hoi"] and "không" in hint["cau_hoi"]
    hint.update(dung="1")  # người chấm lỡ điền vào dòng hướng dẫn: vẫn bị bỏ qua
    assert list(rows[0]) == ["id", "loai", "cau_hoi", "dap_an", "tra_loi", "dung", "sai_so_lieu", "tu_choi", "ghi_chu"]
    assert rows[0]["tra_loi"].startswith("Điểm chuẩn") and rows[2]["tra_loi"] == "Giọng nói"
    assert rows[2]["loai"] == "so_lieu" and rows[0]["dung"] == ""
    # Người chấm điền
    rows[0].update(dung="1", sai_so_lieu="0", tu_choi="", ghi_chu="ổn")
    rows[1].update(dung="Sai", sai_so_lieu="x", tu_choi="")
    rows[2].update(dung="đúng")  # sai_so_lieu / tu_choi trống = False
    rows.append(dict(rows[0], id="d", dung=""))  # dòng chưa chấm
    rows[3].update(dung="", sai_so_lieu="", tu_choi="")
    with open(path, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows([hint, *rows])
    m = import_manual_csv(path)
    assert set(m) == {"a", "b", "au1"}
    assert m["a"] == Verdict(True, False, False, "ổn")
    assert m["b"] == Verdict(False, True, False, "")
    assert m["au1"] == Verdict(True, False, False, "")


def test_export_manual_csv_refuses_nothing_but_import_rejects_bad_value(tmp_path):
    path = tmp_path / "x.csv"
    path.write_text("id,dung,sai_so_lieu,tu_choi,ghi_chu\na,có lẽ,,,\n", encoding="utf-8-sig")
    with pytest.raises(ValueError, match="a"):
        import_manual_csv(path)


def test_agreement_known_values():
    llm = dict(zip("abcd", [True, True, False, False]))
    tay = dict(zip("abcd", [True, False, False, False]))
    r = agreement(llm, tay)
    assert r == {"soMau": 4, "tyLeTrung": 0.75, "kappa": 0.5}


def test_agreement_all_same_label_kappa_none():
    r = agreement({"a": True, "b": True}, {"a": True, "b": True})
    assert r == {"soMau": 2, "tyLeTrung": 1.0, "kappa": None}
    assert agreement({}, {})["kappa"] is None


def test_agreement_ignores_ids_missing_on_either_side():
    r = agreement({"a": True, "b": False}, {"a": True, "z": False})
    assert r["soMau"] == 1


def test_merge_prefers_manual():
    grades = [{"id": "a", "question_id": "a", "dung": True, "sai_so_lieu": False, "tu_choi": False,
               "ly_do": "llm", "nguon_cham": "llm"},
              {"id": "b", "dung": None, "sai_so_lieu": None, "tu_choi": None, "ly_do": "X",
               "nguon_cham": "can_cham_tay"}]
    manual = {"a": Verdict(False, True, False, "tay"), "b": Verdict(True, False, False, "")}
    out = merge(grades, manual)
    assert out[0]["dung"] is False and out[0]["sai_so_lieu"] is True
    assert out[0]["nguon_cham"] == "tay" and out[0]["ly_do"] == "tay" and out[0]["dung_llm"] is True
    assert out[0]["question_id"] == "a"
    assert out[1]["dung"] is True and out[1]["nguon_cham"] == "tay" and out[1]["dung_llm"] is None
    assert grades[0]["nguon_cham"] == "llm"  # không sửa đầu vào
    # Gộp lại lần hai vẫn giữ nhãn LLM gốc
    assert merge(out, manual)[0]["dung_llm"] is True


def test_merge_keeps_error_grade():
    loi = {"id": "a", "question_id": "a", "dung": False, "sai_so_lieu": False, "tu_choi": False,
           "ly_do": "HTTP 500", "nguon_cham": "loi"}
    out = merge([loi], {"a": Verdict(True, False, False, "tay")})
    assert out == [loi]
