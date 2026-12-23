import type { AxiosAdapter, InternalAxiosRequestConfig } from "axios";
import { afterEach, describe, expect, it } from "vitest";
import { apiClient } from "@/infrastructure/api";
import { usageHistoryApi } from "./api";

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

  it("get_ContractAnswer_KeepsClearPendingAndTheDataFolder", async () => {
    const seen = answerWith({ usageHistory: "given", clearPending: true, dataFolder: "D:\\Example", summary: null });

    await expect(usageHistoryApi.get()).resolves.toEqual({ clearPending: true, dataFolder: "D:\\Example" });

    expect(seen.map(({ method, url }) => [method, url])).toEqual([["get", "/usage-history"]]);
  });

  it("get_WithoutTheDataFolder_IsRefused", async () => {
    answerWith({ clearPending: true });

    await expect(usageHistoryApi.get()).rejects.toThrow();
  });
});
