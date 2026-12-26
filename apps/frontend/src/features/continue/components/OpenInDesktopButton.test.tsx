import { act, screen, waitFor } from "@testing-library/react";
import { onlineManager } from "@tanstack/react-query";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { TooltipProvider } from "@/components/ui/tooltip";
import { ApiError } from "@/infrastructure/api";
import { continueApi } from "../api/continueApi";
import { OpenInDesktopButton } from "./OpenInDesktopButton";

vi.mock("../api/continueApi", () => ({ continueApi: { start: vi.fn(), openInDesktop: vi.fn() } }));
vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));

const api = vi.mocked(continueApi);

const renderButton = (canContinue = true) =>
  renderWithQuery(
    <TooltipProvider>
      <OpenInDesktopButton sessionId="s-1" canContinue={canContinue} />
    </TooltipProvider>,
  );

const button = () => screen.getByRole("button", { name: "Open in Desktop" });

describe("OpenInDesktopButton", () => {
  beforeEach(() => vi.resetAllMocks());

  it("opens the desktop app without forcing, and never a terminal", async () => {
    const user = userEvent.setup();
    api.openInDesktop.mockResolvedValue();
    renderButton();

    await user.click(button());

    expect(api.openInDesktop).toHaveBeenCalledWith("s-1", false);
    expect(api.start).not.toHaveBeenCalled();
    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("success", "Session opened in Claude Desktop", expect.any(String)),
    );
  });

  it("asks for confirmation when the session looks active, then forces", async () => {
    const user = userEvent.setup();
    api.openInDesktop
      .mockRejectedValueOnce(new ApiError("active", 409, "Conflict", "active", "session_active"))
      .mockResolvedValueOnce();
    renderButton();

    await user.click(button());
    expect(await screen.findByText("This session looks active")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Continue anyway" }));

    await waitFor(() => expect(api.openInDesktop).toHaveBeenLastCalledWith("s-1", true));
  });

  it("shows the reason of a failure inline with Try again", async () => {
    const user = userEvent.setup();
    api.openInDesktop
      .mockRejectedValueOnce(new ApiError("too old", 422, "Unprocessable", "too old", null))
      .mockResolvedValueOnce();
    renderButton();

    await user.click(button());
    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Could not open the session in Claude Desktop");
    expect(alert).toHaveTextContent("too old");

    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(api.openInDesktop).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
  });

  // The server is on this machine: a click runs or fails now, never later when the browser is back online.
  it("calls the API at once while the browser is offline and holds nothing for later", async () => {
    const user = userEvent.setup();
    api.openInDesktop.mockRejectedValue(new ApiError("no server", null, "Network", "no server", null));
    onlineManager.setOnline(false);
    try {
      renderButton();

      await user.click(button());

      expect(api.openInDesktop).toHaveBeenCalledTimes(1);
      expect(await screen.findByRole("alert")).toHaveTextContent("no server");

      act(() => onlineManager.setOnline(true));
      expect(api.openInDesktop).toHaveBeenCalledTimes(1);
    } finally {
      onlineManager.setOnline(true);
    }
  });

  it("explains itself in a tooltip", async () => {
    const user = userEvent.setup();
    renderButton();

    await user.hover(button());

    expect(await screen.findByRole("tooltip")).toHaveTextContent("Continue this session in the Claude desktop app");
  });

  it("is disabled when the working folder is gone", () => {
    renderButton(false);
    expect(button()).toBeDisabled();
  });
});
