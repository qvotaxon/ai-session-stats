import { AxiosError, AxiosHeaders, type AxiosResponse } from "axios";
import { describe, expect, it } from "vitest";
import { isUnreachable, toApiError } from "./apiError";

const answered = (status: number): AxiosError => {
  const response = {
    status,
    data: {},
    statusText: "",
    headers: {},
    config: { headers: new AxiosHeaders() },
  } as AxiosResponse;
  return new AxiosError("failed", "ERR_BAD_RESPONSE", undefined, undefined, response);
};

describe("isUnreachable", () => {
  it("is true only for a request that got no answer at all", () => {
    expect(isUnreachable(toApiError(new AxiosError("Network Error", "ERR_NETWORK")))).toBe(true);
  });

  it.each([401, 403, 409, 500, 503])("is false for an error answered by a live server (%i)", (status) => {
    expect(isUnreachable(toApiError(answered(status)))).toBe(false);
  });

  it("is false for anything that is not an API error", () => {
    expect(isUnreachable(new Error("Cannot reach the Session Insights service"))).toBe(false);
    expect(isUnreachable(toApiError(new Error("boom")))).toBe(false);
  });
});

describe("savedCopyMayRemain", () => {
  const failedRun = (data: object) =>
    toApiError(
      new AxiosError("failed", "ERR_BAD_RESPONSE", undefined, undefined, {
        status: 422,
        data,
        statusText: "",
        headers: {},
        config: { headers: new AxiosHeaders() },
      }),
    );

  it("is taken from the problem answer", () => {
    expect(failedRun({ savedCopyMayRemain: true }).savedCopyMayRemain).toBe(true);
  });

  it("is false when the problem answer does not say so", () => {
    expect(failedRun({}).savedCopyMayRemain).toBe(false);
  });
});
