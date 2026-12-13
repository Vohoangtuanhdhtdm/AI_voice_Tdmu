import json

import httpx
import pytest

from tdmu_eval.server import fetch_server_config


def test_fetch_server_config_logs_in_then_reads_config():
    def handler(request):
        if request.url.path == "/api/auth/login":
            assert json.loads(request.content) == {"email": "a@b", "password": "pw"}
            return httpx.Response(200, json={"accessToken": "tok", "expiresAt": "x"})
        assert request.headers["authorization"] == "Bearer tok"
        return httpx.Response(200, json={"retrievalMode": "hybrid"})

    c = httpx.Client(transport=httpx.MockTransport(handler))
    assert fetch_server_config(c, "http://t", "a@b", "pw") == {"retrievalMode": "hybrid"}


def test_fetch_server_config_error_has_status_but_no_secrets():
    c = httpx.Client(transport=httpx.MockTransport(lambda r: httpx.Response(401, json={})))
    with pytest.raises(RuntimeError) as e:
        fetch_server_config(c, "http://t", "a@b", "s3cret")
    assert "401" in str(e.value)
    assert "s3cret" not in str(e.value)
