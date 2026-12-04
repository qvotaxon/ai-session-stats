import { afterEach, describe, expect, it, vi } from "vitest";
import { captureTokenFromFragment, readStoredToken, TOKEN_STORAGE_KEY } from "./apiToken";

const VALID = "Zm9vYmFyLXRlc3QtdG9rZW4tbm90LXJlYWwtMDEyMzQ";
const OTHER = "b3RoZXItdGVzdC12YWx1ZS1ub3QtcmVhbC0wMTI3NDU";

describe("token capture from the URL fragment", () => {
  afterEach(() => {
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/");
  });

  it("uses made-up test values of the expected length", () => {
    expect(VALID).toHaveLength(43);
    expect(OTHER).toHaveLength(43);
  });

  it("stores the token and strips the fragment, keeping path and query", () => {
    window.history.replaceState(null, "", `/sessions?x=1#token=${VALID}`);
    captureTokenFromFragment();
    expect(readStoredToken()).toBe(VALID);
    expect(window.sessionStorage.getItem(TOKEN_STORAGE_KEY)).toBe(VALID);
    expect(window.location.hash).toBe("");
    expect(window.location.pathname).toBe("/sessions");
    expect(window.location.search).toBe("?x=1");
  });

  it("keeps the /changelog path", () => {
    window.history.replaceState(null, "", `/changelog#token=${VALID}`);
    captureTokenFromFragment();
    expect(window.location.pathname).toBe("/changelog");
    expect(window.location.hash).toBe("");
    expect(readStoredToken()).toBe(VALID);
  });

  it("replaces a stored token with the one from the fragment", () => {
    window.sessionStorage.setItem(TOKEN_STORAGE_KEY, OTHER);
    window.history.replaceState(null, "", `/#token=${VALID}`);
    captureTokenFromFragment();
    expect(readStoredToken()).toBe(VALID);
  });

  it("strips but does not store an invalid token", () => {
    window.history.replaceState(null, "", "/#token=short");
    captureTokenFromFragment();
    expect(readStoredToken()).toBeNull();
    expect(window.location.hash).toBe("");
  });

  it("rejects a token with characters outside the allowed set", () => {
    window.history.replaceState(null, "", `/#token=${VALID.slice(0, 42)}.`);
    captureTokenFromFragment();
    expect(readStoredToken()).toBeNull();
  });

  it("leaves a fragment without a token key alone", () => {
    window.history.replaceState(null, "", "/#section");
    captureTokenFromFragment();
    expect(window.location.hash).toBe("#section");
  });

  it("returns null when nothing is stored", () => {
    expect(readStoredToken()).toBeNull();
  });
});

describe("in-memory fallback when sessionStorage throws", () => {
  afterEach(() => {
    vi.restoreAllMocks();
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/");
  });

  // The module keeps the fallback in a module-level variable, so each test loads a fresh copy.
  const loadFresh = async () => {
    vi.resetModules();
    return import("./apiToken");
  };

  it("keeps the token in memory and still strips the fragment", async () => {
    const { captureTokenFromFragment: capture, readStoredToken: read } = await loadFresh();
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    window.history.replaceState(null, "", `/#token=${VALID}`);
    capture();
    expect(window.location.hash).toBe("");
    expect(read()).toBe(VALID);
  });

  it("reads the in-memory token when only writing storage throws", async () => {
    const { captureTokenFromFragment: capture, readStoredToken: read } = await loadFresh();
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("quota", "QuotaExceededError");
    });
    window.history.replaceState(null, "", `/#token=${VALID}`);
    capture();
    expect(window.sessionStorage.getItem(TOKEN_STORAGE_KEY)).toBeNull();
    expect(read()).toBe(VALID);
  });

  it("drops the in-memory copy once storage accepts a token again", async () => {
    const { captureTokenFromFragment: capture, readStoredToken: read } = await loadFresh();
    const failing = vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    window.history.replaceState(null, "", `/#token=${OTHER}`);
    capture();
    expect(read()).toBe(OTHER);

    failing.mockRestore();
    window.history.replaceState(null, "", `/#token=${VALID}`);
    capture();
    window.sessionStorage.clear();
    expect(read()).toBeNull();
  });
});
