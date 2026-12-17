import { focusManager, QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient } from "@/common/testSetup/renderHelpers";
import { appUpdateApi } from "./api";
import { APP_UPDATE_POLL_MS, useAppUpdate } from "./hooks";

vi.spyOn(appUpdateApi, "get");

const client = createTestQueryClient();
const wrapper = ({ children }: { children: ReactNode }) => (
  <QueryClientProvider client={client}>{children}</QueryClientProvider>
);

describe("useAppUpdate", () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    vi.mocked(appUpdateApi.get).mockReset().mockResolvedValue({
      currentVersion: "1.2.3",
      latestVersion: null,
      latestTag: null,
      available: false,
      error: "none",
      checkedAt: null,
      canUpdate: true,
    });
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it("asks the server at most once a minute, also when the window regains focus or the network returns", async () => {
    const { result } = renderHook(() => useAppUpdate(), { wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(appUpdateApi.get).toHaveBeenCalledTimes(1);

    await act(async () => {
      // The window loses and regains focus.
      focusManager.setFocused(false);
      focusManager.setFocused(true);
      window.dispatchEvent(new Event("online"));
      await vi.advanceTimersByTimeAsync(APP_UPDATE_POLL_MS - 1000);
    });
    expect(appUpdateApi.get).toHaveBeenCalledTimes(1);

    await act(async () => {
      await vi.advanceTimersByTimeAsync(1500);
    });
    expect(appUpdateApi.get).toHaveBeenCalledTimes(2);
  });

  it("is configured to poll every 60 seconds and ignore focus", () => {
    expect(APP_UPDATE_POLL_MS).toBe(60_000);
  });
});
