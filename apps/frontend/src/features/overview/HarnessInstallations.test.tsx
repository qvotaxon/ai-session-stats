import { QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { overviewApi } from "./api";
import { HarnessInstallations } from "./HarnessInstallations";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.spyOn(overviewApi, "installations");
vi.spyOn(overviewApi, "updates");
vi.spyOn(overviewApi, "update");

describe("Harness installation completion notifications", () => {
  beforeEach(() => {
    vi.mocked(showToast).mockClear();
    vi.mocked(overviewApi.installations).mockResolvedValue([]);
  });

  it.each([
    ["checking", "error", null, "Installation failed."],
    ["checked", "error", null, "Installation failed."],
    ["error", "succeeded", "Marketplace check failed.", null],
    ["updating", "succeeded", null, null],
  ] as const)("uses the saved %s completion outcome %s", async (status, completionStatus, error, completionError) => {
    vi.mocked(overviewApi.updates).mockResolvedValue([
      {
        source: "copilot",
        status,
        latestVersion: "1.1.0",
        available: false,
        checkedAt: "2026-11-18T10:00:00Z",
        completedAt: `2026-11-18T09:00:0${["checking", "checked", "error", "updating"].indexOf(status)}Z`,
        error,
        completionStatus,
        completionError,
      },
    ]);
    const client = createTestQueryClient();
    const invalidate = vi.spyOn(client, "invalidateQueries");
    const view = render(
      <QueryClientProvider client={client}>
        <HarnessInstallations />
      </QueryClientProvider>,
    );

    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith(
        completionStatus === "error" ? "error" : "success",
        `copilot MSDC harness ${completionStatus === "error" ? "update failed" : "updated"}`,
        completionError ?? "Restart the CLI to use the new version.",
      ),
    );
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ["harness", "installations"] });
    view.unmount();
    render(
      <QueryClientProvider client={client}>
        <HarnessInstallations />
      </QueryClientProvider>,
    );
    await waitFor(() => expect(overviewApi.updates).toHaveBeenCalled());
    expect(showToast).toHaveBeenCalledTimes(1);
  });

  it("reports completion and update availability independently", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([
      {
        source: "copilot",
        status: "succeeded",
        latestVersion: "2.0.0",
        available: true,
        checkedAt: "2026-11-18T10:00:00Z",
        completedAt: "2026-11-18T09:30:00Z",
        error: null,
        completionStatus: "succeeded",
        completionError: null,
      },
    ]);
    const client = createTestQueryClient();
    const view = render(
      <QueryClientProvider client={client}>
        <HarnessInstallations />
      </QueryClientProvider>,
    );

    await waitFor(() => {
      expect(showToast).toHaveBeenCalledWith(
        "success",
        "copilot MSDC harness updated",
        "Restart the CLI to use the new version.",
      );
      expect(showToast).toHaveBeenCalledWith("info", "copilot MSDC harness update available", "Version 2.0.0");
    });
    view.unmount();
  });

  it("marks only the source that is updating as busy and holds the other update button", async () => {
    const user = userEvent.setup();
    const inventory = (source: "claude" | "copilot") => ({
      source,
      status: "installed" as const,
      checkedAt: "2026-11-18T10:00:00Z",
      installations: [{ version: "1.0.0", enabled: true, scope: "user" }],
      error: null,
    });
    const available = (source: "claude" | "copilot") => ({
      source,
      status: "checked" as const,
      latestVersion: "2.0.0",
      available: true,
      checkedAt: "2026-11-18T10:00:00Z",
      completedAt: null,
      error: null,
      completionStatus: null,
      completionError: null,
    });
    vi.mocked(overviewApi.installations).mockResolvedValue([inventory("claude"), inventory("copilot")]);
    vi.mocked(overviewApi.updates).mockResolvedValue([available("claude"), available("copilot")]);
    vi.mocked(overviewApi.update).mockReturnValue(new Promise(() => {}));
    render(
      <QueryClientProvider client={createTestQueryClient()}>
        <HarnessInstallations />
      </QueryClientProvider>,
    );

    await user.click(await screen.findByRole("button", { name: "Update claude to 2.0.0" }));

    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Update claude to 2.0.0" })).toHaveAttribute("aria-busy", "true"),
    );
    const other = screen.getByRole("button", { name: "Update copilot to 2.0.0" });
    expect(other).toBeDisabled();
    expect(other).not.toHaveAttribute("aria-busy");
  });
});
