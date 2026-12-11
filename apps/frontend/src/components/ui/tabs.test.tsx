import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "./tabs";

const observed: Array<() => void> = [];

describe("Tabs panel focus ring", () => {
  it("is a keyboard stop that draws the global ring inside its own box, so the scroll area around it cannot clip it", () => {
    render(
      <Tabs defaultValue="a">
        <TabsList>
          <TabsTrigger value="a">First</TabsTrigger>
        </TabsList>
        <TabsContent value="a">Panel</TabsContent>
      </Tabs>,
    );
    const panel = screen.getByRole("tabpanel");

    expect(panel).toHaveAttribute("tabindex", "0");
    expect(panel).not.toHaveClass("outline-none");
    expect(panel).toHaveClass("focus-visible:-outline-offset-2");
  });
});

describe("Tabs underline", () => {
  beforeEach(() => {
    observed.length = 0;
    vi.stubGlobal(
      "ResizeObserver",
      class {
        constructor(callback: () => void) {
          observed.push(callback);
        }
        observe() {}
        unobserve() {}
        disconnect() {}
      },
    );
    // jsdom has no layout: the second tab sits at 100 px and is 60 px wide, the first at 0 and 40.
    const place = (element: HTMLElement) => (element.textContent === "Second" ? [100, 60] : [0, 40]);
    vi.spyOn(HTMLElement.prototype, "offsetLeft", "get").mockImplementation(function (this: HTMLElement) {
      return place(this)[0] ?? 0;
    });
    vi.spyOn(HTMLElement.prototype, "offsetWidth", "get").mockImplementation(function (this: HTMLElement) {
      return place(this)[1] ?? 0;
    });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  const renderTabs = () => {
    render(
      <Tabs defaultValue="a">
        <TabsList variant="line">
          <TabsTrigger value="a">First</TabsTrigger>
          <TabsTrigger value="b">Second</TabsTrigger>
        </TabsList>
      </Tabs>,
    );
    const list = screen.getByRole("tablist");
    const indicator = list.querySelector<HTMLElement>('[data-slot="tabs-indicator"]');
    if (!indicator) throw new Error("no indicator");
    return { list, indicator };
  };

  it("puts the underline under the first tab at once, without growing in", () => {
    const { list, indicator } = renderTabs();

    expect(list.style.getPropertyValue("--tab-x")).toBe("0px");
    expect(list.style.getPropertyValue("--tab-w")).toBe("40");
    expect(indicator.style.transition).toBe("none");
  });

  it("slides to the tab the user picks", async () => {
    const user = userEvent.setup();
    const { list, indicator } = renderTabs();

    await user.click(screen.getByRole("tab", { name: "Second" }));

    await waitFor(() => expect(list.style.getPropertyValue("--tab-x")).toBe("100px"));
    expect(list.style.getPropertyValue("--tab-w")).toBe("60");
    expect(indicator.style.transition).toBe("");
  });

  it("moves without sliding when the layout changes under it", async () => {
    const user = userEvent.setup();
    const { indicator } = renderTabs();
    await user.click(screen.getByRole("tab", { name: "Second" }));
    await waitFor(() => expect(indicator.style.transition).toBe(""));

    for (const callback of observed) callback();

    expect(indicator.style.transition).toBe("none");
  });

  it("turns the slide off under reduced motion", () => {
    const { indicator } = renderTabs();
    expect(indicator).toHaveClass("transition-transform", "motion-reduce:transition-none");
  });
});
