import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { SegmentedControl } from "./segmented-control";

const OPTIONS = [
  { value: "all", label: "All sources" },
  { value: "copilot", label: "Copilot" },
  { value: "claude", label: "Claude" },
] as const;

const setup = (value: "all" | "copilot" | "claude" = "all") => {
  const onValueChange = vi.fn();
  render(
    <SegmentedControl value={value} onValueChange={onValueChange} options={OPTIONS} aria-label="Filter by source" />,
  );
  return { onValueChange, user: userEvent.setup() };
};

describe("SegmentedControl", () => {
  it("has an accessible group name", () => {
    setup();
    expect(screen.getByRole("radiogroup", { name: "Filter by source" })).toBeInTheDocument();
  });

  it("checks exactly the option that matches the value", () => {
    setup("copilot");
    const checked = screen.getAllByRole("radio").filter((radio) => radio.getAttribute("aria-checked") === "true");
    expect(checked.map((radio) => radio.textContent)).toEqual(["Copilot"]);
  });

  it("calls onValueChange with the value of the clicked option", async () => {
    const { onValueChange, user } = setup();
    await user.click(screen.getByRole("radio", { name: "Claude" }));
    expect(onValueChange).toHaveBeenCalledExactlyOnceWith("claude");
  });

  it("keeps the checked option checked and reports nothing when it is clicked again", async () => {
    const { onValueChange, user } = setup("copilot");
    await user.click(screen.getByRole("radio", { name: "Copilot" }));
    expect(onValueChange).not.toHaveBeenCalled();
    expect(screen.getByRole("radio", { name: "Copilot" })).toBeChecked();
  });

  it("moves between the options with the arrow keys", async () => {
    const { onValueChange, user } = setup("all");
    await user.tab();
    expect(screen.getByRole("radio", { name: "All sources" })).toHaveFocus();
    await user.keyboard("{ArrowRight}");
    expect(screen.getByRole("radio", { name: "Copilot" })).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(onValueChange).toHaveBeenLastCalledWith("copilot");
  });
});
