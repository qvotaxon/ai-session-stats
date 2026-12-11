import { act, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SessionsToolbar } from "./SessionsToolbar";

describe("SessionsToolbar search box", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  const setup = (initial = "") => {
    const onSearchChange = vi.fn();
    const ui = (search: string) => (
      <SessionsToolbar
        search={search}
        source="all"
        pageSize={25}
        onSearchChange={onSearchChange}
        onSourceChange={vi.fn()}
        onPageSizeChange={vi.fn()}
      />
    );
    const view = render(ui(initial));
    return {
      onSearchChange,
      box: screen.getByRole("searchbox", { name: "Search sessions" }),
      type: (value: string) =>
        fireEvent.change(screen.getByRole("searchbox", { name: "Search sessions" }), { target: { value } }),
      urlBecomes: (search: string) => view.rerender(ui(search)),
      debounce: () => act(() => vi.advanceTimersByTimeAsync(300)),
    };
  };

  it("keeps what is typed when the echo of an earlier send arrives late", async () => {
    const { box, type, urlBecomes, debounce, onSearchChange } = setup();

    type("ab");
    await debounce();
    type("abc");
    await debounce();
    expect(onSearchChange).toHaveBeenLastCalledWith("abc");

    urlBecomes("ab");
    expect(box).toHaveValue("abc");
    urlBecomes("abc");
    expect(box).toHaveValue("abc");
  });

  it("does not send what the URL already holds, so Back then Forward still shows it", async () => {
    const { box, type, urlBecomes, debounce, onSearchChange } = setup("zeta");

    type("zet");
    type("zeta");
    await debounce();
    expect(box).toHaveValue("zeta");
    expect(onSearchChange).not.toHaveBeenCalled();

    urlBecomes("");
    expect(box).toHaveValue("");
    urlBecomes("zeta");
    expect(box).toHaveValue("zeta");
  });

  it("replaces a pending edit by a change from outside and cancels its debounce", async () => {
    const { box, type, urlBecomes, debounce, onSearchChange } = setup();

    type("x");
    urlBecomes("other");

    expect(box).toHaveValue("other");
    await debounce();
    expect(onSearchChange).not.toHaveBeenCalled();
    expect(box).toHaveValue("other");
  });

  it("shows a change from outside after IME composition ends, not during it", () => {
    const { box, urlBecomes } = setup();

    fireEvent.compositionStart(box);
    urlBecomes("ext");
    expect(box).toHaveValue("");

    fireEvent.compositionEnd(box);
    expect(box).toHaveValue("ext");
  });

  it("cancels a pending edit when the URL changes during IME composition, and sends nothing after it ends", async () => {
    const { box, type, urlBecomes, debounce, onSearchChange } = setup();

    type("x");
    fireEvent.compositionStart(box);
    urlBecomes("other");
    await debounce();
    expect(onSearchChange).not.toHaveBeenCalled();

    fireEvent.compositionEnd(box);
    expect(box).toHaveValue("other");
    await debounce();
    expect(onSearchChange).not.toHaveBeenCalled();
  });

  it("drops text composed after a change from outside, and sends nothing", async () => {
    const { box, type, urlBecomes, debounce, onSearchChange } = setup();

    fireEvent.compositionStart(box);
    urlBecomes("other");
    type("ka");
    fireEvent.compositionEnd(box);

    expect(box).toHaveValue("other");
    await debounce();
    expect(onSearchChange).not.toHaveBeenCalled();
  });
});
