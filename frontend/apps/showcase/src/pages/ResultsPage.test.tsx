import { describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { server } from "../test/server";
import ResultsPage from "./ResultsPage";

const origin = () => window.location.origin;

describe("ResultsPage", () => {
  it("renders comparison table and chart", async () => {
    server.use(
      http.get(`${origin()}/results/index.json`, () => HttpResponse.json(["a.json", "b.json"])),
      http.get(`${origin()}/results/a.json`, () =>
        HttpResponse.json({ ngay: "2026-12-02", cauHinh: "hybrid-rag-tool", chiSo: { tyLeDung: 0.9, latencyP50Ms: 1500, latencyP95Ms: 4000 } }),
      ),
      http.get(`${origin()}/results/b.json`, () =>
        HttpResponse.json({ ngay: "2026-12-01", cauHinh: "dense-only", chiSo: { tyLeDung: 0.7 } }),
      ),
    );
    render(<ResultsPage />);
    const table = await screen.findByRole("table");
    expect(within(table).getByRole("columnheader", { name: /^hybrid-rag-tool/ })).toBeInTheDocument();
    expect(within(table).getByRole("columnheader", { name: /^dense-only/ })).toBeInTheDocument();
    expect(within(table).getByText("90%")).toBeInTheDocument();
    expect(within(table).getAllByText("Đạt")).toHaveLength(2); // tyLeDung 0.9 + p50 1500
    expect(within(table).getByText("70%")).toBeInTheDocument();
    // dense-only (cột cuối) chỉ có tyLeDung: mọi chỉ số còn lại là "—" đúng nguyên văn, không có "Đạt".
    const rows = within(table).getAllByRole("row").slice(1);
    const denseCells = rows.map((r) => within(r).getAllByRole("cell").at(-1)!);
    const missing = denseCells.filter((c) => c.textContent === "—");
    expect(missing).toHaveLength(7);
    for (const c of denseCells) {
      if (c.textContent !== "—") expect(c).toHaveTextContent("70%");
      expect(c).not.toHaveTextContent("Đạt");
    }
    const chart = screen.getByRole("img", { name: /Độ trễ/ });
    expect(within(chart as unknown as HTMLElement).getByText(/2000 ms/)).toBeInTheDocument();
    expect(within(chart as unknown as HTMLElement).getByText(/3500 ms/)).toBeInTheDocument();
  });

  it("shows ngay (dd/MM/yyyy) so repeated runs of the same cauHinh are distinguishable", async () => {
    server.use(
      http.get(`${origin()}/results/index.json`, () => HttpResponse.json(["a.json", "b.json"])),
      http.get(`${origin()}/results/a.json`, () =>
        HttpResponse.json({ ngay: "2026-12-02", cauHinh: "hybrid", chiSo: { tyLeDung: 0.9, latencyP50Ms: 1500 } }),
      ),
      http.get(`${origin()}/results/b.json`, () =>
        HttpResponse.json({ ngay: "2026-11-20", cauHinh: "hybrid", chiSo: { tyLeDung: 0.8, latencyP50Ms: 1800 } }),
      ),
    );
    render(<ResultsPage />);
    const table = await screen.findByRole("table");
    expect(within(table).getByRole("columnheader", { name: /hybrid.*02\/12\/2026/ })).toBeInTheDocument();
    expect(within(table).getByRole("columnheader", { name: /hybrid.*20\/11\/2026/ })).toBeInTheDocument();
    const chart = screen.getByRole("img", { name: /Độ trễ/ }) as unknown as HTMLElement;
    expect(within(chart).getByText("02/12/2026")).toBeInTheDocument();
    expect(within(chart).getByText("20/11/2026")).toBeInTheDocument();
  });

  it("shows empty message", async () => {
    server.use(http.get(`${origin()}/results/index.json`, () => HttpResponse.json([])));
    render(<ResultsPage />);
    expect(await screen.findByText(/Chưa có kết quả đánh giá\. Kết quả sẽ được cập nhật sau đợt thực nghiệm\./)).toBeInTheDocument();
  });

  it("shows retry on error", async () => {
    const errSpy = vi.spyOn(console, "error").mockImplementation(() => {});
    try {
      server.use(http.get(`${origin()}/results/index.json`, () => new HttpResponse(null, { status: 500 })));
      render(<ResultsPage />);
      expect(await screen.findByRole("button", { name: "Thử lại" })).toBeInTheDocument();
    } finally {
      errSpy.mockRestore();
    }
  });
});
