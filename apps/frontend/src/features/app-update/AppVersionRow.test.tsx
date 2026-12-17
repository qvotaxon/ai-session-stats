import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { formatTime } from "@/lib/format";
import { reloadPage } from "@/lib/reloadPage";
import { ApiError } from "@/infrastructure/api";
import { appUpdateApi, type AppUpdate } from "./api";
import { AppVersionRow } from "./AppVersionRow";
import { RECONNECT_POLL_MS, RECONNECT_TIMEOUT_MS } from "./hooks";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("@/lib/reloadPage", () => ({ reloadPage: vi.fn() }));
vi.spyOn(appUpdateApi, "get");
vi.spyOn(appUpdateApi, "check");
vi.spyOn(appUpdateApi, "start");
vi.spyOn(appUpdateApi, "version");

const CHECKED_AT = "2026-12-16T10:05:00Z";

const state = (overrides: Partial<AppUpdate> = {}): AppUpdate => ({
  currentVersion: "1.2.3",
  latestVersion: "1.2.4",
  latestTag: "v1.2.4",
  available: true,
  error: "none",
  checkedAt: CHECKED_AT,
  canUpdate: true,
  ...overrides,
});

const conflict = (detail: string) => new ApiError(detail, 409, "Conflict", detail);
const RUN_REFUSAL = "A report or Evolve run is still running. Update when it has finished.";

