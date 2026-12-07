import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/preact";
import { SourceList } from "./ChatView";

describe("SourceList", () => {
  it("links https urls", () => {
    render(<SourceList items={[{ ten: "Đề án", url: "https://tdmu.edu.vn/de-an" }]} />);
    expect(screen.getByRole("link", { name: "Đề án" })).toHaveAttribute("href", "https://tdmu.edu.vn/de-an");
  });

  it("renders javascript: and malformed urls as plain text", () => {
    const { container } = render(
      <SourceList
        items={[
          { ten: "Xấu", url: "javascript:alert(1)" },
          { ten: "Hỏng", url: "not a url" },
          { ten: "Trống", url: null },
        ]}
      />,
    );
    expect(container.querySelector("a")).toBeNull();
    for (const t of ["Xấu", "Hỏng", "Trống"]) expect(screen.getByText(t)).toBeInTheDocument();
  });
});
