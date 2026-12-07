import { describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import { API, cntt, keToan } from "../test/fixtures";
import NganhListPage from "./NganhListPage";

const renderPage = () =>
  render(
    <MemoryRouter future={{ v7_startTransition: true, v7_relativeSplatPath: true }}>
      <NganhListPage />
    </MemoryRouter>,
  );

describe("NganhListPage", () => {
  it("lists majors and filters without accents", async () => {
    server.use(http.get(`${API}/api/public/nganh`, () => HttpResponse.json([cntt, keToan])));
    renderPage();
    const link = await screen.findByRole("link", { name: /Công nghệ thông tin/ });
    expect(link).toHaveAttribute("href", "/nganh/7480201");
    expect(screen.getByText("Kế toán")).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText("Tìm ngành"), "cong nghe");
    expect(screen.queryByText("Kế toán")).not.toBeInTheDocument();
    expect(screen.getByText("Công nghệ thông tin")).toBeInTheDocument();
    await userEvent.clear(screen.getByLabelText("Tìm ngành"));
    await userEvent.type(screen.getByLabelText("Tìm ngành"), "7340");
    expect(screen.queryByText("Công nghệ thông tin")).not.toBeInTheDocument();
    expect(screen.getByText("Kế toán")).toBeInTheDocument();
  });

  it("marks closed majors", async () => {
    server.use(http.get(`${API}/api/public/nganh`, () => HttpResponse.json([{ ...keToan, conTuyen: false }])));
    renderPage();
    expect(await screen.findByText("Tạm dừng tuyển")).toBeInTheDocument();
  });

  it("empty state", async () => {
    server.use(http.get(`${API}/api/public/nganh`, () => HttpResponse.json([])));
    renderPage();
    expect(await screen.findByText("Chưa có dữ liệu ngành")).toBeInTheDocument();
  });

  it("network error with retry", async () => {
    const errSpy = vi.spyOn(console, "error").mockImplementation(() => {});
    let calls = 0;
    server.use(
      http.get(`${API}/api/public/nganh`, () => {
        calls++;
        return calls === 1 ? new HttpResponse(null, { status: 500 }) : HttpResponse.json([cntt]);
      }),
    );
    renderPage();
    expect(await screen.findByText(/Không tải được dữ liệu/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Thử lại" }));
    await waitFor(() => expect(screen.getByText("Công nghệ thông tin")).toBeInTheDocument());
    expect(calls).toBe(2);
    expect(errSpy).toHaveBeenCalledTimes(1);
    errSpy.mockRestore();
  });
});
