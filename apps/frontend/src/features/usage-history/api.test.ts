import type { AxiosAdapter, InternalAxiosRequestConfig } from "axios";
import { afterEach, describe, expect, it } from "vitest";
import { apiClient } from "@/infrastructure/api";
import { usageHistoryApi, type ConsentAnswer } from "./api";
import { makeConsentView, makeUsageHistory } from "./testData";

const original = apiClient.defaults.adapter;

afterEach(() => {
  apiClient.defaults.adapter = original;
});

const answerWith = (data: unknown) => {
  const seen: InternalAxiosRequestConfig[] = [];
  apiClient.defaults.adapter = ((config) => {
    seen.push(config);
    return Promise.resolve({ data, status: 200, statusText: "OK", headers: {}, config });
  }) satisfies AxiosAdapter;
  return seen;
};

describe("usageHistoryApi", () => {
  it.each(["done", "done-without-access-rule", "nothing-to-clear"])(
    "clear_%s_SendsOneDeleteOnTheRoute",
    async (result) => {
      const seen = answerWith({ result });

      await expect(usageHistoryApi.clear()).resolves.toBe(result);

      expect(seen.map(({ method, url }) => [method, url])).toEqual([["delete", "/usage-history"]]);
    },
  );

  it("clear_UnknownResult_IsRefused", async () => {
    answerWith({ result: "half" });

    await expect(usageHistoryApi.clear()).rejects.toThrow();
  });

  it("get_ContractAnswer_KeepsEveryContractFieldAndDropsTheRest", async () => {
    const answer = makeUsageHistory({ clearPending: true, summary: null, asideConsentFiles: null });
    const seen = answerWith({ ...answer, somethingNew: 1 });

    await expect(usageHistoryApi.get()).resolves.toEqual(answer);

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["get", "/usage-history"]]);
  });

  it("get_WithoutHeldSessions_IsAccepted", async () => {
    const answer = makeUsageHistory();
    delete answer.heldSessions;
    answerWith(answer);

    await expect(usageHistoryApi.get()).resolves.toEqual(answer);
  });

  it.each(Object.keys(makeUsageHistory()).filter((field) => field !== "heldSessions"))(
    "get_Without_%s_IsRefused",
    async (field) => {
      answerWith({ ...makeUsageHistory(), [field]: undefined });

      await expect(usageHistoryApi.get()).rejects.toThrow();
    },
  );

  it("get_WithoutTheDataFolder_IsRefused", async () => {
    answerWith({ clearPending: true });

    await expect(usageHistoryApi.get()).rejects.toThrow();
  });
});

describe("usageHistoryApi consent", () => {
  it("consent_ContractAnswer_IsKeptAsSent", async () => {
    const view = makeConsentView({
      ownSessions: {
        flagRaised: true,
        confirmable: true,
        paused: true,
        raised: [{ source: "claude", kind: "other-owner", reason: "Another user owns the folder." }],
        block: { heading: "h", warning: "w", confirmation: "c", consequence: "q", record: "r" },
        banner: { title: "t", context: "x" },
        notices: [{ id: "paused", text: "p" }],
      },
    });
    const seen = answerWith(view);

    await expect(usageHistoryApi.consent()).resolves.toEqual(view);

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["get", "/usage-history/consent"]]);
  });

  it.each([{}, { ...makeConsentView(), ownSessions: undefined }])(
    "consent_UnreadableAnswer_IsRefused",
    async (data) => {
      answerWith(data);

      await expect(usageHistoryApi.consent()).rejects.toThrow();
    },
  );

  it("answerConsent_Give_SendsTheBodyOfTheContract", async () => {
    const seen = answerWith({ deleted: null });
    const body: ConsentAnswer = {
      kind: "usage-history",
      action: "give",
      textVersion: 1,
      textRevision: 1,
      textVariant: "default-folder",
      textForm: "normal",
      surface: "prompt",
      ownSessions: [{ source: "claude", kind: "other-owner" }],
    };

    await expect(usageHistoryApi.answerConsent(body)).resolves.toEqual({ deleted: null });

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["put", "/usage-history/consent"]]);
    expect(JSON.parse(seen[0].data as string)).toEqual(body);
  });

  it.each([
    { months: 3, rows: 1200, bytes: 345_678, nameRows: 40 },
    { months: null, rows: null, bytes: null, nameRows: null },
  ])("answerConsent_Withdraw_KeepsTheCounts", async (deleted) => {
    const seen = answerWith({ deleted });

    await expect(
      usageHistoryApi.answerConsent({ kind: "agent-names", action: "withdraw", surface: "settings" }),
    ).resolves.toEqual({ deleted });

    expect(JSON.parse(seen[0].data as string)).toEqual({
      kind: "agent-names",
      action: "withdraw",
      surface: "settings",
    });
  });

  it("exportCopy_AsksForABlobAndWaitsLongerThanOtherCalls", async () => {
    const seen = answerWith(new Blob(["{}"]));

    await expect(usageHistoryApi.exportCopy()).resolves.toBeInstanceOf(Blob);

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["get", "/usage-history/export"]]);
    expect(seen[0].responseType).toBe("blob");
    expect(seen[0].timeout).toBeGreaterThan(apiClient.defaults.timeout ?? 0);
  });

  it("startNewProjectKey_PostsAndReadsTheResult", async () => {
    const seen = answerWith({ result: "created" });

    await expect(usageHistoryApi.startNewProjectKey()).resolves.toBeUndefined();

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["post", "/usage-history/project-key"]]);
  });
});
