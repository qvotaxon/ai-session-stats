import { act, screen, waitFor, within } from "@testing-library/react";
import type { QueryClient } from "@tanstack/react-query";
import userEvent from "@testing-library/user-event";
import { cloneElement, useEffect, useState, type ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderInRouter } from "@/common/testSetup/renderInRouter";
import { usageHistoryApi } from "@/features/usage-history/api";
import { makeUsageHistory } from "@/features/usage-history/testData";
import { ApiError } from "@/infrastructure/api";
import { createQueryClient } from "@/infrastructure/api/queryClient";
import { trendsApi, trendsKey, type TrendsData } from "../api";
import { DEFAULT_TRENDS_SEARCH, type TrendsSearch } from "../searchParams";
import { answer, gap, namesAnswer, PROJECT_ID, source, week } from "../testData";
import { TrendsView, WAITING_LIMIT_MS, WAITING_POLL_MS } from "./TrendsView";

// jsdom has no layout, so the responsive container would give the chart no size and draw nothing.
vi.mock("recharts", async (importOriginal) => {
  const actual = await importOriginal<typeof import("recharts")>();
  return {
    ...actual,
    ResponsiveContainer: ({ children }: { children: ReactElement<{ width?: number; height?: number }> }) =>
      cloneElement(children, { width: 400, height: 160 }),
  };
});

const respond = (data: TrendsData) => vi.spyOn(trendsApi, "get").mockResolvedValue(data);

/** `go` changes the search from outside, as the page does on Back or a link. */
const renderTrends = (initial: Partial<TrendsSearch> = {}, client?: QueryClient) => {
  const outside: { go: (next: Partial<TrendsSearch>) => void } = { go: () => {} };
  const View = () => {
    const [search, setSearch] = useState<TrendsSearch>({ ...DEFAULT_TRENDS_SEARCH, ...initial });
    useEffect(() => {
      outside.go = (next) => setSearch((current) => ({ ...current, ...next }));
    }, []);
    return <TrendsView search={search} onSearchChange={setSearch} />;
  };
  return { ...renderInRouter(View, client), go: (next: Partial<TrendsSearch>) => act(() => outside.go(next)) };
};

const card = async (name: string) =>
  (await screen.findByRole("heading", { level: 2, name })).closest<HTMLElement>('[data-slot="trend-card"]')!;

const noFigures = () => expect(document.querySelector('[data-slot="trend-card"]')).toBeNull();

const nothing = { projects: [], sessionsWithoutProjectName: [], sources: [] };

// The names card asks for itself; without an answer it stays loading and the other cards do not wait for it.
beforeEach(() => {
  vi.spyOn(trendsApi, "names").mockImplementation(() => new Promise(() => {}));
});

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("TrendsView after a withdrawal that is not saved", () => {
  it("render_HistoryStopped_SaysSoAndShowsNoFigures", async () => {
    respond(answer({ ...nothing, stopped: true }));
    renderTrends();

    expect(
      await screen.findByText("Trends does not use the stored history, because your withdrawal is not saved."),
    ).toBeInTheDocument();
    noFigures();
  });

  it("render_NamesStopped_SaysSoInTheNamesCard", async () => {
    respond(answer());
    vi.spyOn(trendsApi, "names").mockResolvedValue(namesAnswer({ stopped: true }));
    renderTrends();

    expect(
      await screen.findByText(/Trends does not use the stored names, because your withdrawal for names is not saved./),
    ).toBeInTheDocument();
  });
});