describe("The Version row", () => {
  beforeEach(() => {
    window.sessionStorage.clear();
    vi.mocked(showToast).mockReset();
    vi.mocked(reloadPage).mockReset();
    vi.mocked(appUpdateApi.get).mockReset().mockResolvedValue(state());
    vi.mocked(appUpdateApi.check).mockReset();
    vi.mocked(appUpdateApi.start).mockReset().mockResolvedValue(undefined);
    vi.mocked(appUpdateApi.version).mockReset();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  describe("what it shows", () => {
    it("shows the installed version, the latest version and when it was checked", async () => {
      renderWithQuery(<AppVersionRow />);

      expect(await screen.findByText("Installed version: 1.2.3")).toBeInTheDocument();
      expect(screen.getByText("Latest version: 1.2.4")).toBeInTheDocument();
      expect(screen.getByText(`Last checked at ${formatTime(CHECKED_AT)}.`)).toBeInTheDocument();
    });

    it.each([
      ["not-checked", "Not checked yet."],
      ["rate-limited", "GitHub's rate limit was reached. Try again after it resets."],
      ["not-ready", "The latest release is not ready for update yet. Try again later."],
      ["unreachable", "GitHub could not be reached. Try again later."],
      ["invalid-release", "GitHub did not return a supported stable release."],
    ] as const)("keeps the installed version visible when the last check ended with %s", async (error, text) => {
      vi.mocked(appUpdateApi.get).mockResolvedValue(
        state({ error, available: false, latestVersion: null, latestTag: null, checkedAt: null }),
      );
      renderWithQuery(<AppVersionRow />);

      expect(await screen.findByText("Installed version: 1.2.3")).toBeInTheDocument();
      expect(screen.getByText(new RegExp(text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")))).toBeInTheDocument();
      expect(screen.queryByText(/Latest version/)).not.toBeInTheDocument();
    });

    it("shows a source install's version without a check or an update button", async () => {
      vi.mocked(appUpdateApi.get).mockResolvedValue(
        state({ canUpdate: false, available: false, error: "source-install", latestVersion: null, latestTag: null }),
      );
      renderWithQuery(<AppVersionRow />);

      expect(await screen.findByText("Installed version: 1.2.3")).toBeInTheDocument();
      expect(screen.getByText(/This is a source install/)).toBeInTheDocument();
      expect(screen.queryByRole("button")).not.toBeInTheDocument();
    });

    it("says so, with a way to try again, when the state cannot be read", async () => {
      vi.mocked(appUpdateApi.get).mockRejectedValueOnce(new Error("Cannot reach the service"));
      renderWithQuery(<AppVersionRow />);

      expect(await screen.findByText(/Could not read the version/)).toBeInTheDocument();
      await userEvent.click(screen.getByRole("button", { name: "Try again" }));

      expect(await screen.findByText("Installed version: 1.2.3")).toBeInTheDocument();
    });
  });

  describe("Check for updates", () => {
    it("is busy while it runs and then says what it found next to the button", async () => {
      let finish: (value: Awaited<ReturnType<typeof appUpdateApi.check>>) => void = () => undefined;
      vi.mocked(appUpdateApi.check).mockReturnValue(new Promise((resolve) => (finish = resolve)));
      vi.mocked(appUpdateApi.get).mockResolvedValue(state({ available: false }));
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);

      await user.click(await screen.findByRole("button", { name: "Check for updates" }));

      expect(screen.getByRole("button", { name: "Check for updates" })).toHaveAttribute("aria-busy", "true");
      await act(async () => {
        finish({ ...state({ available: false }), fresh: true });
      });
      expect(await screen.findByText(`You are up to date (checked ${formatTime(CHECKED_AT)}).`)).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Check for updates" })).not.toHaveAttribute("aria-busy");
    });

    it("says which version is available, and offers the update", async () => {
      vi.mocked(appUpdateApi.get).mockResolvedValue(state({ available: false, latestVersion: null, latestTag: null }));
      vi.mocked(appUpdateApi.check).mockResolvedValue({ ...state(), fresh: true });
      renderWithQuery(<AppVersionRow />);

      await userEvent.click(await screen.findByRole("button", { name: "Check for updates" }));

      expect(await screen.findByText("v1.2.4 is available.")).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Update to v1.2.4" })).toBeInTheDocument();
    });

    it("shows the reason when the check failed, and still the installed version", async () => {
      vi.mocked(appUpdateApi.check).mockResolvedValue({
        ...state({ error: "rate-limited", available: false }),
        fresh: true,
      });
      renderWithQuery(<AppVersionRow />);

      await userEvent.click(await screen.findByRole("button", { name: "Check for updates" }));

      expect(await screen.findAllByText(/GitHub's rate limit was reached/)).not.toHaveLength(0);
      expect(screen.getByText("Installed version: 1.2.3")).toBeInTheDocument();
    });

    it("inside the interval says that the result is from less than 15 minutes ago, with the time", async () => {
      vi.mocked(appUpdateApi.check).mockResolvedValue({ ...state({ available: false }), fresh: false });
      renderWithQuery(<AppVersionRow />);

      await userEvent.click(await screen.findByRole("button", { name: "Check for updates" }));

      expect(
        await screen.findByText(`You are up to date. Checked less than 15 minutes ago, at ${formatTime(CHECKED_AT)}.`),
      ).toBeInTheDocument();
    });

    it("keeps the row when the check request fails, and says why", async () => {
      vi.mocked(appUpdateApi.check).mockRejectedValue(new ApiError("Boom", 500, "Request failed", "The check failed."));
      renderWithQuery(<AppVersionRow />);

      await userEvent.click(await screen.findByRole("button", { name: "Check for updates" }));

      expect(await screen.findByText("The check failed.")).toBeInTheDocument();
      expect(screen.getByText("Installed version: 1.2.3")).toBeInTheDocument();
    });
  });

  describe("Update to", () => {
    const openConfirmation = async (user: ReturnType<typeof userEvent.setup>) => {
      await user.click(await screen.findByRole("button", { name: "Update to v1.2.4" }));
      return screen.getByRole("button", { name: "Yes, update" });
    };

    it("is not offered when nothing is available", async () => {
      vi.mocked(appUpdateApi.get).mockResolvedValue(state({ available: false }));
      renderWithQuery(<AppVersionRow />);

      await screen.findByText("Installed version: 1.2.3");
      expect(screen.queryByRole("button", { name: /Update to/ })).not.toBeInTheDocument();
    });

    it("asks first, saying what happens, and makes no request until Yes", async () => {
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);

      const yes = await openConfirmation(user);

      expect(
        screen.getByText(
          "Session Insights stops, installs v1.2.4 and starts again. The dashboard is unavailable for a few minutes. Update now?",
        ),
      ).toBeInTheDocument();
      expect(yes).toHaveFocus();
      expect(appUpdateApi.start).not.toHaveBeenCalled();
    });

    it("cancels with No, without a request", async () => {
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);
      await openConfirmation(user);

      await user.click(screen.getByRole("button", { name: "No" }));

      expect(screen.getByRole("button", { name: "Update to v1.2.4" })).toBeInTheDocument();
      expect(appUpdateApi.start).not.toHaveBeenCalled();
    });

    it("cancels with Esc, without a request", async () => {
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);
      await openConfirmation(user);

      await user.keyboard("{Escape}");

      expect(screen.getByRole("button", { name: "Update to v1.2.4" })).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Yes, update" })).not.toBeInTheDocument();
      expect(appUpdateApi.start).not.toHaveBeenCalled();
    });

    it("starts the update once, also on a double click, and keeps the button disabled while it runs", async () => {
      vi.mocked(appUpdateApi.version).mockResolvedValue("1.2.3");
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);
      const yes = await openConfirmation(user);

      await user.dblClick(yes);

      expect(appUpdateApi.start).toHaveBeenCalledTimes(1);
      expect(appUpdateApi.start).toHaveBeenCalledWith("v1.2.4");
      const busy = await screen.findByRole("button", { name: /Updating to v1.2.4/ });
      expect(busy).toHaveAttribute("aria-busy", "true");
      expect(busy).toBeDisabled();
      expect(screen.getByText(/Waiting for Session Insights to restart/)).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Check for updates" })).not.toBeInTheDocument();
    });

    it.each([
      ["a report or Evolve run is active", RUN_REFUSAL],
      ["the available update changed", "The available update changed. Check again."],
      ["a start is already running", "An update is already starting."],
    ])("shows the 409 for %s in place of the button, with no way to go on anyway", async (_case, detail) => {
      vi.mocked(appUpdateApi.start).mockRejectedValue(conflict(detail));
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);
      await user.click(await openConfirmation(user));

      expect(await screen.findByText(detail)).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /Update to/ })).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /anyway|continue|force/i })).not.toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Check for updates" })).toBeInTheDocument();
    });

    it("tells another failure with a toast and offers the button again", async () => {
      vi.mocked(appUpdateApi.start).mockRejectedValue(
        new ApiError(
          "x",
          422,
          "Unprocessable",
          "Could not start the update (Task Scheduler refused it). Nothing was changed.",
        ),
      );
      const user = userEvent.setup();
      renderWithQuery(<AppVersionRow />);
      await user.click(await openConfirmation(user));

      await waitFor(() =>
        expect(showToast).toHaveBeenCalledWith(
          "error",
          "Could not start the update",
          "Could not start the update (Task Scheduler refused it). Nothing was changed.",
        ),
      );
      expect(await screen.findByRole("button", { name: "Update to v1.2.4" })).toBeInTheDocument();
    });
  });

  describe("after the update was accepted", () => {
    beforeEach(() => {
      vi.useFakeTimers({ shouldAdvanceTime: true });
    });

    const accept = async () => {
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
      renderWithQuery(<AppVersionRow />);
      await user.click(await screen.findByRole("button", { name: "Update to v1.2.4" }));
      await user.click(screen.getByRole("button", { name: "Yes, update" }));
      await screen.findByText(/Waiting for Session Insights to restart/);
    };
    const wait = (ms: number) =>
      act(async () => {
        await vi.advanceTimersByTimeAsync(ms);
      });

    it("still reloads when the polled state shows the new version before /version does", async () => {
      // /version fails for 70 s, so the once-a-minute state poll reaches the new server first.
      const startedAt = Date.now();
      vi.mocked(appUpdateApi.version).mockImplementation(() =>
        Date.now() - startedAt < 70_000 ? Promise.reject(new Error("down")) : Promise.resolve("1.2.4"),
      );
      await accept();
      vi.mocked(appUpdateApi.get).mockResolvedValue(
        state({ currentVersion: "1.2.4", available: false, latestVersion: "1.2.4", latestTag: "v1.2.4" }),
      );

      await wait(80_000);

      await waitFor(() => expect(reloadPage).toHaveBeenCalledTimes(1));
      expect(window.sessionStorage.getItem("si-updated-to")).toBe("1.2.4");
      expect(screen.queryByText(/back on 1\.2\.4/)).not.toBeInTheDocument();
    });

    it("reloads the page when /version shows another version, and says what was installed after the reload", async () => {
      vi.mocked(appUpdateApi.version)
        .mockResolvedValueOnce("1.2.3")
        .mockRejectedValueOnce(new Error("down"))
        .mockResolvedValue("1.2.4");
      await accept();
      expect(reloadPage).not.toHaveBeenCalled();

      await wait(RECONNECT_POLL_MS * 3);

      await waitFor(() => expect(reloadPage).toHaveBeenCalledTimes(1));
      expect(window.sessionStorage.getItem("si-updated-to")).toBe("1.2.4");
    });

    it("tells the user that Session Insights is still not reachable after the wait, with Try again", async () => {
      vi.mocked(appUpdateApi.version).mockRejectedValue(new Error("down"));
      await accept();

      await wait(RECONNECT_TIMEOUT_MS + RECONNECT_POLL_MS);

      expect(await screen.findByText(/Session Insights is still not reachable/)).toBeInTheDocument();
      expect(reloadPage).not.toHaveBeenCalled();
      expect(screen.getByRole("button", { name: "Try again" })).toBeInTheDocument();
    });

    it("tells the user that Session Insights is back on the old version, which is another message", async () => {
      vi.mocked(appUpdateApi.version).mockResolvedValue("1.2.3");
      await accept();

      await wait(RECONNECT_TIMEOUT_MS + RECONNECT_POLL_MS);

      expect(await screen.findByText(/Session Insights is back on 1\.2\.3/)).toBeInTheDocument();
      expect(screen.queryByText(/still not reachable/)).not.toBeInTheDocument();
      expect(reloadPage).not.toHaveBeenCalled();
    });

    it("Try again leaves the failure and offers the update once more", async () => {
      vi.mocked(appUpdateApi.version).mockResolvedValue("1.2.3");
      await accept();
      await wait(RECONNECT_TIMEOUT_MS + RECONNECT_POLL_MS);
      await userEvent
        .setup({ advanceTimers: vi.advanceTimersByTime })
        .click(await screen.findByRole("button", { name: "Try again" }));

      expect(await screen.findByRole("button", { name: "Update to v1.2.4" })).toBeInTheDocument();
      expect(screen.queryByText(/back on 1\.2\.3/)).not.toBeInTheDocument();
    });
  });

  it("says what was installed once, on the page that reloaded after an update", async () => {
    window.sessionStorage.setItem("si-updated-to", "1.2.4");
    vi.mocked(appUpdateApi.get).mockResolvedValue(state({ currentVersion: "1.2.4", available: false }));
    const first = renderWithQuery(<AppVersionRow />);

    await screen.findByText("Installed version: 1.2.4");
    expect(showToast).toHaveBeenCalledWith("success", "Updated to v1.2.4");
    expect(window.sessionStorage.getItem("si-updated-to")).toBeNull();

    first.unmount();
    vi.mocked(showToast).mockClear();
    renderWithQuery(<AppVersionRow />);
    await screen.findByText("Installed version: 1.2.4");
    expect(showToast).not.toHaveBeenCalled();
  });

  it("ignores a stored value that is not a version", async () => {
    window.sessionStorage.setItem("si-updated-to", "<img src=x>");
    renderWithQuery(<AppVersionRow />);

    await screen.findByText("Installed version: 1.2.3");
    expect(showToast).not.toHaveBeenCalled();
  });
});
