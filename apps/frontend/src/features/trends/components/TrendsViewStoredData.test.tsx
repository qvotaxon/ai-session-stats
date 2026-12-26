import { screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderInRouter } from "@/common/testSetup/renderInRouter";
import { usageHistoryApi } from "@/features/usage-history/api";
import { makeConsentView } from "@/features/usage-history/testData";
import { trendsApi } from "../api";
import { DEFAULT_TRENDS_SEARCH } from "../searchParams";
import { answer } from "../testData";
import { TrendsView } from "./TrendsView";

const OFF = "Usage history is off, so no trends are shown.";
const STILL_STORED = /Usage history is still stored\. Settings has the choices\./;

const serve = (notices: { id: string; text: string }[]) => {
  const base = makeConsentView();
  vi.spyOn(trendsApi, "get").mockResolvedValue(answer({ usageHistory: "declined" }));
  return vi
    .spyOn(usageHistoryApi, "consent")
    .mockResolvedValue({ ...base, ownSessions: { ...base.ownSessions, notices } });
};

const renderTrends = () =>
  renderInRouter(() => <TrendsView search={DEFAULT_TRENDS_SEARCH} onSearchChange={() => {}} />);

afterEach(() => vi.restoreAllMocks());

describe("TrendsView off with stored data", () => {
  it("render_StoredWithoutAPermissionOnRecord_SaysThatItIsStillStored", async () => {
    serve([{ id: "record-lost", text: "A made-up notice." }]);
    renderTrends();

    expect(await screen.findByText(STILL_STORED)).toBeInTheDocument();
    expect(screen.getByText(OFF)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Open Settings" })).toBeInTheDocument();
  });

  it.each([
    ["nothing is stored", []],
    ["only names are stored", [{ id: "names-record-lost", text: "A made-up notice." }]],
  ])("render_%s_DoesNotSayThatUsageHistoryIsStored", async (_name, notices) => {
    const consent = serve(notices);
    renderTrends();

    await screen.findByText(OFF);
    await waitFor(() => expect(consent).toHaveBeenCalled());
    await expect(screen.findByText(STILL_STORED, {}, { timeout: 100 })).rejects.toThrow();
  });
});