describe("TrendsView figures", () => {
  it("render_BothSources_ShowsSevenCardsWithOneChartPerSource", async () => {
    respond(answer());
    renderTrends();

    const sessions = await card("Sessions");
    expect(document.querySelectorAll('[data-slot="trend-card"]')).toHaveLength(7);
    expect(within(sessions).getByRole("region", { name: "Claude" })).toBeInTheDocument();
    expect(within(sessions).getByRole("region", { name: "Copilot" })).toBeInTheDocument();
    expect(sessions.querySelectorAll('[data-slot="week-chart"]')).toHaveLength(2);
  }, 10_000);

  it("render_PageHeader_SaysFiguresComeFromTheStoredUsageHistory", async () => {
    respond(answer());
    renderTrends();

    expect(await screen.findByText("Weekly figures from your stored usage history.")).toBeInTheDocument();
  });

  it("figuresTable_Opened_IsOutsideAnyHiddenOrImageContainer", async () => {
    respond(answer({ sources: [source([week(), gap("2026-W50")])] }));
    renderTrends();

    await userEvent.click(within(await card("Tokens by type")).getByRole("button", { name: "Figures per week" }));

    const table = screen.getByRole("table", { name: "Tokens by type per week, Claude" });
    expect(table.closest('[aria-hidden="true"], [role="img"]')).toBeNull();
    expect(within(table).getByRole("rowheader", { name: "Week of 30 Nov" })).toBeInTheDocument();
    expect(within(table).getByText("No stored sessions")).toBeInTheDocument();
    expect(within(table).getByText("not available")).toBeInTheDocument();
  });

  it("render_BothWithOneSourceMissing_ShowsTheOtherAloneAndSaysSo", async () => {
    respond(answer({ sources: [source([week()])] }));
    renderTrends();

    const sessions = await card("Sessions");
    expect(within(sessions).queryByRole("region", { name: "Copilot" })).toBeNull();
    expect(screen.getByText("No stored Copilot sessions.")).toBeInTheDocument();
  });

  it.each([
    ["a missing source", [source([week()])]],
    ["a source with no weeks", [source([week()]), source([], { source: "copilot" })]],
  ])("render_ChosenSourceWith%s_SaysSoPerCard", async (_, sources) => {
    respond(answer({ sources }));
    renderTrends({ source: "copilot" });

    await card("Sessions");
    expect(screen.getAllByText("No stored Copilot sessions in this period.")).toHaveLength(7);
  });

  it("render_ProjectCounts_ArePerSourceAndAnUnlistedProjectStaysSelected", async () => {
    respond(answer({ sessionsWithoutProjectName: [{ source: "copilot", sessions: 1 }] }));
    renderTrends({ project: "b".repeat(64) });

    expect(await screen.findByRole("combobox", { name: "Project" })).toHaveTextContent("Project without a name");
    expect(screen.getByText(/Sessions without a known project name: Copilot 1\./)).toBeInTheDocument();
  });

  it.each([
    ["new-text-pending", undefined, "No new history is kept until you answer in Settings."],
    [
      "new-text-declined",
      undefined,
      "You did not accept the changed text, so no new history is kept. Settings has the choices.",
    ],
    ["given", undefined, /has not finished reading your sessions/],
    ["given", 1, /^1 session is no longer updated/],
    ["given", 2, /^2 sessions are no longer updated/],
  ] as const)("render_%s_Held%s_AddsItsLine", async (usageHistory, heldSessions, line) => {
    respond(answer({ usageHistory, heldSessions }));
    renderTrends();

    expect(await screen.findByText(line)).toBeInTheDocument();
    if (usageHistory !== "given") expect(screen.queryByText(/has not finished reading/)).toBeNull();
  });
});

describe("TrendsView lines and charts", () => {
  it("render_Figures_SaysWhenEachHistoryStarts", async () => {
    respond(answer());
    renderTrends();

    expect(await screen.findByText("Claude history starts on 30 Nov. Earlier sessions are not in it.")).toBeVisible();
    expect(screen.getByText("Copilot history starts on 30 Nov. Earlier sessions are not in it.")).toBeVisible();
  });

  it("render_ProjectWithAnotherKeyRange_SaysSo", async () => {
    respond(answer({ sources: [source([week()], { otherProjectKeys: [{ from: "2026-11-24", to: "2026-12-03" }] })] }));
    renderTrends({ project: PROJECT_ID });

    expect(
      await screen.findByText(
        "From 24 Nov to 3 Dec, Claude history is stored under another project key, so it is not known which of it belongs to this project.",
      ),
    ).toBeVisible();
  });

  it("render_SmallCounts_HaveNoFractionOnTheAxis", async () => {
    respond(answer({ sources: [source([week({ sessions: 1 })])] }));
    renderTrends();

    const ticks = [...(await card("Sessions")).querySelectorAll(".recharts-cartesian-axis-tick-value")];

    expect(ticks.length).toBeGreaterThan(1);
    expect(ticks.filter((tick) => tick.textContent!.includes("."))).toHaveLength(0);
  });

  it("render_Charts_HoldNoFocusStop", async () => {
    respond(answer());
    renderTrends();
    await card("Sessions");

    const charts = [...document.querySelectorAll('[data-slot="week-chart"]')];
    expect(charts.every((chart) => chart.querySelector("svg.recharts-surface") !== null)).toBe(true);
    expect(charts.flatMap((chart) => [...chart.querySelectorAll('[tabindex]:not([tabindex="-1"])')])).toHaveLength(0);
  });
});

