import { QueryClientProvider } from "@tanstack/react-query";
import { createMemoryHistory, createRootRoute, createRouter, RouterProvider } from "@tanstack/react-router";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient } from "@/common/testSetup/renderHelpers";
import { apiClient } from "@/infrastructure/api";
import { consentKey, usageHistoryApi, type UsageHistoryConsent } from "../api";
import { makeConsentView } from "../testData";
import { UsageHistoryPausedBanner } from "./UsageHistoryPausedBanner";

const TITLE = "A made-up paused title";
const CONTEXT = "A made-up context sentence, with its own punctuation.";

const view = (paused: boolean, banner: UsageHistoryConsent["ownSessions"]["banner"]) =>
  makeConsentView({ ownSessions: { ...makeConsentView().ownSessions, flagRaised: paused, paused, banner } });

const pausedView = view(true, { title: TITLE, context: CONTEXT });

const renderBanner = () => {
  const client = createTestQueryClient();
  const route = createRootRoute({ component: UsageHistoryPausedBanner });
  const router = createRouter({ routeTree: route, history: createMemoryHistory({ initialEntries: ["/"] }) });
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return client;
};

const banner = () => screen.queryByRole("status", { name: "Usage history" });

/** Waits until the consent question has been answered, so that "nothing is shown" is about the answer. */
const settled = (client: ReturnType<typeof createTestQueryClient>) =>
  waitFor(() => expect(client.getQueryState(consentKey)?.fetchStatus).toBe("idle"));

afterEach(() => vi.restoreAllMocks());

describe("UsageHistoryPausedBanner", () => {
  it("Banner_Paused_IsAWarningStatusWithTheServersWordsAndOneAction", async () => {
    vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(pausedView);
    renderBanner();

    const shown = await screen.findByRole("status", { name: "Usage history" });

    expect(shown).toHaveAttribute("data-variant", "warning");
    expect(within(shown).getByText(TITLE)).toBeInTheDocument();
    expect(within(shown).getByText(CONTEXT)).toBeInTheDocument();
    expect(shown.textContent).toBe(`${TITLE}${CONTEXT}Open Settings`);
    expect(within(shown).getByRole("link", { name: "Open Settings" })).toBeInTheDocument();
    expect(within(shown).queryByRole("button")).not.toBeInTheDocument();
  });

  it.each([
    ["not paused", () => Promise.resolve(view(false, null))],
    ["not paused, words sent anyway", () => Promise.resolve(view(false, { title: TITLE, context: CONTEXT }))],
    ["failed", () => Promise.reject(new Error("down"))],
  ])("Banner_%s_ShowsNothing", async (_name, answer) => {
    vi.spyOn(usageHistoryApi, "consent").mockImplementation(answer);
    const client = renderBanner();

    await settled(client);

    expect(banner()).not.toBeInTheDocument();
  });

  it("Banner_Loading_ShowsNothing", async () => {
    const consent = vi.spyOn(usageHistoryApi, "consent").mockReturnValue(new Promise(() => {}));
    renderBanner();

    await waitFor(() => expect(consent).toHaveBeenCalled());

    expect(banner()).not.toBeInTheDocument();
  });

  it("Banner_UnreadableAnswer_ShowsNothing", async () => {
    const get = vi.spyOn(apiClient, "get").mockResolvedValue({ data: {} });
    const client = renderBanner();

    await waitFor(() => expect(client.getQueryState(consentKey)?.status).toBe("error"));

    expect(get).toHaveBeenCalled();
    expect(banner()).not.toBeInTheDocument();
  });

  it("Banner_LaterReadFails_KeepsTheLastAnswer", async () => {
    const consent = vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(pausedView);
    const client = renderBanner();
    await screen.findByRole("status", { name: "Usage history" });
    consent.mockRejectedValue(new Error("down"));

    await act(() => client.refetchQueries({ queryKey: consentKey }));

    expect(client.getQueryState(consentKey)?.status).toBe("error");
    expect(banner()).toBeInTheDocument();
  });
});
