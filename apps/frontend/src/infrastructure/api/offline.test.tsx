import { onlineManager, QueryClientProvider } from "@tanstack/react-query";
import { act, render, renderHook, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { UpdateRestartProvider } from "@/common/updateRestart/UpdateRestartProvider";
import { appUpdateApi } from "@/features/app-update/api";
import { useCheckAppUpdate, useStartAppUpdate } from "@/features/app-update/hooks";
import { evolveApi } from "@/features/evolve/evolveApi";
import { overviewApi, useCheckHarnessUpdates, useUpdateHarness } from "@/features/overview/api";
import { reportsApi } from "@/features/reports/api/reportsApi";
import { useCancelReport, useDownloadReport, useGenerateReport } from "@/features/reports/hooks/useReports";
import type { ReportRun } from "@/features/reports/schemas";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { protectionApi } from "@/features/settings/api/protectionApi";
import { settingsApi } from "@/features/settings/api/settingsApi";
import { useDisableProtection, useEnableProtection } from "@/features/settings/hooks/useProtection";
import { useSetNotificationsEnabled, useSetTerminal } from "@/features/settings/hooks/useSettings";
import { usageHistoryApi } from "@/features/usage-history/api";
import { UsageHistoryCard } from "@/features/usage-history/components/UsageHistoryCard";
import { makeConsentView, makeUsageHistory } from "@/features/usage-history/testData";
import { useClearRetry } from "@/features/usage-history/useClearRetry";
import {
  useAnswerConsent,
  useExportUsageHistory,
  useStartNewProjectKey,
} from "@/features/usage-history/useUsageHistoryActions";
import { ApiError } from "./apiError";
import { createQueryClient } from "./queryClient";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));

// The server runs on this machine, so the browser's `offline` event says nothing about it (issue: a withdrawal that was
// held back until `online`, and lost when the page closed). "Continue session" has its own test beside its button.

/** A request that is never answered: these tests only count what goes out. */
const pending = () => new Promise<never>(() => {});

const wrapper = () => {
  const client = createQueryClient();
  return ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>
      <UpdateRestartProvider>{children}</UpdateRestartProvider>
    </QueryClientProvider>
  );
};

const fire = (name: "online" | "offline") =>
  act(async () => {
    window.dispatchEvent(new Event(name));
    await new Promise((resolve) => setTimeout(resolve, 0));
  });

/** The request went out once while offline, and the browser coming back online sends nothing more. */
const expectSentOnce = async (request: unknown) => {
  await vi.waitFor(() => expect(request).toHaveBeenCalledTimes(1));
  await fire("online");
  expect(request).toHaveBeenCalledTimes(1);
};

afterEach(() => {
  // Module state of the library: without this the next test starts offline.
  onlineManager.setOnline(true);
  vi.restoreAllMocks();
});

type Action = () => { request: unknown; useAction: () => () => void };

const actions: [string, Action][] = [
  [
    "withdraw permission",
    () => ({
      request: vi.spyOn(usageHistoryApi, "answerConsent").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useAnswerConsent();
        return () => mutate({ kind: "usage-history", action: "withdraw", surface: "settings" });
      },
    }),
  ],
  [
    "give permission",
    () => ({
      request: vi.spyOn(usageHistoryApi, "answerConsent").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useAnswerConsent();
        const text = { textVersion: 1, textRevision: 1, textVariant: "default-folder", textForm: "normal" };
        return () => mutate({ kind: "usage-history", action: "give", surface: "settings", ...text });
      },
    }),
  ],
  [
    "Clear and its retry",
    () => ({
      request: vi.spyOn(usageHistoryApi, "clear").mockReturnValue(pending()),
      useAction: () => useClearRetry().retry,
    }),
  ],
  [
    "export usage history",
    () => ({
      request: vi.spyOn(usageHistoryApi, "exportCopy").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useExportUsageHistory();
        return () => mutate();
      },
    }),
  ],
  [
    "new project key",
    () => ({
      request: vi.spyOn(usageHistoryApi, "startNewProjectKey").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useStartNewProjectKey();
        return () => mutate();
      },
    }),
  ],
  [
    "start report",
    () => ({
      request: vi.spyOn(reportsApi, "create").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useGenerateReport("s1");
        return () => mutate();
      },
    }),
  ],
  [
    "cancel report",
    () => ({
      request: vi.spyOn(reportsApi, "cancel").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useCancelReport("s1");
        return () => mutate({ id: "r1" } as ReportRun);
      },
    }),
  ],
  [
    "download report",
    () => ({
      request: vi.spyOn(reportsApi, "download").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useDownloadReport("s1");
        return () => mutate({ id: "r1", version: 1 } as ReportRun);
      },
    }),
  ],
  [
    "start app update",
    () => ({
      request: vi.spyOn(appUpdateApi, "start").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useStartAppUpdate();
        return () => mutate("v9.9.9");
      },
    }),
  ],
  [
    "check for an app update",
    () => ({
      request: vi.spyOn(appUpdateApi, "check").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useCheckAppUpdate();
        return () => mutate();
      },
    }),
  ],
  [
    "plugin update",
    () => ({
      request: vi.spyOn(overviewApi, "update").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useUpdateHarness();
        return () => mutate({} as Parameters<typeof overviewApi.update>[0]);
      },
    }),
  ],
  [
    "plugin update check",
    () => ({
      request: vi.spyOn(overviewApi, "checkUpdates").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useCheckHarnessUpdates();
        return () => mutate();
      },
    }),
  ],
  [
    "terminal choice",
    () => ({
      request: vi.spyOn(settingsApi, "setTerminal").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useSetTerminal();
        return () => mutate("wt");
      },
    }),
  ],
  [
    "notifications switch",
    () => ({
      request: vi.spyOn(settingsApi, "setNotificationsEnabled").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useSetNotificationsEnabled();
        return () => mutate(true);
      },
    }),
  ],
  [
    "add deny rules",
    () => ({
      request: vi.spyOn(protectionApi, "enable").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useEnableProtection();
        return () => mutate();
      },
    }),
  ],
  [
    "remove deny rules",
    () => ({
      request: vi.spyOn(protectionApi, "disable").mockReturnValue(pending()),
      useAction: () => {
        const { mutate } = useDisableProtection();
        return () => mutate();
      },
    }),
  ],
];

