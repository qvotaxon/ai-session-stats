import { screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderInRouter } from "@/common/testSetup/renderInRouter";
import { trendsApi } from "../api";
import { DEFAULT_TRENDS_SEARCH } from "../searchParams";
import { TrendsView } from "./TrendsView";

afterEach(() => {
  vi.restoreAllMocks();
});

describe("TrendsView header", () => {
  // The data folder can be on a network share, so the header names no place for the history (#684).
  it("render_Always_DescribesThePageWithoutSayingWhereTheHistoryIsKept", async () => {
    vi.spyOn(trendsApi, "get").mockImplementation(() => new Promise(() => {}));
    renderInRouter(() => <TrendsView search={DEFAULT_TRENDS_SEARCH} onSearchChange={() => {}} />);

    const title = await screen.findByRole("heading", { level: 1, name: "Trends" });

    expect(title.parentElement).toHaveTextContent(/^TrendsWeekly figures from your stored usage history\.$/);
  });
});