describe("TrendsView in place of figures", () => {
  it.each([
    [{ clearPending: true }, /^The Clear is not finished, so no figures are shown\./],
    [{ usageHistory: "withdrawn", clearPending: true }, "Usage history is off, so no trends are shown."],
    [{ usageHistory: "record-missing" }, /^The record of your permission cannot be found/],
    [{ storeUnreadable: true }, /Nothing was deleted\.$/],
    [{ ...nothing, heldSessions: 0 }, "No figures yet."],
  ] as const)("render_%o_ShowsNoFiguresNorFilters", async (overrides, line) => {
    respond(answer({ ...overrides }));
    renderTrends();

    expect(await screen.findByText(line)).toBeInTheDocument();
    noFigures();
    expect(screen.queryByRole("radiogroup")).toBeNull();
    expect(screen.queryByText(/checkout-service/)).toBeNull();
  });

  it("render_ProjectWithoutRows_KeepsTheFilters", async () => {
    respond(answer({ sources: [] }));
    renderTrends({ project: PROJECT_ID });

    await card("Sessions");
    expect(screen.getByRole("radiogroup", { name: "Source" })).toBeInTheDocument();
  });

  it("render_NothingStoredYet_AsksAgainAndStopsAfterTenMinutes", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const get = respond(answer(nothing));
    renderTrends();
    await screen.findByText(/No figures yet\. They appear here/);

    await act(() => vi.advanceTimersByTimeAsync(WAITING_POLL_MS));
    expect(get.mock.calls.length).toBeGreaterThan(1);

    await act(() => vi.advanceTimersByTimeAsync(WAITING_LIMIT_MS));
    expect(screen.getByText(/If this stays, look at Usage history in Settings/)).toBeInTheDocument();
    const calls = get.mock.calls.length;
    await act(() => vi.advanceTimersByTimeAsync(WAITING_POLL_MS * 4));
    expect(get.mock.calls.length).toBe(calls);
  });
});

