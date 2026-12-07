import csv

import pytest

from tdmu_eval.dataset import Question
from tdmu_eval.judge import (
    JUDGE_PROMPT, FakeJudge, Verdict, agreement, export_manual_csv, grade_run,
    import_manual_csv, merge, parse_verdict, sample_for_manual,
)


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
    p = JUDGE_PROMPT.format(cau_hoi=cau.cau_hoi, dap_an=cau.dap_an, so_lieu="; ".join(cau.so_lieu), tra_loi="TL-XYZ")
    for s in ("Câu hỏi a?", "Đáp án a", "25,5; A00", "TL-XYZ", "sai_so_lieu", "tu_choi"):
        assert s in p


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

    out = grade_run([text_rec("a")], {"a": q("a")}, Flaky())
    assert out[0]["nguon_cham"] == "llm" and out[0]["dung"] is True


def test_grade_run_marks_can_cham_tay_after_two_bad_responses():
    class Garbage:
        n = 0

        def grade(self, qq, tra_loi):
            self.n += 1
            return "không phải json"

    class Raises:
        def grade(self, qq, tra_loi):
            raise RuntimeError("Authorization: Bearer secret-key-123")

    g = Garbage()
    out = grade_run([text_rec("a")], {"a": q("a")}, g)
    assert g.n == 2
    assert out[0]["nguon_cham"] == "can_cham_tay"
    assert out[0]["dung"] is None and out[0]["sai_so_lieu"] is None and out[0]["tu_choi"] is None
    out = grade_run([text_rec("a")], {"a": q("a")}, Raises())
    assert out[0]["ly_do"] == "RuntimeError"
    assert "secret" not in str(out)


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
        w.writerows(rows)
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
