import pytest

from tdmu_eval.dataset import Question
from tdmu_eval.metrics import normalize, percentile, text_metrics, voice_metrics, wer_cer


def q(qid, loai="so_lieu", tools=()):
    return Question(qid, "chu_de", loai, "Câu hỏi?", "Đáp án", (), tuple(tools), "nguon", False)


def rec(qid, tools=(), error=None, latency=1000.0):
    return {"id": qid, "tra_loi": "x", "tools": list(tools), "latency_first_ms": latency,
            "latency_total_ms": latency, "error": error}


def grade(rid, dung, sai=False, tu_choi=False, nguon="llm", qid=None, **kw):
    return {"id": rid, "question_id": qid or rid, "dung": dung, "sai_so_lieu": sai,
            "tu_choi": tu_choi, "ly_do": "", "nguon_cham": nguon, **kw}


def test_normalize_vietnamese():
    # Dấu phẩy thập phân bị tách là chủ đích; áp dụng như nhau cho cả hai phía nên không lệch WER.
    assert normalize("Điểm  chuẩn, là 21,5!") == "điểm chuẩn là 21 5"


def test_wer_identical_is_zero_and_empty_hyp_is_one():
    assert wer_cer(["xin chào bạn"], ["Xin chào, bạn!"]) == (0.0, 0.0)
    wer, cer = wer_cer(["xin chào bạn"], ["..."])
    assert wer == 1.0 and cer == 1.0


def test_percentile_linear():
    assert percentile([100, 200, 300, 400], 0.5) == 250
    assert percentile([100, 200, 300, 400], 0.95) == pytest.approx(385)
    assert percentile([7], 0.95) == 7
    with pytest.raises(ValueError):
        percentile([], 0.5)


QS = {x.id: x for x in [
    q("a", "so_lieu", ["tra_diem_chuan"]),
    q("b", "so_lieu", ["tra_diem_chuan"]),
    q("c", "ngoai_pham_vi"),
    q("d", "thong_tin"),
]}


def spec_example():
    records = [rec("a", ["tra_diem_chuan", "tim_nganh"]), rec("b", []), rec("c"),
               rec("d", error="timeout", latency=None)]
    grades = [grade("a", True), grade("b", False, sai=True), grade("c", True, tu_choi=True),
              grade("d", False, nguon="loi")]
    return records, grades


def test_text_metrics_spec_example():
    records, grades = spec_example()
    chi_so, chi_tiet = text_metrics(records, grades, QS)
    assert chi_so["tyLeDung"] == 0.5
    assert chi_so["tyLeGoiToolDung"] == 0.5
    assert chi_so["soCauSaiSoLieu"] == 1
    assert chi_so["tyLeTuChoiDung"] == 1.0
    assert chi_so["latencyP50Ms"] == 1000.0
    assert chi_tiet["soLoi"] == 1 and chi_tiet["soCau"] == 4
    assert chi_tiet["theoLoai"]["so_lieu"] == {"soCau": 2, "tyLeDung": 0.5}
    assert "dongThuan" not in chi_tiet


def test_metric_with_no_denominator_is_omitted():
    chi_so, _ = text_metrics([rec("a", ["tra_diem_chuan"])], [grade("a", True)], QS)
    assert "tyLeTuChoiDung" not in chi_so
    assert chi_so["tyLeDung"] == 1.0


def test_rounding_pinned():
    qs = {f"q{i}": q(f"q{i}") for i in range(3)}
    records = [rec("q0", latency=100.04), rec("q1", latency=200.0), rec("q2", latency=300.0)]
    grades = [grade("q0", True), grade("q1", True), grade("q2", False)]
    chi_so, _ = text_metrics(records, grades, qs)
    assert chi_so["tyLeDung"] == 0.6667
    assert chi_so["latencyP50Ms"] == 200.0
    assert chi_so["latencyP95Ms"] == 290.0


def test_can_cham_tay_excluded_from_denominator_and_counted():
    records = [rec("a", ["tra_diem_chuan"]), rec("b", ["tra_diem_chuan"])]
    grades = [grade("a", True), grade("b", None, sai=None, tu_choi=None, nguon="can_cham_tay")]
    chi_so, chi_tiet = text_metrics(records, grades, QS)
    assert chi_so["tyLeDung"] == 1.0
    assert chi_so["soCauSaiSoLieu"] == 0
    assert chi_tiet["canChamTay"] == 1


