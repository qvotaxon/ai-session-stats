import { afterEach, expect, it, vi } from "vitest";
import { apiClient } from "@/infrastructure/api";
import { evolveApi } from "./evolveApi";

const answer = { sessionsScanned: 1, requestsAnalyzed: 2, sampled: false, opportunities: [] };
const analyze = () => evolveApi.analyze({ projectId: "project", cli: "copilot", consent: true });

afterEach(() => vi.restoreAllMocks());

it.each([true, false])("keeps that the saved copy may remain: %s", async (savedCopyMayRemain) => {
  vi.spyOn(apiClient, "post").mockResolvedValue({ data: { ...answer, savedCopyMayRemain } });

  expect((await analyze()).savedCopyMayRemain).toBe(savedCopyMayRemain);
});

it("accepts an answer that says nothing about a saved copy", async () => {
  vi.spyOn(apiClient, "post").mockResolvedValue({ data: answer });

  expect((await analyze()).savedCopyMayRemain).toBeUndefined();
});