describe("after the browser reported no network", () => {
  it.each(actions)("sends at once, and only once: %s", async (_name, arrange) => {
    const { request, useAction } = arrange();
    const { result } = renderHook(useAction, { wrapper: wrapper() });
    await fire("offline");

    act(() => result.current());

    await expectSentOnce(request);
  });

  it("sends at once, and only once: Evolve analysis", async () => {
    const user = userEvent.setup();
    const request = vi.spyOn(evolveApi, "analyze").mockReturnValue(pending());
    vi.spyOn(evolveApi, "projects").mockResolvedValue([]);
    vi.spyOn(sessionsApi, "list").mockResolvedValue({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    renderApp("/evolve?sessionId=3f2504e0-4f89-11d3-9a0c-0305e82c3301", createQueryClient());
    await screen.findByRole("heading", { name: "Evolve" });
    await fire("offline");

    await user.click(screen.getByRole("checkbox"));
    await user.click(screen.getByRole("button", { name: "Analyze" }));

    await expectSentOnce(request);
  });

  it("loads a card that is opened afterwards", async () => {
    vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(makeConsentView());
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
    const Wrapper = wrapper();
    const view = render(<Wrapper>empty</Wrapper>);
    await fire("offline");

    view.rerender(
      <Wrapper>
        <UsageHistoryCard />
      </Wrapper>,
    );

    expect(await screen.findByRole("switch", { name: "Keep usage history" })).toBeInTheDocument();
  });

  const openCard = async (state: "given" | "declined") => {
    const base = makeConsentView();
    const consent = vi
      .spyOn(usageHistoryApi, "consent")
      .mockResolvedValue({ ...base, usageHistory: { ...base.usageHistory, state } });
    const usage = vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
    render(<UsageHistoryCard />, { wrapper: wrapper() });
    const toggle = await screen.findByRole("switch", { name: "Keep usage history" });
    await fire("offline");
    return { consent, usage, toggle };
  };

  it("answers the consent dialog at once and closes it", async () => {
    const user = userEvent.setup();
    const request = vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });
    const { toggle } = await openCard("declined");

    await user.click(toggle);
    await user.click(await screen.findByRole("button", { name: "Keep" }));

    await vi.waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await expectSentOnce(request);
  });

  it("says that a withdrawal failed when the server is gone, and keeps the switch on", async () => {
    const user = userEvent.setup();
    const gone = new ApiError("Cannot reach the service.", null, "Cannot reach", null, null, true);
    const request = vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(gone);
    const { consent, usage, toggle } = await openCard("given");
    consent.mockRejectedValue(gone);
    usage.mockRejectedValue(gone);

    await user.click(toggle);
    await user.click(screen.getByRole("button", { name: "Yes, delete" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Cannot reach the service.");
    expect(screen.getByRole("switch", { name: "Keep usage history" })).toBeChecked();
    await expectSentOnce(request);
  });
});
