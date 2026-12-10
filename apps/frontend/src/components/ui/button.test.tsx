import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { Button } from "./button";

it("ignores clicks and announces itself as busy while a task runs", async () => {
  const onClick = vi.fn();
  render(
    <Button state="busy" onClick={onClick}>
      Scanning…
    </Button>,
  );
  const button = screen.getByRole("button", { name: "Scanning…" });
  await userEvent.setup().click(button);
  expect(button).toHaveAttribute("aria-busy", "true");
  expect(onClick).not.toHaveBeenCalled();
});

it("stays clickable and marks its state when done or failed", async () => {
  const onClick = vi.fn();
  const { rerender } = render(
    <Button state="done" onClick={onClick}>
      Run
    </Button>,
  );
  expect(screen.getByRole("button", { name: "Run" })).toHaveAttribute("data-state", "done");
  rerender(
    <Button state="failed" onClick={onClick}>
      Run
    </Button>,
  );
  const button = screen.getByRole("button", { name: "Run" });
  expect(button).toHaveAttribute("data-state", "failed");
  expect(button).not.toHaveAttribute("aria-busy");
  await userEvent.setup().click(button);
  expect(onClick).toHaveBeenCalledOnce();
});