describe("TrendsView requests and memory", () => {
  const never = () => new Promise<TrendsData>(() => {});

  it("sourceChange_AsksNothingAndNeverSendsSourceOrTo", async () => {
    const get = respond(answer());
    renderTrends();

    await userEvent.click(await screen.findByRole("radio", { name: "Claude" }));

    expect(get).toHaveBeenCalledTimes(1);
    expect(Object.keys(get.mock.calls[0][0])).toEqual(["from"]);
  });

  it("rangeChange_WhileLoading_KeepsTheBarAndItsFocusAndShowsNoOldFigures", async () => {
    const get = respond(answer());
    renderTrends();
    const all = await screen.findByRole("radio", { name: "All" });
    get.mockImplementation(never);

    await userEvent.click(all);

    await waitFor(() => expect(document.querySelector('[data-slot="trends-loading"]')).not.toBeNull());
    noFigures();
    expect(all).toHaveFocus();
    expect(get.mock.lastCall![0]).toEqual({});
  });

  it("answerWithoutHistory_AfterAFilterChange_EmptiesTheProjectList", async () => {
    const get = respond(answer());
    const { go } = renderTrends();
    const all = await screen.findByRole("radio", { name: "All" });
    get.mockResolvedValue(answer({ ...nothing, usageHistory: "withdrawn" }));

    await userEvent.click(all);

    await screen.findByText("Usage history is off, so no trends are shown.");
    expect(screen.queryByRole("combobox", { name: "Project" })).toBeNull();

    get.mockImplementation(never);
    go({ range: "4w" });

    await waitFor(() => expect(document.querySelector('[data-slot="trends-loading"]')).not.toBeNull());
    expect(screen.queryByRole("combobox", { name: "Project" })).toBeNull();
  });

  it("resetQueries_OnAMountedView_RemovesFiguresAndNamesBeforeTheNewAnswer", async () => {
    const get = respond(answer());
    const { queryClient } = renderTrends({ project: PROJECT_ID });
    await card("Sessions");
    get.mockImplementation(never);

    act(() => void queryClient.resetQueries({ queryKey: trendsKey }));

    await waitFor(noFigures);
    expect(screen.queryByText(/checkout-service/)).toBeNull();
  });

  it("leaveAndReturn_WithTheAppsQueryClient_ShowsNoEarlierFigureOrName", async () => {
    // The app's client keeps a query for five minutes; the test client does not, so it would prove nothing here.
    const client = createQueryClient();
    const get = respond(answer());
    const first = renderTrends({ project: PROJECT_ID }, client);
    await card("Sessions");
    first.unmount();
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    get.mockImplementation(never);

    renderTrends({ project: PROJECT_ID }, client);

    await waitFor(() => expect(document.querySelector('[data-slot="trends-loading"]')).not.toBeNull());
    noFigures();
    expect(screen.queryByText(/checkout-service/)).toBeNull();
  });

  it.each([
    ["TheSameFilters", false],
    ["AFilterChangeThatIsStillLoading", true],
  ])("resetQueries_Then_AFailedRequest_After%s_ShowsNoEarlierName", async (_, changeFirst) => {
    const get = respond(answer({ sessionsWithoutProjectName: [{ source: "claude", sessions: 4 }] }));
    const { queryClient, go } = renderTrends({ project: PROJECT_ID });
    await card("Sessions");
    if (changeFirst) {
      get.mockImplementation(never);
      go({ range: "4w" });
      expect(screen.getByRole("combobox", { name: "Project" })).toBeInTheDocument();
    }
    get.mockRejectedValue(new Error("The server did not answer."));

    await act(() => queryClient.resetQueries({ queryKey: trendsKey }));

    expect(await screen.findByText("Trends could not load")).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Project" })).toBeNull();
    expect(screen.queryByText(/checkout-service|Claude 4/)).toBeNull();
  });

  it("errorAfterAGoodAnswer_ShowsNoFigures", async () => {
    const get = respond(answer());
    const { queryClient } = renderTrends();
    await card("Sessions");
    get.mockRejectedValue(new Error("The server did not answer."));

    await act(() => queryClient.refetchQueries({ queryKey: trendsKey }));

    expect(await screen.findByText("Trends could not load")).toBeInTheDocument();
    noFigures();
  });
});

