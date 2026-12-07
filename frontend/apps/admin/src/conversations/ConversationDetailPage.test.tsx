import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { Route, Routes, useLocation } from "react-router-dom";
import { server } from "../test/server";
import { renderWithProviders } from "../test/render";
import { authStore } from "../auth/authStore";
import type { ConversationDetail } from "../api/types";
import { ConversationDetailPage } from "./ConversationDetailPage";

vi.setConfig({ testTimeout: 15000 });

beforeEach(() => {
  authStore.setSession({ accessToken: "t", expiresAt: new Date(Date.now() + 3600_000).toISOString() });
});
afterEach(() => {
  authStore.clear();
  sessionStorage.clear();
});

const detail = (over: Partial<ConversationDetail> = {}): ConversationDetail => ({
  id: "c1",
  kenhDauTien: "chat",
  batDau: "2026-03-01T03:00:00Z",
  userAgent: "UA",
  dongYGiongNoi: false,
  messages: [],
  tickets: [],
  ...over,
});

function KbProbe() {
  const loc = useLocation();
  return (
    <div>
      <div data-testid="state">{JSON.stringify(loc.state)}</div>
      <div data-testid="search">{loc.search}</div>
    </div>
  );
}

const show = () =>
  renderWithProviders(
    <Routes>
      <Route path="/hoi-thoai/:id" element={<ConversationDetailPage />} />
      <Route path="/kb/faq" element={<KbProbe />} />
    </Routes>,
    { route: "/hoi-thoai/c1" },
  );

describe("ConversationDetailPage", () => {
  it("detail shows messages, tools and latency", async () => {
    server.use(
      http.get("/api/admin/conversations/c1", () =>
        HttpResponse.json(
          detail({
            messages: [
              {
                id: "m1", vaiTro: "user", kenh: "chat", noiDung: "Điểm chuẩn CNTT?", toolCalls: null,
                latencyMs: null, danhGia: 0, coLoi: false, taoLuc: "2026-03-01T03:00:00Z",
              },
              {
                id: "m2", vaiTro: "assistant", kenh: "chat", noiDung: "Chưa có số liệu.",
                toolCalls: [{ name: "tra_diem_chuan", args: { nganh: "CNTT" }, ket_qua: "khong_tim_thay" }],
                latencyMs: { first_token: 850, total: 2100 }, danhGia: -1, coLoi: false, taoLuc: "2026-03-01T03:00:05Z",
              },
              {
                id: "m3", vaiTro: "assistant", kenh: "live", noiDung: "Giọng nói.", toolCalls: null,
                latencyMs: { stt_ms: 120 }, danhGia: 1, coLoi: false, taoLuc: "2026-03-01T03:00:09Z",
              },
            ],
            tickets: [
              { id: "t1", conversationId: "c1", hoTen: "Nguyễn Văn A", lienHe: "x", lyDo: "cần tư vấn", trangThai: "dang_xu_ly", taoLuc: "2026-03-01T03:01:00Z" },
            ],
          }),
        ),
      ),
    );
    const user = userEvent.setup();
    show();
    const msgs = await screen.findAllByTestId("message");
    expect(msgs).toHaveLength(3);
    expect(within(msgs[0]).getByText("Điểm chuẩn CNTT?")).toBeInTheDocument();
    expect(within(msgs[1]).getByText("Chưa có số liệu.")).toBeInTheDocument();
    expect(within(msgs[1]).getByText("Phản hồi đầu: 850 ms · Tổng: 2100 ms")).toBeInTheDocument();
    expect(within(msgs[1]).getByLabelText("Đánh giá xấu")).toBeInTheDocument();
    expect(within(msgs[2]).getByLabelText("Đánh giá tốt")).toBeInTheDocument();
    expect(within(msgs[2]).getByText("stt_ms: 120")).toBeInTheDocument();
    await user.click(within(msgs[1]).getByText("Điểm chuẩn — khong_tim_thay"));
    expect(await within(msgs[1]).findByText(/"nganh": "CNTT"/)).toBeInTheDocument();
    expect(screen.getByText("Nguyễn Văn A")).toBeInTheDocument();
    expect(screen.getByText(/Đang xử lý/)).toBeInTheDocument();
  });

  it("detail empty and 404", async () => {
    server.use(http.get("/api/admin/conversations/c1", () => HttpResponse.json(detail())));
    const first = show();
    expect(await screen.findByText("Chưa có tin nhắn")).toBeInTheDocument();
    first.unmount();

    server.use(
      http.get("/api/admin/conversations/c1", () =>
        HttpResponse.json({ title: "Không tìm thấy hội thoại" }, { status: 404 }),
      ),
    );
    show();
    expect(await screen.findByText("Không tìm thấy hội thoại")).toBeInTheDocument();
  });

  it("create FAQ from a question", async () => {
    const mk = (id: string, vaiTro: "user" | "assistant", noiDung: string) => ({
      id, vaiTro, kenh: "chat", noiDung, toolCalls: null, latencyMs: null, danhGia: 0 as const,
      coLoi: false, taoLuc: "2026-03-01T03:00:00Z",
    });
    server.use(
      http.get("/api/admin/conversations/c1", () =>
        HttpResponse.json(
          detail({
            messages: [
              mk("m1", "user", "Học phí ngành CNTT?"),
              mk("m2", "assistant", "Khoảng 20 triệu/năm."),
              mk("m3", "user", "Câu cuối chưa có đáp án"),
            ],
          }),
        ),
      ),
    );
    const user = userEvent.setup();
    show();
    const msgs = await screen.findAllByTestId("message");
    expect(within(msgs[1]).queryByRole("button", { name: "Tạo FAQ từ câu này" })).not.toBeInTheDocument();
    await user.click(within(msgs[0]).getByRole("button", { name: "Tạo FAQ từ câu này" }));
    expect(JSON.parse((await screen.findByTestId("state")).textContent!)).toEqual({
      prefill: { cauHoi: "Học phí ngành CNTT?", traLoi: "Khoảng 20 triệu/năm." },
    });
    expect(screen.getByTestId("search")).toHaveTextContent("");
  });

  it("create FAQ without following assistant message omits traLoi", async () => {
    server.use(
      http.get("/api/admin/conversations/c1", () =>
        HttpResponse.json(
          detail({
            messages: [
              { id: "m1", vaiTro: "user", kenh: "chat", noiDung: "Câu hỏi lẻ", toolCalls: null, latencyMs: null, danhGia: 0, coLoi: false, taoLuc: "2026-03-01T03:00:00Z" },
            ],
          }),
        ),
      ),
    );
    const user = userEvent.setup();
    show();
    await user.click(await screen.findByRole("button", { name: "Tạo FAQ từ câu này" }));
    expect(JSON.parse((await screen.findByTestId("state")).textContent!)).toEqual({ prefill: { cauHoi: "Câu hỏi lẻ" } });
  });
});
