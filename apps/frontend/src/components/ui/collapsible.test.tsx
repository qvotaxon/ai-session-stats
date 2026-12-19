import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "./collapsible";

const renderCollapsible = () =>
  render(
    <Collapsible>
      <CollapsibleTrigger>How it is calculated</CollapsibleTrigger>
      <CollapsibleContent>The detail</CollapsibleContent>
    </Collapsible>,
  );

describe("Collapsible", () => {
  it("is closed by default, with the content out of the accessibility tree", () => {
    renderCollapsible();
    expect(screen.getByRole("button", { name: "How it is calculated" })).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("The detail")).not.toBeInTheDocument();
  });

  it("opens with Enter and closes with Space once the trigger has focus from Tab", async () => {
    const user = userEvent.setup();
    renderCollapsible();
    await user.tab();
    const trigger = screen.getByRole("button", { name: "How it is calculated" });
    expect(trigger).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(trigger).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByText("The detail")).toBeVisible();
    await user.keyboard(" ");
    expect(trigger).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("The detail")).not.toBeInTheDocument();
  });

  it("points aria-controls at the content once it is open", async () => {
    const user = userEvent.setup();
    renderCollapsible();
    const trigger = screen.getByRole("button", { name: "How it is calculated" });
    await user.click(trigger);
    expect(screen.getByText("The detail")).toHaveAttribute("id", trigger.getAttribute("aria-controls"));
  });

  it("toggles on a click", async () => {
    const user = userEvent.setup();
    renderCollapsible();
    const trigger = screen.getByRole("button", { name: "How it is calculated" });
    await user.click(trigger);
    expect(trigger).toHaveAttribute("aria-expanded", "true");
    await user.click(trigger);
    expect(trigger).toHaveAttribute("aria-expanded", "false");
  });
});
