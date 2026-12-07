import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import SiteLayout from "./SiteLayout";

describe("SiteLayout", () => {
  it("renders the exact footer sentence and embeds the widget script once", () => {
    const ui = (
      <MemoryRouter future={{ v7_startTransition: true, v7_relativeSplatPath: true }}>
        <SiteLayout />
      </MemoryRouter>
    );
    const first = render(ui);
    expect(screen.getByText("Bản demo đề tài NCKH sinh viên, không phải website chính thức")).toBeInTheDocument();
    first.unmount();
    render(ui);
    const scripts = document.querySelectorAll('script[src="/advisor-widget.js"]');
    expect(scripts).toHaveLength(1);
    expect(scripts[0].getAttribute("data-api")).toBe("http://localhost:5110");
  });
});
