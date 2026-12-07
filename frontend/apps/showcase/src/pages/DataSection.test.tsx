import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { Source } from "./DataSection";

describe("Source", () => {
  it("renders https url as a link", () => {
    render(<Source ten="Đề án" url="https://tdmu.edu.vn/de-an" />);
    expect(screen.getByRole("link", { name: "Đề án" })).toHaveAttribute("href", "https://tdmu.edu.vn/de-an");
  });
  it("renders javascript: url as plain text", () => {
    const { container } = render(<Source ten="Xấu" url="javascript:alert(1)" />);
    expect(container.querySelector("a")).toBeNull();
    expect(screen.getByText("Xấu")).toBeInTheDocument();
  });
  it("renders null url as plain text", () => {
    const { container } = render(<Source ten="Chỉ tên" url={null} />);
    expect(container.querySelector("a")).toBeNull();
  });
});
