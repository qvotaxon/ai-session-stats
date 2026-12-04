import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import { afterEach, describe, expect, it } from "vitest";
import { ApiError, apiClient, toApiError } from "@/infrastructure/api";

const STORED = "c3RvcmVkLXRlc3QtdmFsdWUtbm90LXJlYWwtMDEyNDU";

describe("api client", () => {
  afterEach(() => {
    window.sessionStorage.clear();
  });

  it("attaches the stored token as a header", async () => {
    window.sessionStorage.setItem("session-insights-token", STORED);
    let seen: string | undefined;
    await apiClient.get("/ping", {
      adapter: (config) => {
        seen = config.headers.get("X-Session-Insights-Token")?.toString();
        return Promise.resolve({ data: {}, status: 200, statusText: "OK", headers: {}, config });
      },
    });
    expect(seen).toBe(STORED);
  });

  it("omits the header when no token is stored", async () => {
    let seen: unknown = "unset";
    await apiClient.get("/ping", {
      adapter: (config) => {
        seen = config.headers.get("X-Session-Insights-Token");
        return Promise.resolve({ data: {}, status: 200, statusText: "OK", headers: {}, config });
      },
    });
    expect(seen).toBeFalsy();
  });

  it("maps ProblemDetails responses to ApiError", async () => {
    const error = await apiClient
      .get("/ping", {
        adapter: (config) =>
          Promise.reject(
            new AxiosError("Request failed", "ERR_BAD_REQUEST", config as InternalAxiosRequestConfig, null, {
              status: 409,
              statusText: "Conflict",
              headers: {},
              config: { headers: new AxiosHeaders() },
              data: { title: "Conflict", detail: "A run is already active", status: 409 },
            }),
          ),
      })
      .catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 409, title: "Conflict", detail: "A run is already active" });
  });

  it("maps a 401 to a message that points to the Start Menu and the tray icon", async () => {
    const error = await apiClient
      .get("/ping", {
        adapter: (config) =>
          Promise.reject(
            new AxiosError("Request failed", "ERR_BAD_REQUEST", config as InternalAxiosRequestConfig, null, {
              status: 401,
              statusText: "Unauthorized",
              headers: {},
              config: { headers: new AxiosHeaders() },
              data: { title: "Unauthorized", detail: "Missing or invalid API token", status: 401 },
            }),
          ),
      })
      .catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: 401,
      title: "Session Insights needs to be opened from the Start Menu or the tray icon",
      detail: "Open Session Insights from the Start Menu or the tray icon.",
      message: "Open Session Insights from the Start Menu or the tray icon.",
    });
  });

  it("maps network failures to an ApiError without a status", () => {
    const mapped = toApiError(new AxiosError("Network Error", "ERR_NETWORK"));
    expect(mapped.status).toBeNull();
    expect(mapped.title).toMatch(/Cannot reach/);
  });
});