describe("TrendsView names card", () => {
  it("render_Figures_PutsTheNamesCardBetweenSkillsAndHarness", async () => {
    respond(answer());
    renderTrends();
    await card("Sessions");

    expect(screen.getAllByRole("heading", { level: 2 }).map((heading) => heading.textContent)).toEqual([
      "Tokens by type",
      "Models",
      "Sessions",
      "Tool calls and failures",
      "Hook runs and failures",
      "Skills and subagents",
      "Usage by name",
      "Harness in effect",
    ]);
  });

  it("render_HooksCard_StandsAfterToolCallsWithItsCardLine", async () => {
    respond(answer());
    renderTrends();

    const hooks = await card("Hook runs and failures");

    expect(hooks.previousElementSibling).toBe(await card("Tool calls and failures"));
    expect(
      within(hooks).getByText(
        "A lower rate is not better in itself, and is no reason to remove a hook. This card does not show how often a hook blocked an action or stopped the turn.",
      ),
    ).toBeVisible();
  });

  it("render_ProjectAndSource_AsksNamesWithTheRangeAndProjectOnly", async () => {
    respond(answer());
    const names = vi.spyOn(trendsApi, "names").mockResolvedValue(namesAnswer());
    renderTrends({ project: PROJECT_ID, source: "copilot" });

    expect(await screen.findByText("explorer")).toBeVisible();
    expect(names.mock.calls.map(([params]) => params)).toEqual([
      { from: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/), project: PROJECT_ID },
    ]);
    expect(screen.queryByText("release-notes")).toBeNull();
  });

  it.each([
    [{ usageHistory: "withdrawn" }, "Usage history is off, so no trends are shown."],
    [{ clearPending: true }, /^The Clear is not finished/],
    [{ ...nothing }, /^No figures yet/],
  ] as const)("render_NoFigures_%o_AsksNoNames", async (overrides, line) => {
    respond(answer({ ...overrides }));
    const names = vi.spyOn(trendsApi, "names");
    renderTrends();

    await screen.findByText(line);

    expect(names).not.toHaveBeenCalled();
  });

  it("rangeChange_WhileLoading_ShowsNoEarlierName", async () => {
    const get = respond(answer());
    vi.spyOn(trendsApi, "names").mockResolvedValue(namesAnswer());
    const { go } = renderTrends();
    await screen.findByText("release-notes");
    get.mockImplementation(() => new Promise(() => {}));

    go({ range: "4w" });

    await waitFor(() => expect(screen.queryByText("release-notes")).toBeNull());
  });

  it("leaveAndReturn_WithTheAppsQueryClient_ShowsNoEarlierName", async () => {
    const client = createQueryClient();
    respond(answer());
    const names = vi.spyOn(trendsApi, "names").mockResolvedValue(namesAnswer());
    const first = renderTrends({}, client);
    await screen.findByText("release-notes");
    first.unmount();
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    names.mockImplementation(() => new Promise(() => {}));

    renderTrends({}, client);

    await card("Sessions");
    expect(screen.queryByText("release-notes")).toBeNull();
  }, 10_000);
});

