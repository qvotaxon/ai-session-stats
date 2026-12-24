import { screen, waitFor } from "@testing-library/react";
import { AxiosError, type InternalAxiosRequestConfig } from "axios";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { apiClient } from "@/infrastructure/api";

// A notification click opens one of these pages (ADR-0022). Opening a page must only read, and must stay on this machine.
interface Call {
  method: string;
  url: string;
}

// The first load of a lazy page in a full parallel run can take longer than the 5 s default.
const SLOW_LOAD_MS = 20_000;

const originalAdapter = apiClient.defaults.adapter;
let calls: Call[];

const notFound = (config: InternalAxiosRequestConfig) =>
  new AxiosError("not found", "ERR_BAD_REQUEST", config, null, {
    status: 404,
    statusText: "Not Found",
    headers: {},
    config,
    data: null,
  });

describe("loading a page that a notification opens", () => {
  beforeEach(() => {
    calls = [];
    apiClient.defaults.adapter = (config) => {
      calls.push({ method: (config.method ?? "get").toUpperCase(), url: `${config.baseURL ?? ""}${config.url ?? ""}` });
      if (config.url?.startsWith("/sessions/")) return Promise.reject(notFound(config));
      return Promise.resolve({ data: {}, status: 200, statusText: "OK", headers: {}, config });
    };
  });

  afterEach(() => {
    apiClient.defaults.adapter = originalAdapter;
    vi.restoreAllMocks();
  });

  it.each([
    ["/sessions", "Sessions", true],
    ["/trends", "Trends", true],
    ["/settings", "Settings", true],
    // The changelog is bundled with the build and reads nothing from the API.
    ["/changelog", "Changelog", false],
    ["/sessions/00000000-0000-0000-0000-000000000000", "Session not found", true],
  ])(
    "%s makes only GET calls, all to this machine",
    async (path, heading, readsTheApi) => {
      const fetchSpy = vi.spyOn(globalThis, "fetch");
      renderApp(path);

      expect(await screen.findByRole("heading", { name: heading }, { timeout: SLOW_LOAD_MS })).toBeInTheDocument();
      if (readsTheApi) await waitFor(() => expect(calls.length).toBeGreaterThan(0));

      expect(calls.filter((call) => call.method !== "GET")).toEqual([]);
      for (const call of calls) {
        expect(call.url).toMatch(/^\/api\/v1\//);
        expect(call.url).not.toMatch(/^[a-z][a-z0-9+.-]*:/i);
        expect(call.url).not.toMatch(/^\/\//);
      }
      expect(fetchSpy).not.toHaveBeenCalled();
    },
    SLOW_LOAD_MS + 5_000,
  );
});
