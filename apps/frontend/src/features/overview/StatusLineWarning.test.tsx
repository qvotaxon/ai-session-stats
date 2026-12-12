import { screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { overviewApi, type ClaudeAllowance, type ClaudeStatusLineCheck } from "./api";
import { StatusLineWarning } from "./StatusLineWarning";

vi.spyOn(overviewApi, "claudeStatusLine");
vi.spyOn(overviewApi, "claudeAllowance");

const allowance = (status: ClaudeAllowance["status"]): ClaudeAllowance => ({
  status,
  updatedAt: null,
  fiveHour: null,
  sevenDay: null,
  message: null,
});

describe("StatusLineWarning", () => {
  beforeEach(() => {
    vi.mocked(overviewApi.claudeStatusLine).mockReset();
    vi.mocked(overviewApi.claudeAllowance).mockReset().mockResolvedValue(allowance("available"));
  });

  it.each([
    ["scriptChanged", "The Claude status line script has changed"],
    ["statusLineDifferent", "Claude Code's status line runs something else"],
    ["settingsUnreadable", "Claude Code's settings could not be checked"],
    ["statusLineMissing", "Claude Code's status line is not set up"],
  ] as const)("says in words what differs for %s", async (status, title) => {
    const message = `Server text for ${status}.`;
    vi.mocked(overviewApi.claudeStatusLine).mockResolvedValue({ status, message });

    renderWithQuery(<StatusLineWarning />);

    const alert = await screen.findByRole("status", { name: "Status line check" });
    expect(alert).toHaveTextContent(title);
    expect(alert).toHaveTextContent(message);
  });

  it.each(["ok", "notInstalled"] as const)("shows nothing for %s", async (status) => {
    vi.mocked(overviewApi.claudeStatusLine).mockResolvedValue({ status, message: null });

    renderWithQuery(<StatusLineWarning />);

    await waitFor(() => expect(overviewApi.claudeStatusLine).toHaveBeenCalled());
    expect(screen.queryByRole("status", { name: "Status line check" })).not.toBeInTheDocument();
  });

  it("shows nothing when the check cannot be loaded", async () => {
    vi.mocked(overviewApi.claudeStatusLine).mockRejectedValue(new Error("offline"));

    renderWithQuery(<StatusLineWarning />);

    await waitFor(() => expect(overviewApi.claudeStatusLine).toHaveBeenCalled());
    expect(screen.queryByRole("status", { name: "Status line check" })).not.toBeInTheDocument();
  });

  it("does not call a missing statusLine drift while the allowance never worked", async () => {
    vi.mocked(overviewApi.claudeAllowance).mockResolvedValue(allowance("unavailable"));
    const check: ClaudeStatusLineCheck = { status: "statusLineMissing", message: "x" };
    vi.mocked(overviewApi.claudeStatusLine).mockResolvedValue(check);

    renderWithQuery(<StatusLineWarning />);

    await waitFor(() => expect(overviewApi.claudeAllowance).toHaveBeenCalled());
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByRole("status", { name: "Status line check" })).not.toBeInTheDocument();
  });
});
