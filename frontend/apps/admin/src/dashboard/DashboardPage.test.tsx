import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { Route, Routes } from "react-router-dom";
import { server } from "../test/server";
import { renderWithProviders } from "../test/render";
import { authStore } from "../auth/authStore";
import type { Stats } from "../api/stats";
import { formatRate } from "../api/stats";
import { DashboardPage } from "./DashboardPage";

vi.setConfig({ testTimeout: 15000 });

beforeEach(() => {
  authStore.setSession({ accessToken: "t", expiresAt: new Date(Date.now() + 3600_000).toISOString() });
});
afterEach(() => {
  authStore.clear();
  sessionStorage.clear();
});

const stats = (over: Partial<Stats> = {}): Stats => ({
  tu: "2027-01-01",
  den: "2027-01-03",
  tongHoiThoai: 12,
  hoiThoaiTheoNgay: [
    { ngay: "2027-01-01", chat: 2, live: 1 },
    { ngay: "2027-01-02", chat: 4, live: 0 },
    { ngay: "2027-01-03", chat: 3, live: 2 },
  ],
  tyLeChuyenCanBo: 0.25,
  soDanhGiaTot: 3,
  soDanhGiaXau: 0,
  tyLeDanhGiaXau: null,
  chuDeHayHoi: [{ tool: "tra_diem_chuan", soLan: 3 }],
  cauChuaTraLoiDuoc: [{ conversationId: "c-9", cauHoi: "Ký túc xá có không?", taoLuc: "2027-01-02T03:00:00Z" }],
  phutLiveTrongKhoang: 10,
  phutLiveHomNay: 1.5,
  nganSachPhutNgay: 300,
  ...over,
});

const page = () => (
  <Routes>
    <Route path="/dashboard" element={<DashboardPage />} />
    <Route path="/hoi-thoai/:id" element={<div>detail-page</div>} />
  </Routes>
);

describe("formatRate", () => {
  it("formats rates", () => {
    expect(formatRate(0.25)).toBe("25%");
    expect(formatRate(0)).toBe("0%");
    expect(formatRate(null)).toBe("—");
    expect(formatRate(0.256)).toBe("26%");
  });
});

describe("DashboardPage", () => {
  it("shows KPI cards", async () => {
    server.use(http.get("/api/admin/thong-ke", () => HttpResponse.json(stats())));
    renderWithProviders(page(), { route: "/dashboard" });
    expect(await screen.findByText("Tổng hội thoại")).toBeInTheDocument();
    expect(screen.getByText("12")).toBeInTheDocument();
    expect(screen.getByText("Tỉ lệ chuyển cán bộ")).toBeInTheDocument();
    expect(screen.getByText("25%")).toBeInTheDocument();
    expect(screen.getByText("Tỉ lệ 👎")).toBeInTheDocument();
    expect(screen.getByText("—")).toBeInTheDocument();
    expect(screen.getByText("Phút Live hôm nay")).toBeInTheDocument();
    expect(screen.getByText("1.5 / 300")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Hội thoại theo ngày" })).toBeInTheDocument();
  });

  it("shows topics and unanswered", async () => {
    server.use(http.get("/api/admin/thong-ke", () => HttpResponse.json(stats())));
    renderWithProviders(page(), { route: "/dashboard" });
    const cell = await screen.findByText("Điểm chuẩn");
    expect(within(cell.closest("tr") as HTMLElement).getByText("3")).toBeInTheDocument();
    const link = screen.getByRole("link", { name: "Ký túc xá có không?" });
    expect(link).toHaveAttribute("href", "/hoi-thoai/c-9");
    await userEvent.setup().click(link);
    expect(await screen.findByText("detail-page")).toBeInTheDocument();
  });

  it("changes range", async () => {
    const urls: URL[] = [];
    server.use(
      http.get("/api/admin/thong-ke", ({ request }) => {
        urls.push(new URL(request.url));
        return HttpResponse.json(stats());
      }),
    );
    renderWithProviders(page(), { route: "/dashboard" });
    await screen.findByText("Tổng hội thoại");
    expect(urls[0].searchParams.get("tu")).toBeNull();
    const user = userEvent.setup();
    const [from, to] = screen.getAllByRole("textbox");
    await user.click(from);
    await user.type(from, "01/01/2027{Enter}");
    await user.type(to, "03/01/2027{Enter}");
    await waitFor(() => {
      const last = urls[urls.length - 1];
      expect(last.searchParams.get("tu")).toBe("2027-01-01");
      expect(last.searchParams.get("den")).toBe("2027-01-03");
    });
  });

  it("no NaN on empty data", async () => {
    server.use(
      http.get("/api/admin/thong-ke", () =>
        HttpResponse.json(
          stats({
            tongHoiThoai: 0,
            hoiThoaiTheoNgay: [{ ngay: "2027-01-01", chat: 0, live: 0 }],
            tyLeChuyenCanBo: null,
            soDanhGiaTot: 0,
            tyLeDanhGiaXau: null,
            chuDeHayHoi: [],
            cauChuaTraLoiDuoc: [],
            phutLiveHomNay: 0,
            nganSachPhutNgay: 0,
          }),
        ),
      ),
    );
    const { container } = renderWithProviders(page(), { route: "/dashboard" });
    await screen.findByText("Tổng hội thoại");
    expect(container.textContent).not.toContain("NaN");
    expect(container.innerHTML).not.toContain("NaN");
  });
});
