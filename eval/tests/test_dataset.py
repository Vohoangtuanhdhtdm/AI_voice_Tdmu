import json
from pathlib import Path

import pytest

from tdmu_eval.dataset import (
    LOAI,
    DatasetError,
    Question,
    AudioSample,
    coverage_report,
    load_manifest,
    load_questions,
)

EVAL_DIR = Path(__file__).resolve().parent.parent


def q(**kw):
    base = dict(
        id="q001", chu_de="diem_chuan", loai="so_lieu", cau_hoi="Điểm chuẩn CNTT?",
        dap_an="21,5", so_lieu=["21,5"], tool_mong_doi=["tra_diem_chuan"],
        nguon="mẫu", hoi_quy=False,
    )
    base.update(kw)
    return base


def write(tmp_path, lines, name="f.jsonl"):
    p = tmp_path / name
    p.write_text("\n".join(x if isinstance(x, str) else json.dumps(x, ensure_ascii=False) for x in lines) + "\n",
                 encoding="utf-8")
    return p


def a(**kw):
    base = dict(id="a001", file="a001.wav", transcript="điểm chuẩn công nghệ thông tin",
                nguoi_noi="S01", mien="nam", tap_am="yen_tinh", question_id="q001")
    base.update(kw)
    return base


def test_load_questions_parses_valid_line(tmp_path):
    p = write(tmp_path, [q()])
    (item,) = load_questions(p)
    assert isinstance(item, Question)
    assert item.so_lieu == ("21,5",)
    assert item.tool_mong_doi == ("tra_diem_chuan",)
    assert item.hoi_quy is False and item.loai == "so_lieu"


def test_load_questions_collects_all_errors_with_line_numbers(tmp_path):
    p = write(tmp_path, [
        q(id="q1", loai="la_hoac"),
        q(id="q2", tool_mong_doi=["tool_la"]),
        q(id="q1"),
    ])
    with pytest.raises(DatasetError) as ei:
        load_questions(p)
    errs = ei.value.errors
    assert len(errs) == 3
    for n, e in enumerate(errs, start=1):
        assert f"dòng {n}" in e


def test_refusal_question_must_not_expect_tools(tmp_path):
    p = write(tmp_path, [q(loai="ngoai_pham_vi", tool_mong_doi=["tra_diem_chuan"])])
    with pytest.raises(DatasetError) as ei:
        load_questions(p)
    assert len(ei.value.errors) == 1 and "từ chối" in ei.value.errors[0]


def test_blank_lines_ignored_and_invalid_json_reported(tmp_path):
    p = write(tmp_path, [q(id="q1"), "", "   ", "{không phải json"])
    with pytest.raises(DatasetError) as ei:
        load_questions(p)
    assert len(ei.value.errors) == 1 and "dòng 4" in ei.value.errors[0]
    ok = write(tmp_path, [q(id="q1"), "", q(id="q2")], "ok.jsonl")
    assert [x.id for x in load_questions(ok)] == ["q1", "q2"]


def test_manifest_rejects_empty_or_punctuation_only_transcript(tmp_path):
    p = write(tmp_path, [a(id="a1", transcript="  ...  "), a(id="a2", transcript="")])
    with pytest.raises(DatasetError) as ei:
        load_manifest(p)
    assert len(ei.value.errors) == 2
    assert "dòng 1" in ei.value.errors[0] and "dòng 2" in ei.value.errors[1]


def test_manifest_rejects_unknown_mien_and_duplicate_id(tmp_path):
    p = write(tmp_path, [a(id="a1", mien="tay"), a(id="a1")])
    with pytest.raises(DatasetError) as ei:
        load_manifest(p)
    assert len(ei.value.errors) == 2
    assert "mien" in ei.value.errors[0] and "trùng" in ei.value.errors[1]


def test_manifest_accepts_null_question_id(tmp_path):
    (s,) = load_manifest(write(tmp_path, [a(question_id=None)]))
    assert isinstance(s, AudioSample) and s.question_id is None


def make_questions(n, hoi_quy=0):
    return [
        Question(f"q{i}", "cd", "so_lieu", "?", "!", (), ("tra_diem_chuan",), "n", i < hoi_quy)
        for i in range(n)
    ]


def make_samples(n, speakers, mien="nam", tap_am="yen_tinh"):
    return [AudioSample(f"a{i}", f"a{i}.wav", "xin chào", f"S{i % speakers:02d}", mien, tap_am, None)
            for i in range(n)]


def test_coverage_report_lists_shortfalls():
    rep = coverage_report(make_questions(10), make_samples(4, 2))
    text = "\n".join(rep)
    assert "10/300" in text
    assert "4/200" in text
    assert "2/20" in text
    assert "bac" in text and "trung" in text
    assert "on" in text
    assert len(rep) >= 5


def test_coverage_report_empty_when_sufficient():
    qs = make_questions(300, hoi_quy=50)
    samples = []
    for i in range(200):
        samples.append(AudioSample(f"a{i}", f"a{i}.wav", "xin chào", f"S{i % 20:02d}",
                                   ("bac", "trung", "nam")[i % 3], ("yen_tinh", "on")[i % 2], None))
    assert coverage_report(qs, samples) == []


def test_coverage_report_flags_regression_subset_outside_40_to_60():
    for n in (39, 61):
        rep = coverage_report(make_questions(300, hoi_quy=n), [])
        assert any("hồi quy" in r and f"{n}" in r for r in rep)
    rep = coverage_report(make_questions(300, hoi_quy=50), [])
    assert not any("hồi quy" in r for r in rep)


def test_repo_questions_file_is_valid(monkeypatch):
    monkeypatch.chdir(EVAL_DIR)
    qs = load_questions("questions.jsonl")
    assert len(qs) >= 20
    assert {x.loai for x in qs} == set(LOAI)
