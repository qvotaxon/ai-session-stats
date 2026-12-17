import { useState } from "react";
import { act, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { ApiError } from "@/infrastructure/api";
import { appUpdateApi, type AppUpdate } from "./api";
import { AppVersionRow } from "./AppVersionRow";
import { RECONNECT_TIMEOUT_MS } from "./hooks";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("@/lib/reloadPage", () => ({ reloadPage: vi.fn() }));
vi.spyOn(appUpdateApi, "get");
vi.spyOn(appUpdateApi, "start");
vi.spyOn(appUpdateApi, "version");

const state: AppUpdate = {
  currentVersion: "1.2.3",
  latestVersion: "1.2.4",
  latestTag: "v1.2.4",
  available: true,
  error: "none",
  checkedAt: "2026-12-16T10:05:00Z",
  canUpdate: true,
};

const unreachable = new ApiError(
  "Cannot reach the Session Insights service",
  null,
  "Cannot reach the Session Insights service",
  null,
  null,
  true,
);
const serverError = new ApiError(
  "The settings file is damaged.",
  500,
  "Internal Server Error",
  "The settings file is damaged.",
);

/** The Version row next to another card whose query failed, as on the Settings page. */
const Page = ({ error }: { error: Error }) => (
  <>
    <AppVersionRow />
    <QueryErrorAlert title="Could not load the settings" error={error} onRetry={() => undefined} />
  </>
);

describe("The calm state of other cards while an update restarts the server", () => {
  beforeEach(() => {
    window.sessionStorage.clear();
    vi.useFakeTimers({ shouldAdvanceTime: true });
    vi.mocked(appUpdateApi.get).mockReset().mockResolvedValue(state);
    vi.mocked(appUpdateApi.start).mockReset().mockResolvedValue(undefined);
    vi.mocked(appUpdateApi.version).mockReset().mockRejectedValue(new Error("down"));
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  const confirmUpdate = async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    await user.click(await screen.findByRole("button", { name: "Update to v1.2.4" }));
    await user.click(screen.getByRole("button", { name: "Yes, update" }));
    await screen.findByText(/Waiting for Session Insights to restart\. This can take/);
  };

  it("shows a calm note, with no red card and no Try again, for an unreachable server during the wait", async () => {
    renderWithQuery(<Page error={unreachable} />);
    expect(await screen.findByText("Could not load the settings")).toBeInTheDocument();

    await confirmUpdate();

    expect(screen.queryByText("Could not load the settings")).not.toBeInTheDocument();
    expect(screen.queryByText("Cannot reach the Session Insights service")).not.toBeInTheDocument();
    expect(screen.getByText("Waiting for Session Insights to restart")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
  });

  it("never softens an error answered by a live server, also during the wait", async () => {
    renderWithQuery(<Page error={serverError} />);
    await confirmUpdate();

    expect(screen.getByText("Could not load the settings")).toBeInTheDocument();
    expect(screen.getByText("The settings file is damaged.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Try again" })).toBeInTheDocument();
  });

  it("returns to the normal error card when the wait times out", async () => {
    renderWithQuery(<Page error={unreachable} />);
    await confirmUpdate();
    expect(screen.queryByText("Could not load the settings")).not.toBeInTheDocument();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(RECONNECT_TIMEOUT_MS + 5_000);
    });

    expect(await screen.findByText(/Session Insights is still not reachable/)).toBeInTheDocument();
    expect(screen.getByText("Could not load the settings")).toBeInTheDocument();
    expect(screen.getByText("Cannot reach the Session Insights service")).toBeInTheDocument();
  });

  it("returns to the normal error card when the user chooses Try again after a failed wait", async () => {
    renderWithQuery(<Page error={unreachable} />);
    await confirmUpdate();
    await act(async () => {
      await vi.advanceTimersByTimeAsync(RECONNECT_TIMEOUT_MS + 5_000);
    });
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });

    await user.click((await screen.findAllByRole("button", { name: "Try again" }))[0]!);

    expect(screen.queryByText("Waiting for Session Insights to restart")).not.toBeInTheDocument();
    expect(screen.getByText("Could not load the settings")).toBeInTheDocument();
  });

  it("does not soften anything when no update was confirmed in this page", async () => {
    renderWithQuery(<Page error={unreachable} />);

    expect(await screen.findByText("Installed version: 1.2.3")).toBeInTheDocument();
    expect(screen.getByText("Could not load the settings")).toBeInTheDocument();
    expect(screen.getByText("Cannot reach the Session Insights service")).toBeInTheDocument();
    expect(screen.queryByText("Waiting for Session Insights to restart")).not.toBeInTheDocument();
  });

  it("is over as soon as the Version row leaves the page, so another page is never softened", async () => {
    const Pages = () => {
      const [onSettings, setOnSettings] = useState(true);
      return (
        <>
          <button onClick={() => setOnSettings(false)}>Go to another page</button>
          {onSettings && <AppVersionRow />}
          <QueryErrorAlert title="Could not load the settings" error={unreachable} onRetry={() => undefined} />
        </>
      );
    };
    renderWithQuery(<Pages />);
    await confirmUpdate();
    expect(screen.queryByText("Could not load the settings")).not.toBeInTheDocument();

    await userEvent
      .setup({ advanceTimers: vi.advanceTimersByTime })
      .click(screen.getByRole("button", { name: "Go to another page" }));

    expect(await screen.findByText("Could not load the settings")).toBeInTheDocument();
  });
});
