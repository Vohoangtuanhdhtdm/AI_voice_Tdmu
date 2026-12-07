import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { API, detail } from "../test/fixtures";
import NganhDetailPage from "./NganhDetailPage";

const renderPage = (ma: string) =>
  render(
    <MemoryRouter future={{ v7_startTransition: true, v7_relativeSplatPath: true }} initialEntries={[`/nganh/${ma}`]}>
      <Routes>
        <Route path="/nganh/:ma" element={<NganhDetailPage />} />
      </Routes>
    </MemoryRouter>,
  );

describe("NganhDetailPage", () => {
  it("renders detail tables", async () => {
    server.use(http.get(`${API}/api/public/nganh/7480201`, () => HttpResponse.json(detail)));
    renderPage("7480201");
    expect(await screen.findByText("24.5 / 30")).toBeInTheDocument();
    expect(screen.getAllByText("Xét điểm thi THPT").length).toBeGreaterThan(0);
    expect(screen.getByText(`${(1500000).toLocaleString("vi-VN")} đ / tín chỉ`)).toBeInTheDocument();
    const src = screen.getByRole("link", { name: "Thông báo học phí" });
    expect(src).toHaveAttribute("href", "https://tdmu.edu.vn/hoc-phi");
    expect(src).toHaveAttribute("rel", "noopener noreferrer");
  });

  it("not found", async () => {
    server.use(http.get(`${API}/api/public/nganh/0000`, () => new HttpResponse(null, { status: 404 })));
    renderPage("0000");
    expect(await screen.findByText("Không tìm thấy ngành")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /danh sách/i })).toHaveAttribute("href", "/nganh");
  });
});
