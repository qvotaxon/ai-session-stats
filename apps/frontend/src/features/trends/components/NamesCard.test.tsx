import { act, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderInRouter } from "@/common/testSetup/renderInRouter";
import { trendsApi, trendsKey, type NamesData, type SourceId } from "../api";
import { namesAnswer } from "../testData";
import { TREND_CARD_INFO } from "../trendInfo";
import { NamesCard } from "./NamesCard";

const BOTH: readonly SourceId[] = ["claude", "copilot"];
const PARAMS = { from: "2026-09-28" };

const respond = (data: NamesData) => vi.spyOn(trendsApi, "names").mockResolvedValue(data);

const renderCard = (shown: readonly SourceId[] = BOTH) =>
  renderInRouter(() => <NamesCard params={PARAMS} shown={shown} />);

const region = async (name: string) => await screen.findByRole("region", { name });

const rows = (table: HTMLElement) =>
  within(table)
    .getAllByRole("row")
    .map((row) => [...row.querySelectorAll("th, td")].map((cell) => cell.textContent));

const noNames = () => {
  expect(screen.queryByRole("table")).toBeNull();
  expect(screen.queryByText(/release-notes|explorer/)).toBeNull();
};

afterEach(() => {
  vi.restoreAllMocks();
});

describe("NamesCard names", () => {
  it("render_NamesOfASource_ShowsThemInTheApiOrderWithTheSessionsOfThatSource", async () => {
    respond(namesAnswer());
    renderCard();

    const claude = await region("Claude");

    expect(rows(within(claude).getByRole("table", { name: "Skills by name, Claude" }))).toEqual([
      ["Name", "Invocations", "Sessions"],
      ["release-notes", "12", "6 of 41 sessions"],
      ["Name not recorded", "18", "9 of 41 sessions"],
    ]);
    const copilot = await region("Copilot");
    expect(rows(within(copilot).getByRole("table", { name: "Subagents by name, Copilot" }))[1]).toEqual([
      "explorer",
      "8",
      "3 of 23 sessions",
    ]);
  });

  it("render_NamesAddUpToLess_SaysTheCoverageAboveTheTable", async () => {
    respond(namesAnswer());
    renderCard();

    const claude = await region("Claude");
    const coverage = within(claude).getByText("Names kept for 30 of 37 skill invocations.");
    const table = within(claude).getByRole("table", { name: "Skills by name, Claude" });

    expect(coverage.compareDocumentPosition(table)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it("render_NoNames_SaysWhichOfTheThreeCasesItIs", async () => {
    respond(namesAnswer());
    renderCard();

    const claude = await region("Claude");
    const copilot = await region("Copilot");

    expect(within(claude).getByText("Names kept for 0 of 5 subagent invocations.")).toBeVisible();
    expect(within(claude).queryByText(/No subagent names/)).toBeNull();
    expect(within(claude).getByText("Not available for Claude.")).toBeVisible();
    expect(within(copilot).getByText("No skill names stored for this period.")).toBeVisible();
    expect(within(copilot).getByText("No plugin names stored for this period.")).toBeVisible();
    expect(within(copilot).queryByText(/Names kept for/)).toBeNull();
  });

  it("render_OneInvocationWithoutName_UsesTheSingular", async () => {
    const data = namesAnswer();
    data.sources[0].kinds[1].invocations = 1;
    respond(data);
    renderCard();

    expect(await screen.findByText("Names kept for 0 of 1 subagent invocation.")).toBeVisible();
  });

  it("render_Table_RightAlignsTheNumberColumnsOnly", async () => {
    respond(namesAnswer());
    renderCard(["claude"]);

    const table = await screen.findByRole("table", { name: "Skills by name, Claude" });

    for (const row of within(table).getAllByRole("row")) {
      const [name, invocations, sessions] = [...row.querySelectorAll("th, td")];
      expect(name).not.toHaveClass("text-right");
      expect(invocations).toHaveClass("text-right");
      expect(sessions).toHaveClass("text-right");
    }
  });

  it("render_Card_HasTheCaveatLineUnderIt", async () => {
    respond(namesAnswer());
    renderCard();

    await region("Claude");

    expect(screen.getByText(TREND_CARD_INFO.names.cardLine)).toBeVisible();
  });

  it("render_ShownSourceMissing_SaysSo", async () => {
    respond(namesAnswer({ sources: [namesAnswer().sources[0]] }));
    renderCard();

    expect(within(await region("Copilot")).getByText("No stored Copilot sessions in this period.")).toBeVisible();
  });

  it("render_OneShownSource_ShowsOnlyThat", async () => {
    respond(namesAnswer());
    renderCard(["copilot"]);

    await region("Copilot");

    expect(screen.queryByRole("region", { name: "Claude" })).toBeNull();
    expect(screen.queryByText("release-notes")).toBeNull();
  });
});

describe("NamesCard consent", () => {
  it.each(["given", "new-text-pending", "new-text-declined"] as const)("render_Names%s_ShowsThem", async (state) => {
    respond(namesAnswer({ usageHistory: state, agentNames: state }));
    renderCard();

    expect(await screen.findByText("release-notes")).toBeVisible();
  });

  it.each(["record-missing", "record-unreadable", "not-asked", "declined", "withdrawn"] as const)(
    "render_Names%s_ShowsNoNameEvenIfTheAnswerHoldsOne",
    async (agentNames) => {
      respond(namesAnswer({ agentNames }));
      renderCard();

      expect(await screen.findByText("Names are not shown, because keeping names is off.")).toBeVisible();
      expect(screen.getByRole("link", { name: "Open Settings" })).toHaveAttribute("href", "/settings#usage-history");
      noNames();
    },
  );

  it.each([
    { usageHistory: "withdrawn" },
    { usageHistory: "record-missing" },
    { clearPending: true },
    { storeUnreadable: true },
  ] as const)("render_HistoryNotVisible_%o_SaysNamesCannotBeShown", async (overrides) => {
    const get = respond(namesAnswer(overrides));
    const { queryClient } = renderCard();
    const reset = vi.spyOn(queryClient, "resetQueries");

    expect(await screen.findByText("Names cannot be shown now.")).toBeVisible();
    noNames();
    expect(get).toHaveBeenCalledTimes(1);

    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(reset).toHaveBeenCalledWith({ queryKey: trendsKey });
  });
});

describe("NamesCard requests and memory", () => {
  const never = () => new Promise<NamesData>(() => {});

  it("render_Loading_ShowsASkeletonInTheCard", async () => {
    vi.spyOn(trendsApi, "names").mockImplementation(never);
    renderCard();

    expect(await screen.findByRole("heading", { level: 2, name: "Usage by name" })).toBeInTheDocument();
    expect(document.querySelector('[data-slot="names-loading"]')).not.toBeNull();
    noNames();
  });

  it("tryAgain_AfterAFailedRequest_AsksAgainAndShowsTheNames", async () => {
    const get = vi.spyOn(trendsApi, "names").mockRejectedValue(new Error("The server did not answer."));
    renderCard();
    await screen.findByText("Names could not load");
    get.mockResolvedValue(namesAnswer());

    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(await screen.findByText("release-notes")).toBeVisible();
  });

  it("errorAfterAGoodAnswer_ShowsNoNames", async () => {
    const get = respond(namesAnswer());
    const { queryClient } = renderCard();
    await region("Claude");
    get.mockRejectedValue(new Error("The server did not answer."));

    await act(() => queryClient.refetchQueries({ queryKey: trendsKey }));

    expect(await screen.findByText("Names could not load")).toBeVisible();
    noNames();
  });

  it("resetQueries_ThenAFailedRequest_ShowsNoEarlierName", async () => {
    const get = respond(namesAnswer());
    const { queryClient } = renderCard();
    await region("Claude");
    get.mockRejectedValue(new Error("The server did not answer."));

    await act(() => queryClient.resetQueries({ queryKey: trendsKey }));

    expect(await screen.findByText("Names could not load")).toBeVisible();
    noNames();
  });

  it("resetQueries_WhileTheNewAnswerLoads_ShowsNoEarlierName", async () => {
    const get = respond(namesAnswer());
    const { queryClient } = renderCard();
    await region("Claude");
    get.mockImplementation(never);

    act(() => void queryClient.resetQueries({ queryKey: trendsKey }));

    await vi.waitFor(noNames);
  });
});
