from tdmu_eval.sse import parse_sse


def test_parses_multiple_events_and_ignores_comments_and_blank_lines():
    lines = [
        ": keep-alive",
        "",
        "event: delta",
        'data: {"text": "Xin"}',
        "",
        "event: done",
        'data: {"conversationId": "c1"}',
        "",
    ]
    assert list(parse_sse(lines)) == [
        ("delta", {"text": "Xin"}),
        ("done", {"conversationId": "c1"}),
    ]


def test_joins_multiline_data():
    lines = ["event: delta", 'data: {"text":', 'data: "a"}', ""]
    assert list(parse_sse(lines)) == [("delta", {"text": "a"})]


def test_event_without_data_is_skipped():
    lines = ["event: ping", "", "event: delta", 'data: {"text": "b"}', ""]
    assert list(parse_sse(lines)) == [("delta", {"text": "b"})]
