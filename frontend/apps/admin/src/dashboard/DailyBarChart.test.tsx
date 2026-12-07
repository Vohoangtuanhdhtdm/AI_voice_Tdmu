import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { DailyBarChart } from "./DailyBarChart";

describe("DailyBarChart", () => {
  it("draws one bar group per day with an accessible title", () => {
    const { container } = render(
      <DailyBarChart
        data={[
          { ngay: "2027-01-09", chat: 0, live: 0 },
          { ngay: "2027-01-10", chat: 2, live: 1 },
          { ngay: "2027-01-11", chat: 5, live: 3 },
        ]}
      />,
    );
    expect(screen.getByRole("img", { name: "Hội thoại theo ngày" })).toBeInTheDocument();
    expect(container.querySelectorAll("g[data-day]")).toHaveLength(3);
    expect(screen.getByText("10/01: Chat 2, Giọng nói 1")).toBeInTheDocument();
    expect(screen.getAllByText("Chat").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Giọng nói").length).toBeGreaterThan(0);
  });

  it("renders all-zero and empty data without NaN", () => {
    const zero = render(
      <DailyBarChart data={[{ ngay: "2027-01-10", chat: 0, live: 0 }, { ngay: "2027-01-11", chat: 0, live: 0 }]} />,
    );
    expect(zero.container.innerHTML).not.toContain("NaN");
    const empty = render(<DailyBarChart data={[]} />);
    expect(empty.container.innerHTML).not.toContain("NaN");
  });
});
