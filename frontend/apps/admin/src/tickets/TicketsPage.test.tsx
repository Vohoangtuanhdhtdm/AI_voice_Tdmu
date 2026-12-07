import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { renderWithProviders } from "../test/render";
import { authStore } from "../auth/authStore";
import type { TicketView } from "../api/types";
import { TicketsPage } from "./TicketsPage";

vi.setConfig({ testTimeout: 15000 });

beforeEach(() => {
  authStore.setSession({ accessToken: "t", expiresAt: new Date(Date.now() + 3600_000).toISOString() });
});
afterEach(() => {
  authStore.clear();
  sessionStorage.clear();
});

const ticket = (over: Partial<TicketView>): TicketView => ({
  id: "t1",
  conversationId: "c1",
  hoTen: "Nguyễn Văn A",
  lienHe: "0901234567",
  lyDo: "cần tư vấn học bổng",
  trangThai: "moi",
  taoLuc: "2026-03-01T03:00:00Z",
  ...over,
});

describe("TicketsPage", () => {
  it("lists tickets with status labels and conversation link", async () => {
    server.use(
      http.get("/api/admin/tickets", () =>
        HttpResponse.json({
          items: [ticket({}), ticket({ id: "t2", conversationId: null, hoTen: "Trần B", lienHe: "b@x.vn", lyDo: "hỏi học phí" })],
          total: 2,
        }),
      ),
    );
    renderWithProviders(<TicketsPage />, { route: "/ticket" });
    expect(await screen.findByText("Nguyễn Văn A")).toBeInTheDocument();
    expect(screen.getByText("0901234567")).toBeInTheDocument();
    expect(screen.getByText("cần tư vấn học bổng")).toBeInTheDocument();
    expect(screen.getAllByText("Mới").length).toBeGreaterThan(0);
    const links = screen.getAllByRole("link", { name: "Xem hội thoại" });
    expect(links).toHaveLength(1);
    expect(links[0]).toHaveAttribute("href", "/hoi-thoai/c1");
  });

  it("filters by status", async () => {
    const seen: (string | null)[] = [];
    server.use(
      http.get("/api/admin/tickets", ({ request }) => {
        seen.push(new URL(request.url).searchParams.get("trangThai"));
        return HttpResponse.json({ items: [], total: 0 });
      }),
    );
    const user = userEvent.setup();
    renderWithProviders(<TicketsPage />, { route: "/ticket" });
    await waitFor(() => expect(seen).toContain(null));
    await user.click(screen.getByRole("combobox", { name: "Trạng thái" }));
    await user.click(await screen.findByTitle("Xong"));
    await waitFor(() => expect(seen).toContain("xong"));
  });

  it("changes status", async () => {
    let body: unknown = null;
    server.use(
      http.get("/api/admin/tickets", () => HttpResponse.json({ items: [ticket({})], total: 1 })),
      http.patch("/api/admin/tickets/t1", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(ticket({ trangThai: "dang_xu_ly" }));
      }),
    );
    const user = userEvent.setup();
    renderWithProviders(<TicketsPage />, { route: "/ticket" });
    const row = (await screen.findByText("Nguyễn Văn A")).closest("tr")!;
    await user.click(within(row).getByRole("combobox"));
    await user.click(await screen.findByTitle("Đang xử lý"));
    expect(await screen.findByText("Đã cập nhật trạng thái")).toBeInTheDocument();
    expect(body).toEqual({ trangThai: "dang_xu_ly" });
  });

  it("shows error title on 400", async () => {
    server.use(
      http.get("/api/admin/tickets", () => HttpResponse.json({ items: [ticket({})], total: 1 })),
      http.patch("/api/admin/tickets/t1", () =>
        HttpResponse.json({ title: "Trạng thái không hợp lệ" }, { status: 400 }),
      ),
    );
    const user = userEvent.setup();
    renderWithProviders(<TicketsPage />, { route: "/ticket" });
    const row = (await screen.findByText("Nguyễn Văn A")).closest("tr")!;
    await user.click(within(row).getByRole("combobox"));
    await user.click(await screen.findByTitle("Xong"));
    expect(await screen.findByText("Trạng thái không hợp lệ")).toBeInTheDocument();
  });
});
