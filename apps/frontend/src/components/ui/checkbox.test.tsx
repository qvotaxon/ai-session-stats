import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { Checkbox } from "./checkbox";

const Controlled = () => {
  const [checked, setChecked] = useState(false);
  return (
    <label>
      <Checkbox checked={checked} onChange={(event) => setChecked(event.target.checked)} className="mt-1" />
      Include it
    </label>
  );
};

describe("Checkbox", () => {
  it("is a native checkbox with the primary accent and keeps the classes of the caller", () => {
    render(<Controlled />);
    const box = screen.getByRole("checkbox", { name: "Include it" });
    expect(box.tagName).toBe("INPUT");
    expect(box).toHaveClass("accent-primary", "mt-1");
  });

  it("toggles with Space once it has focus from Tab", async () => {
    const user = userEvent.setup();
    render(<Controlled />);
    await user.tab();
    const box = screen.getByRole("checkbox", { name: "Include it" });
    expect(box).toHaveFocus();
    await user.keyboard(" ");
    expect(box).toBeChecked();
    await user.keyboard(" ");
    expect(box).not.toBeChecked();
  });
});
