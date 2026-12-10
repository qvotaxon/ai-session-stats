import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { handleListKeys } from "./keys";

const Harness = () => (
  <div>
    <button type="button">Outside</button>
    <div role="list" aria-label="Items" onKeyDown={handleListKeys}>
      <a href="#one" data-list-item>
        One
      </a>
      <a href="#two" data-list-item>
        Two
      </a>
      <a href="#three" data-list-item>
        Three
      </a>
      <input aria-label="Filter" />
    </div>
  </div>
);

describe("list keys", () => {
  it("move between items with J, K and the arrow keys while the list has focus", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    screen.getByRole("link", { name: "One" }).focus();

    await user.keyboard("j");
    expect(screen.getByRole("link", { name: "Two" })).toHaveFocus();
    await user.keyboard("{ArrowDown}");
    expect(screen.getByRole("link", { name: "Three" })).toHaveFocus();
    await user.keyboard("j");
    expect(screen.getByRole("link", { name: "Three" })).toHaveFocus();
    await user.keyboard("k");
    expect(screen.getByRole("link", { name: "Two" })).toHaveFocus();
    await user.keyboard("{ArrowUp}");
    expect(screen.getByRole("link", { name: "One" })).toHaveFocus();
  });

  it("do nothing while focus is outside the list", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    screen.getByRole("button", { name: "Outside" }).focus();

    await user.keyboard("jk");
    expect(screen.getByRole("button", { name: "Outside" })).toHaveFocus();
  });

  it("never fire in a text field inside the list", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    const input = screen.getByRole("textbox", { name: "Filter" });
    await user.click(input);

    await user.keyboard("jk");
    expect(input).toHaveFocus();
    expect(input).toHaveValue("jk");
  });
});

const TabsHarness = () => (
  <div>
    <button type="button">Outside</button>
    <Tabs defaultValue="one">
      <TabsList>
        <TabsTrigger value="one">One</TabsTrigger>
        <TabsTrigger value="two">Two</TabsTrigger>
        <TabsTrigger value="three">Three</TabsTrigger>
      </TabsList>
      <TabsContent value="one">
        <input aria-label="Note" />
        <button type="button">Panel button</button>
      </TabsContent>
      <TabsContent value="two">Second panel</TabsContent>
      <TabsContent value="three">Third panel</TabsContent>
    </Tabs>
  </div>
);

describe("tab number keys", () => {
  it("switch tabs while the tab list has focus", async () => {
    const user = userEvent.setup();
    render(<TabsHarness />);
    screen.getByRole("tab", { name: "One" }).focus();

    await user.keyboard("3");
    expect(screen.getByRole("tab", { name: "Three" })).toHaveAttribute("aria-selected", "true");
    await user.keyboard("9");
    expect(screen.getByRole("tab", { name: "Three" })).toHaveAttribute("aria-selected", "true");
  });

  it("switch tabs while the panel has focus", async () => {
    const user = userEvent.setup();
    render(<TabsHarness />);
    screen.getByRole("button", { name: "Panel button" }).focus();

    await user.keyboard("2");
    expect(screen.getByRole("tab", { name: "Two" })).toHaveAttribute("aria-selected", "true");
  });

  it("do nothing while focus is outside the tabs", async () => {
    const user = userEvent.setup();
    render(<TabsHarness />);
    screen.getByRole("button", { name: "Outside" }).focus();

    await user.keyboard("2");
    expect(screen.getByRole("tab", { name: "One" })).toHaveAttribute("aria-selected", "true");
  });

  it("never fire in a text field inside a panel", async () => {
    const user = userEvent.setup();
    render(<TabsHarness />);
    const note = screen.getByRole("textbox", { name: "Note" });
    await user.click(note);

    await user.keyboard("2");
    expect(note).toHaveValue("2");
    expect(screen.getByRole("tab", { name: "One" })).toHaveAttribute("aria-selected", "true");
  });
});
