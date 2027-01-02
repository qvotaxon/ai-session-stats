import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { ApiError } from "@/infrastructure/api";
import { usageHistoryApi, usageHistoryKey } from "../api";
import { makeUsageHistory } from "../testData";
import { useClearRetry } from "../useClearRetry";
import { ClearOutcome, ClearPendingNotice } from "./ClearPendingNotice";

const FOLDER = "C:\\Example\\SessionInsights";

/**
 * Behaves like a real host: after an answer that means nothing is pending any more (docs/api-contract.md: a success,
 * `clear-failed`, and as a rule `withdrawal-not-finished`), the notice is not on screen.
 */
const Host = ({ historyKept = true }: { historyKept?: boolean }) => {
  const retry = useClearRetry();
  const code = retry.error?.code;
  const gone = retry.result !== undefined || code === "clear-failed" || code === "withdrawal-not-finished";
  return (
    <>
      <ClearOutcome retry={retry} notice={gone ? "gone" : "shown"} historyKept={historyKept} />
      {!gone && <ClearPendingNotice retry={retry} />}
    </>
  );
};

const refusal = (code: string | null, status = 409) => new ApiError("Developer text.", status, "Conflict", null, code);

const tryAgain = () => userEvent.click(screen.getByRole("button", { name: "Try again" }));

const steps = () => screen.queryByRole("heading", { name: "Delete the files yourself" });

