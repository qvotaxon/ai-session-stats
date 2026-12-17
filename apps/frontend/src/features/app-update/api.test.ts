import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "@/infrastructure/api";
import { APP_UPDATE_ERRORS, appUpdateApi, appUpdateErrorText, appUpdateSchemas } from "./api";

const state = {
  currentVersion: "1.2.3",
  latestVersion: "1.2.4",
  latestTag: "v1.2.4",
  available: true,
  error: "none",
  checkedAt: "2026-12-16T10:05:00+00:00",
  canUpdate: true,
};

describe("the update schemas", () => {
  it("accept the server's state, with nothing known yet", () => {
    expect(appUpdateSchemas.state.parse(state).latestTag).toBe("v1.2.4");
    expect(
      appUpdateSchemas.state.parse({
        ...state,
        latestVersion: null,
        latestTag: null,
        available: false,
        error: "not-checked",
        checkedAt: null,
      }).available,
    ).toBe(false);
  });

  it.each([
    ["a tag that is not a stable release tag", { latestTag: "v1.2.4-preview" }],
    ["a tag without the v", { latestTag: "1.2.4" }],
    ["a latest version that is not X.Y.Z", { latestVersion: "1.2" }],
    ["an error code the server does not use", { error: "boom" }],
    ["available as text", { available: "true" }],
    ["a missing canUpdate", { canUpdate: undefined }],
  ])("refuse %s", (_case, change) => {
    expect(() => appUpdateSchemas.state.parse({ ...state, ...change })).toThrow();
  });

  it("make `fresh` part of a check only", () => {
    expect(() => appUpdateSchemas.check.parse(state)).toThrow();
    expect(appUpdateSchemas.check.parse({ ...state, fresh: false }).fresh).toBe(false);
    expect("fresh" in appUpdateSchemas.state.parse({ ...state, fresh: true })).toBe(false);
  });
});

describe("the update error texts", () => {
  it("have a text for every code except none, and never a path or a response body", () => {
    expect(appUpdateErrorText("none")).toBeNull();
    for (const code of APP_UPDATE_ERRORS.filter((c) => c !== "none")) {
      const text = appUpdateErrorText(code);
      expect(text).toBeTruthy();
      expect(text).not.toMatch(/[A-Za-z]:\\|\{|http/);
    }
  });
});

describe("appUpdateApi", () => {
  beforeEach(() => {
    vi.spyOn(apiClient, "get");
    vi.spyOn(apiClient, "post");
  });
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it("reads the state, checks live and starts through the authenticated routes", async () => {
    vi.mocked(apiClient.get).mockResolvedValue({ data: state });
    vi.mocked(apiClient.post).mockResolvedValue({ data: { ...state, fresh: true } });

    await appUpdateApi.get();
    await appUpdateApi.check();
    await appUpdateApi.start("v1.2.4");

    expect(apiClient.get).toHaveBeenCalledWith("/app/update", { signal: undefined });
    expect(apiClient.post).toHaveBeenNthCalledWith(1, "/app/update/check");
    expect(apiClient.post).toHaveBeenNthCalledWith(2, "/app/update", { tag: "v1.2.4" });
  });

  it("sends nothing for a tag that is not a stable release tag", async () => {
    await expect(appUpdateApi.start("v1.2.4; calc")).rejects.toThrow();
    expect(apiClient.post).not.toHaveBeenCalled();
  });

  it("rejects an answer that does not have the documented shape", async () => {
    vi.mocked(apiClient.get).mockResolvedValue({ data: { ...state, error: "surprise" } });

    await expect(appUpdateApi.get()).rejects.toThrow();
  });

  it("reads /version without a cache, outside /api", async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve({ version: "1.2.4" }) });
    vi.stubGlobal("fetch", fetchMock);

    await expect(appUpdateApi.version()).resolves.toBe("1.2.4");

    expect(fetchMock).toHaveBeenCalledWith("/version", { signal: undefined, cache: "no-store" });
  });

  it("treats a failed /version answer as no answer", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: false, json: () => Promise.resolve({}) }));

    await expect(appUpdateApi.version()).rejects.toThrow("did not answer");
  });
});
