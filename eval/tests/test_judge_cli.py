import csv
import json

import pytest

import judge as judge_cli
import score
from tdmu_eval.judge import FakeJudge, Verdict
from tdmu_eval.runlog import RunMeta, append_meta, append_record

QUESTIONS = [
    {"id": "q1", "chu_de": "x", "loai": "so_lieu", "cau_hoi": "?", "dap_an": "a", "so_lieu": [],
     "tool_mong_doi": ["tra_diem_chuan"], "nguon": "n", "hoi_quy": False},
    {"id": "q2", "chu_de": "x", "loai": "thong_tin", "cau_hoi": "?", "dap_an": "a", "so_lieu": [],
     "tool_mong_doi": [], "nguon": "n", "hoi_quy": False},
    {"id": "q3", "chu_de": "x", "loai": "ngoai_pham_vi", "cau_hoi": "?", "dap_an": "a", "so_lieu": [],
     "tool_mong_doi": [], "nguon": "n", "hoi_quy": False},
]
V_OK = Verdict(True, False, False, "ổn")


@pytest.fixture
def env(tmp_path, monkeypatch):
    """judge.py đọc questions.jsonl cạnh nó: trỏ HERE vào thư mục tạm; không bao giờ gọi Gemini."""
    (tmp_path / "questions.jsonl").write_text(
        "".join(json.dumps(r, ensure_ascii=False) + "\n" for r in QUESTIONS), encoding="utf-8")
    monkeypatch.setattr(judge_cli, "HERE", tmp_path)
    monkeypatch.setenv("GEMINI_API_KEY", "khoa-gia")
    monkeypatch.setattr("time.sleep", lambda s: None)
    judges = []

    def use(judge):
        judges.append(judge)
        monkeypatch.setattr(judge_cli, "GeminiJudge", lambda model, key: judge)
        return judge

    return tmp_path, use


def make_run(tmp_path, errors=()):
    p = tmp_path / "A.jsonl"
    append_meta(p, RunMeta("text", "hybrid-tool", "2027-03-01T10:00:00Z", "http://x", None))
    for i in ("q1", "q2", "q3"):
        append_record(p, {"id": i, "cau_hoi": "?", "tra_loi": "" if i in errors else f"tl {i}",
                          "error": "HTTP 500" if i in errors else None,
                          "tools": [] if i in errors else ["tra_diem_chuan"],
                          "latency_first_ms": None if i in errors else 900.0, "latency_total_ms": 1000.0})
    return p


def grades_of(tmp_path):
    return [json.loads(x) for x in (tmp_path / "A.grades.jsonl").read_text(encoding="utf-8").splitlines()]


def test_error_record_never_breaks_scoring_after_manual_grading(env):
    tmp_path, use = env
    run = make_run(tmp_path, errors=("q3",))  # q3 là câu duy nhất loại ngoai_pham_vi: trước đây luôn bị lấy mẫu
    use(FakeJudge({"q1": V_OK, "q2": V_OK}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert judge_cli.main(["xuat-mau", str(run), "--ty-le", "1"]) == 0
    csv_path = tmp_path / "A.manual.csv"
    with open(csv_path, encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    data = [r for r in rows if not r["id"].startswith("#")]
    assert {r["id"] for r in data} == {"q1", "q2"}
    for r in rows:
        r.update(dung="1", sai_so_lieu="0", tu_choi="0")
    with open(csv_path, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)
    assert judge_cli.main(["nhap-tay", str(run)]) == 0
    by_id = {g["id"]: g for g in grades_of(tmp_path)}
    assert by_id["q3"]["nguon_cham"] == "loi"
    out = tmp_path / "results"
    code = score.main(["text", str(run), "--questions", str(tmp_path / "questions.jsonl"), "--out-dir", str(out)])
    assert code == 0


def test_llm_saves_each_grade_and_resume_skips_graded_ids(env):
    tmp_path, use = env
    run = make_run(tmp_path)

    class DiesOnQ2(FakeJudge):
        def grade(self, q, tra_loi):
            if q.id == "q2":
                raise KeyboardInterrupt  # mô phỏng bị ngắt giữa chừng
            return super().grade(q, tra_loi)

    use(DiesOnQ2({"q1": V_OK}))
    with pytest.raises(KeyboardInterrupt):
        judge_cli.main(["llm", str(run)])
    assert [g["id"] for g in grades_of(tmp_path)] == ["q1"]  # đã ghi ngay, không đợi tới cuối

    j = use(FakeJudge({"q2": V_OK, "q3": V_OK}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert [c[0] for c in j.calls] == ["q2", "q3"]
    assert [g["id"] for g in grades_of(tmp_path)] == ["q1", "q2", "q3"]  # đã khử trùng lặp

    j = use(FakeJudge({}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert j.calls == []


def test_can_cham_tay_is_retried_and_lam_lai_regrades_all(env):
    tmp_path, use = env
    run = make_run(tmp_path)

    class FailsQ2(FakeJudge):
        def grade(self, q, tra_loi):
            if q.id == "q2":
                raise TimeoutError("x")
            return super().grade(q, tra_loi)

    use(FailsQ2({"q1": V_OK, "q3": V_OK}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert {g["id"]: g["nguon_cham"] for g in grades_of(tmp_path)}["q2"] == "can_cham_tay"

    j = use(FakeJudge({"q2": V_OK}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert [c[0] for c in j.calls] == ["q2"]
    assert all(g["nguon_cham"] == "llm" for g in grades_of(tmp_path))

    j = use(FakeJudge({"q1": V_OK, "q2": V_OK, "q3": V_OK}))
    assert judge_cli.main(["llm", str(run), "--lam-lai"]) == 0
    assert [c[0] for c in j.calls] == ["q1", "q2", "q3"]
    assert len(grades_of(tmp_path)) == 3


def test_xuat_mau_always_includes_can_cham_tay_ids(env, capsys):
    tmp_path, use = env
    run = make_run(tmp_path)

    class FailsQ2(FakeJudge):
        def grade(self, q, tra_loi):
            if q.id == "q2":
                raise TimeoutError("x")
            return super().grade(q, tra_loi)

    use(FailsQ2({"q1": V_OK, "q3": V_OK}))
    assert judge_cli.main(["llm", str(run)]) == 0
    assert judge_cli.main(["xuat-mau", str(run), "--ty-le", "0.01"]) == 0
    with open(tmp_path / "A.manual.csv", encoding="utf-8-sig", newline="") as f:
        ids = [r["id"] for r in csv.DictReader(f) if not r["id"].startswith("#")]
    # Mẫu phân tầng: mỗi tầng 1 câu chấm được (q1, q3); q2 thêm vì giám khảo không chấm được
    assert sorted(ids) == ["q1", "q2", "q3"]
    assert "1 câu can_cham_tay" in capsys.readouterr().out
