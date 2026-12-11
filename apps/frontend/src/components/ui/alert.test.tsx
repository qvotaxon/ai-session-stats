import { render, screen } from "@testing-library/react";
import { Info } from "lucide-react";
import { describe, expect, it } from "vitest";
import { Alert, AlertDescription, AlertTitle } from "./alert";

describe("Alert variants", () => {
  it.each([
    ["info", "bg-brand-soft", "text-brand-on-soft"],
    ["success", "bg-success-soft", "text-success-on-soft"],
    ["warning", "bg-warning-soft", "text-warning-on-soft"],
    ["destructive", "bg-destructive-soft", "text-destructive-on-soft"],
  ] as const)("%s uses its soft fill and its on-soft text token", (variant, fill, text) => {
    render(
      <Alert variant={variant}>
        <Info aria-hidden />
        <AlertTitle>Title</AlertTitle>
        <AlertDescription>Context</AlertDescription>
      </Alert>,
    );
    const alert = screen.getByRole("alert");
    expect(alert).toHaveClass(fill, text);
    expect(alert).toHaveAttribute("data-variant", variant);
  });

  it("sizes the icon at 20 px and makes the title bold", () => {
    render(
      <Alert variant="info">
        <Info aria-hidden />
        <AlertTitle>Title</AlertTitle>
      </Alert>,
    );
    expect(screen.getByRole("alert").className).toContain("[&>svg]:size-5");
    expect(screen.getByText("Title")).toHaveClass("font-semibold");
  });
});