describe("TrendsView after a Clear that did not finish", () => {
  const tryAgain = async () => userEvent.click(await screen.findByRole("button", { name: "Try again" }));

  it("tryAgain_Works_LoadsAgainAndKeepsTheFocusedMessage", async () => {
    const get = respond(answer({ clearPending: true }));
    vi.spyOn(usageHistoryApi, "clear").mockImplementation(async () => {
      get.mockResolvedValue(answer({ ...nothing, heldSessions: 0 }));
      return "done";
    });
    renderTrends();

    await tryAgain();

    expect(await screen.findByText("No figures yet.")).toBeInTheDocument();
    expect(screen.queryByText(/^The Clear is not finished/)).toBeNull();
    expect(screen.getByText("Your usage history is cleared.").closest('[role="status"]')).toHaveFocus();
  });

  it("tryAgain_FailsAgain_KeepsTheStepsAndTheFocusOnTheButton", async () => {
    const get = respond(answer({ clearPending: true }));
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(
      makeUsageHistory({ clearPending: true, dataFolder: "C:\\Example\\Data" }),
    );
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(
      new ApiError("Developer text.", 409, "Conflict", null, "clear-not-finished"),
    );
    renderTrends();
    await screen.findByRole("button", { name: "Try again" });
    // The second answer comes late, so the notice and its focused button leave the screen for a while.
    get.mockImplementation(
      () => new Promise((resolve) => setTimeout(() => resolve(answer({ clearPending: true })), 150)),
    );

    await tryAgain();
    await waitFor(() => expect(screen.queryByRole("button", { name: "Try again" })).toBeNull());

    await waitFor(() => expect(get.mock.calls.length).toBeGreaterThan(1));
    expect(await screen.findByRole("heading", { name: "Delete the files yourself" })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("button", { name: "Try again" })).toHaveFocus());
    noFigures();
  });

  it("tryAgain_NoAnswer_KeepsTheNoticeWithTheReason", async () => {
    const get = respond(answer({ clearPending: true }));
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(
      new ApiError("Cannot reach the Session Insights service", null, "Cannot reach", null, null, true),
    );
    renderTrends();

    await tryAgain();

    expect(await screen.findByText("Cannot reach the Session Insights service")).toBeInTheDocument();
    expect(get).toHaveBeenCalledTimes(1);
  });

  const failWith = (code: string) =>
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(new ApiError("Developer text.", 409, "Conflict", null, code));

  it.each([
    ["clear-failed", { clearPending: false }, "Nothing was cleared, because a file could not be changed."],
    [
      "withdrawal-not-finished",
      { usageHistory: "withdrawn" },
      "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start.",
    ],
  ] as const)("tryAgain_%s_NoticeGone_StillShowsTheReasonWithFocus", async (code, next, reason) => {
    const get = respond(answer({ clearPending: true }));
    failWith(code).mockImplementation(async () => {
      get.mockResolvedValue(answer(next));
      throw new ApiError("Developer text.", 409, "Conflict", null, code);
    });
    renderTrends();

    await tryAgain();

    const alert = (await screen.findByText(reason)).closest('[role="status"]');
    expect(alert).toHaveTextContent("Try again did not finish.");
    expect(alert).toHaveFocus();
    expect(screen.queryByText(/^The Clear is not finished/)).toBeNull();
  });

  it("filterChange_AfterAFailureWithoutNotice_KeepsTheReasonAndTakesNoFocus", async () => {
    const get = respond(answer({ clearPending: true }));
    failWith("clear-failed").mockImplementation(async () => {
      get.mockResolvedValue(answer());
      throw new ApiError("Developer text.", 409, "Conflict", null, "clear-failed");
    });
    const { go } = renderTrends();
    await tryAgain();
    const reason = await screen.findByText("Nothing was cleared, because a file could not be changed.");
    get.mockImplementation(() => new Promise(() => {}));
    screen.getByRole("radio", { name: "Both" }).focus();

    go({ range: "4w" });

    await waitFor(() => expect(document.querySelector('[data-slot="trends-loading"]')).not.toBeNull());
    expect(reason).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: "Both" })).toHaveFocus();
  });

  it("tryAgain_ClearedAfterADecline_PromisesNoNewHistory", async () => {
    const get = respond(answer({ usageHistory: "declined", clearPending: true }));
    vi.spyOn(usageHistoryApi, "clear").mockImplementation(async () => {
      get.mockResolvedValue(answer({ usageHistory: "declined" }));
      return "done";
    });
    renderTrends();

    await tryAgain();

    await screen.findByText("Usage history is off, so no trends are shown.");
    expect(screen.getByText("Your usage history is cleared.")).toBeInTheDocument();
    expect(screen.queryByText(/restart Session Insights/)).toBeNull();
  });

  it("laterUnfinishedClear_AfterASuccess_DropsTheSuccessText", async () => {
    const get = respond(answer({ clearPending: true }));
    vi.spyOn(usageHistoryApi, "clear").mockImplementation(async () => {
      get.mockResolvedValue(answer());
      return "done";
    });
    const { queryClient } = renderTrends();
    await tryAgain();
    await screen.findByText("Your usage history is cleared.");
    await card("Sessions");

    get.mockResolvedValue(answer({ clearPending: true }));
    await act(() => queryClient.invalidateQueries({ queryKey: trendsKey }));

    expect(await screen.findByText(/^The Clear is not finished/)).toBeInTheDocument();
    expect(screen.queryByText("Your usage history is cleared.")).toBeNull();
  });

  it.each([
    [
      "clear-not-finished",
      new ApiError("Developer text.", 409, "Conflict", null, "clear-not-finished"),
      "The Clear still did not finish.",
    ],
    [
      "no answer",
      new ApiError("Cannot reach the Session Insights service", null, "Cannot reach", null, null, true),
      "Cannot reach the Session Insights service",
    ],
  ])("tryAgain_%s_ThenFinishedElsewhere_ShowsNoFailure", async (_, error, reason) => {
    const get = respond(answer({ clearPending: true }));
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(
      makeUsageHistory({ clearPending: true, dataFolder: "C:\\Example\\Data" }),
    );
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(error);
    const { queryClient } = renderTrends();
    await tryAgain();
    await screen.findByText(reason);

    // A restart finished the Clear; the page asks again, for example when its window gets focus.
    get.mockResolvedValue(answer());
    await act(() => queryClient.invalidateQueries({ queryKey: trendsKey }));

    await card("Sessions");
    expect(screen.queryByText(reason)).toBeNull();
    expect(screen.queryByText(/Try again/)).toBeNull();
  });
});