def test_dong_thuan_from_manual_grades():
    records = [rec("a", ["tra_diem_chuan"]), rec("b", ["tra_diem_chuan"])]
    grades = [grade("a", True, nguon="tay", dung_llm=True), grade("b", True, nguon="tay", dung_llm=False)]
    _, chi_tiet = text_metrics(records, grades, QS)
    assert chi_tiet["dongThuan"]["soMau"] == 2
    assert chi_tiet["dongThuan"]["tyLeTrung"] == 0.5


def test_records_without_question_ignored():
    records = [rec("a", ["tra_diem_chuan"]), rec("zzz")]
    chi_so, chi_tiet = text_metrics(records, [grade("a", True)], QS)
    assert chi_tiet["soCau"] == 1


def vrec(i, chuan, hyp, mien="bac", tap_am="yen_tinh", qid=None, tools=(), error=None, lat=500.0):
    return {"id": i, "transcript_chuan": chuan, "transcript_in": hyp, "transcript_out": "x",
            "tools": list(tools), "latency_ms": lat, "mien": mien, "tap_am": tap_am,
            "nguoi_noi": "N1", "question_id": qid, "error": error}


def test_voice_metrics_breakdown_by_mien_and_tap_am():
    records = [vrec("v1", "xin chào bạn", "xin chào bạn", "bac", "yen_tinh"),
               vrec("v2", "xin chào bạn", "xin chào", "nam", "on", lat=1500.0),
               vrec("v3", "một hai", "", "nam", "on", error="ws", lat=None)]
    chi_so, chi_tiet = voice_metrics(records, None, QS)
    assert chi_so["wer"] == round(1 / 6, 4)
    assert chi_so["latencyP50Ms"] == 1000.0
    assert chi_tiet["soMau"] == 3 and chi_tiet["soLoi"] == 1
    assert chi_tiet["werTheoMien"] == {"bac": 0.0, "nam": round(1 / 3, 4)}
    assert chi_tiet["werTheoTapAm"] == {"yen_tinh": 0.0, "on": round(1 / 3, 4)}
    assert "cer" in chi_tiet
    assert "tyLeDung" not in chi_so


def test_voice_graded_metrics_use_question_id():
    records = [vrec("v1", "a", "a", qid="a", tools=["tra_diem_chuan"]), vrec("v2", "a", "a", qid=None)]
    grades = [grade("v1", True, qid="a")]
    chi_so, _ = voice_metrics(records, grades, QS)
    assert chi_so["tyLeDung"] == 1.0
    assert chi_so["tyLeGoiToolDung"] == 1.0


def test_error_record_with_expected_tools_counts_as_wrong_tool():
    records = [rec("a", ["tra_diem_chuan"], error="sse_error")]
    chi_so, _ = text_metrics(records, [grade("a", False, nguon="loi")], QS)
    assert chi_so["tyLeGoiToolDung"] == 0


def test_tool_rate_only_counts_so_lieu_questions():
    qs = {"a": q("a", "so_lieu", ["tra_diem_chuan"]), "t": q("t", "thong_tin", ["tim_nganh"]),
          "k": q("k", "chuyen_can_bo", ["chuyen_tiep_can_bo"])}
    records = [rec("a", ["tra_diem_chuan"]), rec("t", []), rec("k", ["chuyen_tiep_can_bo"])]
    grades = [grade("a", True), grade("t", True), grade("k", True)]
    chi_so, chi_tiet = text_metrics(records, grades, qs)
    assert chi_so["tyLeGoiToolDung"] == 1.0
    assert chi_tiet["tyLeGoiToolDungTatCa"] == 0.6667


def test_tool_rate_omitted_without_so_lieu_questions():
    qs = {"t": q("t", "thong_tin", ["tim_nganh"])}
    chi_so, chi_tiet = text_metrics([rec("t", ["tim_nganh"])], [grade("t", True)], qs)
    assert "tyLeGoiToolDung" not in chi_so
    assert chi_tiet["tyLeGoiToolDungTatCa"] == 1.0
