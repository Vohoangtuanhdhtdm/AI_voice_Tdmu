import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { Route, Routes } from "react-router-dom";
import { server } from "../test/server";
import { renderWithProviders } from "../test/render";
import { authStore } from "../auth/authStore";
import type { ConversationListItem } from "../api/types";
import { ConversationsPage } from "./ConversationsPage";

vi.setConfig({ testTimeout: 15000 });

beforeEach(() => {
  authStore.setSession({ accessToken: "t", expiresAt: new Date(Date.now() + 3600_000).toISOString() });
});
afterEach(() => {
  authStore.clear();
  sessionStorage.clear();
});

const item = (over: Partial<ConversationListItem>): ConversationListItem => ({
  id: "c1",
  kenhDauTien: "live",
  batDau: "2026-03-01T03:00:00Z",
  soTin: 4,
  cauHoiDau: "Điểm chuẩn ngành CNTT?",
  coDanhGiaXau: false,
  coKhongTimThay: false,
  coTicket: false,
  ...over,
});

const page = () => (
  <Routes>
    <Route path="/hoi-thoai" element={<ConversationsPage />} />
    <Route path="/hoi-thoai/:id" element={<div>detail-page</div>} />
  </Routes>
);

describe("ConversationsPage", () => {
  it("lists conversations with labels", async () => {
    server.use(
      http.get("/api/admin/conversations", () =>
        HttpResponse.json({
          items: [
            item({ id: "a", coDanhGiaXau: true, coKhongTimThay: true }),
            item({ id: "b", kenhDauTien: "chat", cauHoiDau: null, soTin: 1 }),
          ],
          total: 2,
        }),
      ),
    );
    renderWithProviders(page(), { route: "/hoi-thoai" });
    expect(await screen.findByText("Điểm chuẩn ngành CNTT?")).toBeInTheDocument();
    expect(screen.getAllByText("01/03/2026 10:00")[0]).toBeInTheDocument();
    expect(screen.getByText("Giọng nói")).toBeInTheDocument();
    expect(screen.getByText("4")).toBeInTheDocument();
    expect(screen.getByText("(không có câu hỏi)")).toBeInTheDocument();
    expect(screen.getByText("👎")).toBeInTheDocument();
    expect(screen.getByText("Không tìm thấy")).toBeInTheDocument();
  });

  it("sends filters as query params", async () => {
    const urls: URL[] = [];
    server.use(
      http.get("/api/admin/conversations", ({ request }) => {
        urls.push(new URL(request.url));
        return HttpResponse.json({ items: [item({})], total: 45 });
      }),
    );
    const user = userEvent.setup();
    renderWithProviders(page(), { route: "/hoi-thoai" });
    await screen.findByText("Điểm chuẩn ngành CNTT?");

    await user.click(screen.getByRole("combobox", { name: "Kênh" }));
    await user.click(await screen.findByTitle("Giọng nói"));
    await user.click(screen.getByLabelText("Có 👎"));
    await user.click(screen.getByLabelText("Có câu không tìm thấy"));
    await waitFor(() => {
      const u = urls[urls.length - 1];
      expect(u.searchParams.get("kenh")).toBe("live");
      expect(u.searchParams.get("danhGiaXau")).toBe("true");
      expect(u.searchParams.get("khongTimThay")).toBe("true");
      expect(u.searchParams.get("page")).toBe("1");
    });

    await user.click(await screen.findByTitle("2"));
    await waitFor(() => expect(urls[urls.length - 1].searchParams.get("page")).toBe("2"));
    expect(urls[urls.length - 1].searchParams.get("pageSize")).toBe("20");
  });

  it("row click opens detail", async () => {
    server.use(http.get("/api/admin/conversations", () => HttpResponse.json({ items: [item({ id: "xyz" })], total: 1 })));
    const user = userEvent.setup();
    renderWithProviders(page(), { route: "/hoi-thoai" });
    await user.click(await screen.findByText("Điểm chuẩn ngành CNTT?"));
    expect(await screen.findByText("detail-page")).toBeInTheDocument();
  });
});
