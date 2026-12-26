import { QueryClientProvider, type QueryClient } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient } from "@/common/testSetup/renderHelpers";
import { trendsKey } from "@/features/trends/api";
import { ApiError, apiClient } from "@/infrastructure/api";
import { consentKey, usageHistoryApi, usageHistoryKey, useUsageHistory, useUsageHistoryConsent } from "./api";
import { makeConsentView, makeUsageHistory } from "./testData";
import { useClearRetry } from "./useClearRetry";
import { useAnswerConsent, useStartNewProjectKey } from "./useUsageHistoryActions";

const original = apiClient.defaults.adapter;
let client: QueryClient;

const wrapper = ({ children }: { children: ReactNode }) => (
  <QueryClientProvider client={client}>{children}</QueryClientProvider>
);

const GIVE = {
  kind: "usage-history",
  action: "give",
  textVersion: 1,
  textRevision: 1,
  textVariant: "default-folder",
  textForm: "normal",
  surface: "prompt",
} as const;

beforeEach(() => {
  client = createTestQueryClient();
  // A figure of before the change, with no screen on it.
  client.setQueryDefaults(trendsKey, { gcTime: Infinity });
  client.setQueryData([...trendsKey, "figures"], "old figures");
});

afterEach(() => {
  apiClient.defaults.adapter = original;
  vi.restoreAllMocks();
});

const renderScreen = async <T,>(action: () => T) => {
  const consent = vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(makeConsentView());
  const get = vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
  const view = renderHook(() => ({ consent: useUsageHistoryConsent(), stored: useUsageHistory(), action: action() }), {
    wrapper,
  });
  await waitFor(() => expect(view.result.current.consent.data).toBeDefined());
  await waitFor(() => expect(view.result.current.stored.data).toBeDefined());
  consent.mockClear();
  get.mockClear();
  return { ...view, consent, get };
};

const figures = () => client.getQueryData([...trendsKey, "figures"]);

describe("useUsageHistoryConsent", () => {
  it("unreadableAnswer_GivesNoViewToAskFrom", async () => {
    apiClient.defaults.adapter = (config) =>
      Promise.resolve({ data: {}, status: 200, statusText: "OK", headers: {}, config });

    const view = renderHook(() => useUsageHistoryConsent(), { wrapper });

    await waitFor(() => expect(view.result.current.isError).toBe(true));
    expect(view.result.current.data).toBeUndefined();
  });

  it("key_IsNotBelowTheUsageHistoryKey", () => {
    expect(consentKey[0]).not.toBe(usageHistoryKey[0]);
  });

  it("secondReaderWithinFiveSeconds_AsksOnce", async () => {
    const view = await renderScreen(() => null);

    const second = renderHook(() => useUsageHistoryConsent(), { wrapper });

    await waitFor(() => expect(second.result.current.data).toBeDefined());
    expect(view.consent).not.toHaveBeenCalled();
  });
});

describe("useAnswerConsent", () => {
  it("answer_ReadsBothUsageHistoryQueriesAgainAndResetsTheTrends", async () => {
    vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });
    const view = await renderScreen(useAnswerConsent);

    await act(() => view.result.current.action.mutateAsync(GIVE));

    await waitFor(() => expect(view.consent).toHaveBeenCalledTimes(1));
    expect(view.get).toHaveBeenCalledTimes(1);
    expect(figures()).toBeUndefined();
  });

  it.each(["withdrawal-not-finished", "names-withdrawal-not-finished"])("%s_IsStillAChange", async (code) => {
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(
      new ApiError("Developer text.", 409, "Conflict", null, code),
    );
    const view = await renderScreen(useAnswerConsent);

    await act(() =>
      view.result.current.action
        .mutateAsync({ kind: "usage-history", action: "withdraw", surface: "settings" })
        .catch(() => undefined),
    );

    await waitFor(() => expect(view.consent).toHaveBeenCalledTimes(1));
    expect(view.get).toHaveBeenCalledTimes(1);
    expect(figures()).toBeUndefined();
    await waitFor(() => expect(view.result.current.action.error).toMatchObject({ code }));
  });
});

describe("useStartNewProjectKey", () => {
  it("start_ReadsAgainAndResetsTheTrends", async () => {
    vi.spyOn(usageHistoryApi, "startNewProjectKey").mockResolvedValue(undefined);
    const view = await renderScreen(useStartNewProjectKey);

    await act(() => view.result.current.action.mutateAsync());

    await waitFor(() => expect(view.consent).toHaveBeenCalledTimes(1));
    expect(view.get).toHaveBeenCalledTimes(1);
    expect(figures()).toBeUndefined();
  });
});

describe("useClearRetry beside the consent query", () => {
  it("retry_DoesNotPutTheConsentQueryBackToLoading", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockResolvedValue("done");
    const view = await renderScreen(useClearRetry);
    const loading: boolean[] = [];

    act(() => view.result.current.action.retry());
    await waitFor(() => {
      loading.push(view.result.current.consent.isPending);
      expect(view.get).toHaveBeenCalledTimes(1);
    });

    expect(loading).not.toContain(true);
    expect(view.result.current.consent.data).toBeDefined();
    expect(view.consent).not.toHaveBeenCalled();
  });
});
