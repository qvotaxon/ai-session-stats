import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { CompositionBar, type CompositionSegment } from "./composition-bar";

const segments: CompositionSegment[] = [
  { id: "a", label: "Alpha", value: 3, valueText: "3 (60%)", className: "bg-chart-1" },
  { id: "b", label: "Beta", value: 2, valueText: "2 (40%)", className: "bg-chart-2" },
];

describe("CompositionBar", () => {
  it("draws one segment per part, in order, sized by its value and coloured by its class", () => {
    const { container } = render(<CompositionBar segments={segments} />);
    const drawn = [...container.querySelectorAll<HTMLElement>("[data-segment]")];
    expect(drawn.map((s) => s.dataset.segment)).toStrictEqual(["a", "b"]);
    expect(drawn.map((s) => s.className)).toStrictEqual(["bg-chart-1", "bg-chart-2"]);
    expect(drawn.map((s) => s.style.flexGrow)).toStrictEqual(["3", "2"]);
  });

  it("names every part in the legend with its figure as text, and hides the bar from assistive technology", () => {
    const { container } = render(<CompositionBar segments={segments} />);
    expect(screen.getByText("Alpha")).toBeInTheDocument();
    expect(screen.getByText("2 (40%)")).toBeInTheDocument();
    expect(container.querySelector("[data-segment]")?.parentElement).toHaveAttribute("aria-hidden", "true");
  });
});
