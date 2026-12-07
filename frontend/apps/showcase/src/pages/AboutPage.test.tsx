import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import AboutPage from "./AboutPage";

describe("AboutPage", () => {
  it("shows title, goals, diagram and technology table", () => {
    render(<AboutPage />);
    expect(screen.getByRole("heading", { level: 1, name: /AI Agent tương tác bằng giọng nói/ })).toBeInTheDocument();
    expect(screen.getByText(/Hệ quản lý cơ sở tri thức/)).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Sơ đồ kiến trúc" })).toBeInTheDocument();
    const cells = screen.getAllByRole("cell", { name: /Gemini Live/ });
    expect(cells.length).toBeGreaterThan(0);
  });
});
