import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { CountList } from "./count-list";

const rowTexts = (container: HTMLElement) =>
  [...container.querySelectorAll("li")].map((row) => row.querySelector("div")?.textContent);

describe("CountList", () => {
  it("keeps the given order and never sorts", () => {
    const { container } = render(
      <CountList
        items={[
          { name: "Main agent", count: 31 },
          { name: "Subagents", count: 40 },
        ]}
      />,
    );

    expect(rowTexts(container)).toEqual(["Main agent31", "Subagents40"]);
  });

  it("shows a zero with an empty track", () => {
    const { container } = render(
      <CountList
        items={[
          { name: "Main agent", count: 31 },
          { name: "Subagents", count: 0 },
        ]}
      />,
    );

    const zeroRow = container.querySelectorAll("li")[1];
    expect(zeroRow.querySelector("div")?.textContent).toBe("Subagents0");
    expect(zeroRow.querySelector('[data-slot="count-list-track"]')).not.toBeNull();
    expect(zeroRow.querySelector<HTMLElement>('[data-slot="count-list-bar"]')?.style.width).toBe("0%");
  });

  it("shows a missing count as Not available, without a track", () => {
    const { container } = render(
      <CountList
        items={[
          { name: "Main agent", count: 31 },
          { name: "Subagents", count: null },
        ]}
      />,
    );

    const rows = container.querySelectorAll("li");
    expect(rows[1].querySelector("div")?.textContent).toBe("SubagentsNot available");
    expect(rows[1].querySelector('[data-slot="count-list-track"]')).toBeNull();
    expect(rows[0].querySelector('[data-slot="count-list-track"]')).not.toBeNull();
  });
});
