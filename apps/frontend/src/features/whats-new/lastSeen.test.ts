import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readLastSeen, writeLastSeen } from "./lastSeen";

const KEY = "si-whats-new-seen";

beforeEach(() => window.localStorage.clear());
afterEach(() => vi.restoreAllMocks());

describe("readLastSeen", () => {
  it("is null when nothing is stored", () => {
    expect(readLastSeen()).toBeNull();
  });

  it("returns a stored plain version", () => {
    window.localStorage.setItem(KEY, "1.9.0");
    expect(readLastSeen()).toBe("1.9.0");
  });

  it.each(["", "garbage", "1.9", "v1.9.0", "1.9.0-preview", "1.9.0 ", "1.9.0\n", "01.9.x"])(
    "counts %j as missing",
    (value) => {
      window.localStorage.setItem(KEY, value);
      expect(readLastSeen()).toBeNull();
    },
  );

  it("is unavailable when storage throws on read", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    expect(readLastSeen()).toBe("unavailable");
  });

  it("is unavailable when storage is absent or disabled", () => {
    vi.spyOn(window, "localStorage", "get").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    expect(readLastSeen()).toBe("unavailable");
    vi.spyOn(window, "localStorage", "get").mockReturnValue(undefined as unknown as Storage);
    expect(readLastSeen()).toBe("unavailable");
  });
});

describe("writeLastSeen", () => {
  it("stores a plain version and reports success", () => {
    expect(writeLastSeen("1.9.0")).toBe(true);
    expect(window.localStorage.getItem(KEY)).toBe("1.9.0");
  });

  it.each(["1.9.0-preview", "1.0.0 ", "1.9", "v1.9.0", "", "garbage"])("writes nothing for %j", (version) => {
    expect(writeLastSeen(version)).toBe(false);
    expect(window.localStorage.getItem(KEY)).toBeNull();
  });

  it("returns false when the write throws (quota)", () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("full", "QuotaExceededError");
    });
    expect(writeLastSeen("1.9.0")).toBe(false);
  });

  it("returns false when storage is absent", () => {
    vi.spyOn(window, "localStorage", "get").mockReturnValue(undefined as unknown as Storage);
    expect(writeLastSeen("1.9.0")).toBe(false);
  });

  it("does not overwrite the stored value with an invalid one", () => {
    window.localStorage.setItem(KEY, "1.8.0");
    expect(writeLastSeen("nope")).toBe(false);
    expect(readLastSeen()).toBe("1.8.0");
  });
});