beforeEach(() => {
  vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory({ clearPending: true, dataFolder: FOLDER }));
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("ClearPendingNotice", () => {
  it("render_NotTried_ShowsTheWarningAtTheButtonAndAsksNoFolder", () => {
    renderWithQuery(<Host />);

    expect(screen.getByRole("button", { name: "Try again" })).toHaveAccessibleDescription(
      "This also clears usage since your last try.",
    );
    expect(steps()).toBeNull();
    expect(usageHistoryApi.get).not.toHaveBeenCalled();
    expect(document.body.textContent).not.toContain(FOLDER);
  });

  it("tryAgain_WhileNoAnswerYet_SendsOneDeleteAndIsBusy", async () => {
    const clear = vi.spyOn(usageHistoryApi, "clear").mockImplementation(() => new Promise(() => {}));
    renderWithQuery(<Host />);

    await tryAgain();
    await tryAgain();

    expect(clear).toHaveBeenCalledTimes(1);
    expect(screen.getByRole("button", { name: "Try again" })).toHaveAttribute("aria-busy", "true");
  });

  it("tryAgain_ClearNotFinished_ShowsTheStepsWithTheFolderAndBothFileNames", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(refusal("clear-not-finished"));
    renderWithQuery(<Host />);

    await tryAgain();

    expect(await screen.findByText(`${FOLDER}\\snapshots`)).toBeInTheDocument();
    expect(screen.getByText("The Clear still did not finish.")).toBeInTheDocument();
    const list = screen.getByRole("list");
    expect(within(list).getAllByRole("listitem")).toHaveLength(5);
    expect(list).toHaveTextContent(
      "Delete only the app's own files: index.json, write-pending.json, replace-pending.json and files named by year and month, such as 2026-01.jsonl.",
    );
    expect(list).toHaveTextContent("In the names folder inside it, delete only the files named by year and month.");
    expect(list).toHaveTextContent(
      "Also delete any of these that ends in .tmp, and salt.json.tmp and cleared.json.tmp.",
    );
    expect(list).toHaveTextContent("Keep cleared.json and salt.json, and keep the folder itself.");
    expect(list).toHaveTextContent(
      "Leave every other file and folder alone, also a file you made or put there yourself under one of these names.",
    );
    expect(list).toHaveTextContent("Leave the files outside this folder alone, and empty the Recycle Bin.");
    expect(document.body).not.toHaveTextContent(/delete everything/i);
    expect(screen.getByText(/Copies made by a sync or backup program are not removed\./)).toBeInTheDocument();
  });

  it("tryAgain_ClearNotFinishedWithoutAFolderAnswer_NamesTheSnapshotsFolderInWords", async () => {
    vi.spyOn(usageHistoryApi, "get").mockRejectedValue(refusal(null, 500));
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(refusal("clear-not-finished"));
    renderWithQuery(<Host />);

    await tryAgain();

    await waitFor(() => expect(usageHistoryApi.get).toHaveBeenCalled());
    expect(screen.getByRole("list")).toHaveTextContent(
      "Open the snapshots folder in the data folder of Session Insights.",
    );
  });

  it.each([
    [
      "withdrawal-not-finished",
      refusal("withdrawal-not-finished"),
      "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start.",
    ],
    ["clear-failed", refusal("clear-failed"), "Nothing was cleared, because a file could not be changed."],
    ["500", refusal(null, 500), "Session Insights reported an error."],
    [
      "no answer",
      new ApiError("Cannot reach the Session Insights service", null, "Cannot reach", null, null, true),
      "Cannot reach the Session Insights service",
    ],
  ])("tryAgain_%s_ShowsTheReasonAndNoSteps", async (_, error, reason) => {
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(error);
    renderWithQuery(<Host />);

    await tryAgain();

    expect(await screen.findByText(reason)).toBeInTheDocument();
    expect(steps()).toBeNull();
    expect(usageHistoryApi.get).not.toHaveBeenCalled();
  });

  it("tryAgain_OtherAnswerAfterTheSteps_ClosesThem", async () => {
    vi.spyOn(usageHistoryApi, "clear")
      .mockRejectedValueOnce(refusal("clear-not-finished"))
      .mockRejectedValueOnce(refusal(null, 500));
    renderWithQuery(<Host />);
    await tryAgain();
    await screen.findByRole("heading", { name: "Delete the files yourself" });

    await tryAgain();

    await screen.findByText("Session Insights reported an error.");
    expect(steps()).toBeNull();
  });

  it.each(["done", "done-without-access-rule"] as const)("tryAgain_%s_SaysTheHistoryIsCleared", async (result) => {
    vi.spyOn(usageHistoryApi, "clear").mockResolvedValue(result);
    renderWithQuery(<Host />);

    await tryAgain();

    const alert = (await screen.findByText("Your usage history is cleared.")).closest('[role="status"]');
    expect(alert).toHaveTextContent("If no new history appears, restart Session Insights.");
    expect(alert).toHaveFocus();
  });

  it("tryAgain_NothingToClear_ClaimsNothingWasCleared", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockResolvedValue("nothing-to-clear");
    renderWithQuery(<Host />);

    await tryAgain();

    const alert = (await screen.findByText("There was nothing to clear.")).closest('[role="status"]');
    expect(alert).toHaveFocus();
    expect(screen.queryByText("Your usage history is cleared.")).toBeNull();
  });

  it("tryAgain_AnswerThatIsNotTheContract_ShowsNoTechnicalText", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(new Error('[ { "code": "invalid_value" } ]'));
    renderWithQuery(<Host />);

    await tryAgain();

    expect(await screen.findByText("Session Insights reported an error.")).toBeInTheDocument();
    expect(document.body.textContent).not.toContain("invalid_value");
  });

  it("tryAgain_ClearedWhileNoHistoryIsKept_PromisesNoNewHistory", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockResolvedValue("done");
    renderWithQuery(<Host historyKept={false} />);

    await tryAgain();

    await screen.findByText("Your usage history is cleared.");
    expect(screen.queryByText(/restart Session Insights/)).toBeNull();
  });

  it("tryAgain_ClearNotFinishedTwice_AsksTheFolderAgain", async () => {
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(refusal("clear-not-finished"));
    renderWithQuery(<Host />);
    await tryAgain();
    await screen.findByText(`${FOLDER}\\snapshots`);

    await tryAgain();

    await waitFor(() => expect(usageHistoryApi.get).toHaveBeenCalledTimes(2));
  });

  it("steps_Closed_KeepNoFolderInTheCache", async () => {
    vi.spyOn(usageHistoryApi, "clear")
      .mockRejectedValueOnce(refusal("clear-not-finished"))
      .mockRejectedValueOnce(refusal(null, 500));
    // The client's own default keeps an unused answer for five minutes.
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <Host />
      </QueryClientProvider>,
    );
    await tryAgain();
    await screen.findByText(`${FOLDER}\\snapshots`);

    await tryAgain();
    await screen.findByText("Session Insights reported an error.");

    await waitFor(() => expect(client.getQueryCache().find({ queryKey: usageHistoryKey })).toBeUndefined());
  });
});
