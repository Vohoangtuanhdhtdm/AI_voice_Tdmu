"""Lấy cấu hình máy chủ đang chạy để ghi kèm kết quả (dùng chung cho các kênh)."""

from __future__ import annotations

import httpx


def fetch_server_config(client: httpx.Client, base_url: str, email: str, password: str) -> dict:
    """Đăng nhập admin rồi đọc /api/admin/danh-gia/cau-hinh. Lỗi chỉ nêu mã trạng thái, không lộ mật khẩu/token."""
    base = base_url.rstrip("/")
    login = client.post(f"{base}/api/auth/login", json={"email": email, "password": password})
    if login.status_code // 100 != 2:
        raise RuntimeError(f"Đăng nhập admin thất bại: HTTP {login.status_code}")
    token = login.json()["accessToken"]
    resp = client.get(f"{base}/api/admin/danh-gia/cau-hinh", headers={"Authorization": f"Bearer {token}"})
    if resp.status_code // 100 != 2:
        raise RuntimeError(f"Đọc cấu hình máy chủ thất bại: HTTP {resp.status_code}")
    return resp.json()
