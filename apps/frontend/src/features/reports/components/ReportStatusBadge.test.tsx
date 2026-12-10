import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ReportStatusBadge } from "./ReportStatusBadge";

describe("ReportStatusBadge", () => {
  it("shows a dash when there is no report", () => {
    render(<ReportStatusBadge status={null} />);
    expect(screen.getByText("–")).toBeInTheDocument();
  });

  it("marks a failed report with the bad-level icon (OctagonAlert) and the destructive badge", () => {
    const { container } = render(<ReportStatusBadge status="failed" />);
    expect(screen.getByText("Failed")).toHaveAttribute("data-variant", "destructive");
    expect(container.querySelector("svg")).toHaveClass("lucide-octagon-alert");
  });

  it("uses the 20 px badge by default and the 18 px dense badge in table rows", () => {
    const { rerender } = render(<ReportStatusBadge status="succeeded" />);
    expect(screen.getByText("Report ready")).toHaveClass("h-5");
    rerender(<ReportStatusBadge status="succeeded" dense />);
    expect(screen.getByText("Report ready")).toHaveClass("h-[18px]");
  });
});
