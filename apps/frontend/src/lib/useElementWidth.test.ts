import { renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useElementWidth } from "./useElementWidth";

const observers: Array<{ callback: () => void; disconnect: ReturnType<typeof vi.fn> }> = [];

describe("useElementWidth", () => {
  beforeEach(() => {
    observers.length = 0;
    vi.stubGlobal(
      "ResizeObserver",
      class {
        callback: () => void;
        disconnect = vi.fn();
        constructor(callback: () => void) {
          this.callback = callback;
          observers.push(this);
        }
        observe() {}
        unobserve() {}
      },
    );
  });
  afterEach(() => vi.unstubAllGlobals());

  const elementOf = (width: number) => {
    const element = document.createElement("div");
    Object.defineProperty(element, "clientWidth", { configurable: true, writable: true, value: width });
    return element;
  };

  it("starts at the fallback, then follows the measured width", () => {
    const element = elementOf(1016);
    const { result, rerender } = renderHook(() => useElementWidth({ current: element }, 2000));
    expect(result.current).toBe(2000);

    observers[0]?.callback();
    rerender();
    expect(result.current).toBe(1016);

    Object.defineProperty(element, "clientWidth", { configurable: true, value: 1176 });
    observers[0]?.callback();
    rerender();
    expect(result.current).toBe(1176);
  });

  it("keeps the fallback for an element without layout", () => {
    const { result, rerender } = renderHook(() => useElementWidth({ current: elementOf(0) }, 2000));
    observers[0]?.callback();
    rerender();
    expect(result.current).toBe(2000);
  });

  it("stops observing on unmount", () => {
    const { unmount } = renderHook(() => useElementWidth({ current: elementOf(500) }, 2000));
    unmount();
    expect(observers[0]?.disconnect).toHaveBeenCalled();
  });
});
