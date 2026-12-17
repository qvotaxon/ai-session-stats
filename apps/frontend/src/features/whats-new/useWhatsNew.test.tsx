import { QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient } from "@/common/testSetup/renderHelpers";
import { UpdateRestartContext } from "@/common/updateRestart/updateRestartContext";
import { appUpdateApi } from "@/features/app-update/api";
import { loadChangelog } from "./loadChangelog";
import { parseReleases, summarise } from "./parseChangelog";
import { useWhatsNew } from "./useWhatsNew";

vi.mock("./loadChangelog", () => ({ loadChangelog: vi.fn() }));

const KEY = "si-whats-new-seen";
const head = (v: string) => `## [${v}](https://example.test/compare) (2026-01-01)`;
const CHANGELOG = [
  "# Changelog",
  head("1.9.0"),
  "### Features",
  "* **ui:** a new thing ([#1](https://example.test/1))",
  head("1.8.4"),
  "### Dependencies",
  "* bump x ([#2](https://example.test/2))",
  head("1.8.3"),
  "No user-facing changes.",
  head("1.8.2"),
  "### Bug Fixes",
  "* an older fix ([#3](https://example.test/3))",
].join("\n");
const QUIET = [head("1.9.0"), "No user-facing changes.", head("1.8.2"), "### Features", "* old"].join("\n");

const useChangelog = (markdown: string) =>
  vi.mocked(loadChangelog).mockImplementation(async () => ({ releases: parseReleases(markdown), summarise }));

let waiting = false;
let client = createTestQueryClient();
const wrapper = ({ children }: { children: ReactNode }) => (
  <QueryClientProvider client={client}>
    <UpdateRestartContext.Provider value={{ waiting, setWaiting: () => undefined }}>
      {children}
    </UpdateRestartContext.Provider>
  </QueryClientProvider>
);

const installed = (version: string) => vi.spyOn(appUpdateApi, "version").mockResolvedValue(version);
const stored = () => window.localStorage.getItem(KEY);

/** Renders and waits until the one decision of this page load has settled. */
const settle = async (pathname = "/") => {
  const view = renderHook(({ path }) => useWhatsNew(path), { wrapper, initialProps: { path: pathname } });
  await waitFor(() => expect(appUpdateApi.version).toHaveBeenCalled());
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 20));
  });
  return view;
};

beforeEach(() => {
  window.localStorage.clear();
  waiting = false;
  client = createTestQueryClient();
  vi.mocked(loadChangelog).mockReset();
  useChangelog(CHANGELOG);
});
afterEach(() => vi.restoreAllMocks());

describe("useWhatsNew", () => {
  it("on a fresh install writes the installed version and shows nothing", async () => {
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.9.0");
  });

  it("does nothing, and does not load the changelog, when the version was already shown", async () => {
    window.localStorage.setItem(KEY, "1.9.0");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(loadChangelog).not.toHaveBeenCalled();
    expect(stored()).toBe("1.9.0");
  });

  it("offers a summary for a new version and writes only when it is shown", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary?.kind).toBe("summary");
    expect(result.current.summary?.heading).toBe("New in this version");
    expect(result.current.summary?.listed.features).toEqual(["A new thing"]);
    expect(stored()).toBe("1.8.4");
    expect(result.current.markShown()).toBe(true);
    expect(stored()).toBe("1.9.0");
  });

  it("combines skipped versions", async () => {
    window.localStorage.setItem(KEY, "1.8.2");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary?.heading).toBe("New since v1.8.2");
    expect(result.current.summary?.counts.deps).toBe(1);
  });

  // Changed from "shows the current release when the stored version is not in the changelog": that encoded the wrong
  // behaviour. A stored version missing from the bundled changelog is newer than this build (a downgrade): the owner's
  // default is to show nothing and store the installed version.
  it("on a downgrade (stored version not in the changelog) shows nothing and stores the installed version", async () => {
    window.localStorage.setItem(KEY, "2.0.0");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.9.0");
  });

  it("writes and shows nothing when the new release has nothing to tell", async () => {
    useChangelog(QUIET);
    window.localStorage.setItem(KEY, "1.8.2");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.9.0");
  });

  it("neither shows nor writes for a preview version", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0-preview");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(loadChangelog).not.toHaveBeenCalled();
    expect(stored()).toBe("1.8.4");
  });

  it.each(["1.0.0", "1.8.4", "9.9.9"])(
    "neither shows nor writes when %s is not the newest changelog entry",
    async (version) => {
      window.localStorage.setItem(KEY, "1.8.2");
      installed(version);
      const { result } = await settle();
      expect(result.current.summary).toBeNull();
      expect(stored()).toBe("1.8.2");
    },
  );

  it("neither shows nor writes on a fresh install when the version is not the newest entry", async () => {
    installed("1.0.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBeNull();
  });

  it("neither shows nor writes when /version fails", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    vi.spyOn(appUpdateApi, "version").mockRejectedValue(new Error("down"));
    const view = renderHook(() => useWhatsNew("/"), { wrapper });
    await waitFor(() => expect(appUpdateApi.version).toHaveBeenCalled());
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
    expect(view.result.current.summary).toBeNull();
    expect(loadChangelog).not.toHaveBeenCalled();
    expect(stored()).toBe("1.8.4");
  });

  it("neither shows, writes nor throws when loading the changelog is rejected", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    vi.mocked(loadChangelog).mockRejectedValue(new Error("chunk failed"));
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.8.4");
  });

  it.each(["1.9.0", "2.0.0"])(
    "refuses to show, and writes nothing, when another tab recorded %s while the changelog loaded",
    async (recorded) => {
      window.localStorage.setItem(KEY, "1.8.4");
      installed("1.9.0");
      let release: () => void = () => undefined;
      const gate = new Promise<void>((resolve) => (release = resolve));
      vi.mocked(loadChangelog).mockImplementation(async () => {
        await gate;
        return { releases: parseReleases(CHANGELOG), summarise };
      });
      const view = renderHook(() => useWhatsNew("/"), { wrapper });
      await waitFor(() => expect(loadChangelog).toHaveBeenCalled());
      // The other tab opens its dialog and records the version, before this tab has a summary and a listener.
      window.localStorage.setItem(KEY, recorded);
      const setItem = vi.spyOn(Storage.prototype, "setItem");
      await act(async () => {
        release();
        await new Promise((resolve) => setTimeout(resolve, 20));
      });
      expect(view.result.current.markShown()).toBe(false);
      expect(setItem).not.toHaveBeenCalled();
      expect(stored()).toBe(recorded);
    },
  );

  it("neither shows, writes nor throws when the parser throws", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    vi.mocked(loadChangelog).mockImplementation(async () => ({
      releases: parseReleases(CHANGELOG),
      summarise: () => {
        throw new Error("bad summary");
      },
    }));
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.8.4");
  });

  it("stays closed when storage cannot be read", async () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    installed("1.9.0");
    const { result } = await settle();
    expect(result.current.summary).toBeNull();
    expect(loadChangelog).not.toHaveBeenCalled();
  });

  it("reports a failed write so the dialog stays closed", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle();
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("full", "QuotaExceededError");
    });
    expect(result.current.markShown()).toBe(false);
  });

  it("decides nothing while the update restart is in progress, then decides", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    waiting = true;
    const spy = installed("1.9.0");
    const view = renderHook(() => useWhatsNew("/"), { wrapper });
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 30));
    });
    expect(spy).not.toHaveBeenCalled();
    expect(loadChangelog).not.toHaveBeenCalled();
    expect(view.result.current.summary).toBeNull();

    waiting = false;
    view.rerender();
    await waitFor(() => expect(view.result.current.summary?.kind).toBe("summary"));
  });

  it("decides once per page load", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const view = await settle();
    view.rerender({ path: "/sessions" });
    view.rerender({ path: "/" });
    await act(async () => {
      await client.refetchQueries({ queryKey: ["whats-new", "installed-version"] });
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
    expect(loadChangelog).toHaveBeenCalledTimes(1);
    expect(view.result.current.summary?.kind).toBe("summary");
  });

  it("decides nothing while restarting even when the version is already cached", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    client.setQueryData(["whats-new", "installed-version"], "1.9.0");
    waiting = true;
    const view = renderHook(() => useWhatsNew("/"), { wrapper });
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 30));
    });
    expect(loadChangelog).not.toHaveBeenCalled();
    expect(view.result.current.summary).toBeNull();
  });

  it("does not decide again when a restart wait starts and ends after the decision", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const view = await settle();
    waiting = true;
    view.rerender({ path: "/" });
    waiting = false;
    view.rerender({ path: "/" });
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
    expect(loadChangelog).toHaveBeenCalledTimes(1);
  });

  it("uses its own query key, not the reconnect poll's", async () => {
    installed("1.9.0");
    await settle();
    expect(client.getQueryData(["whats-new", "installed-version"])).toBe("1.9.0");
    expect(client.getQueryData(["app", "version"])).toBeUndefined();
  });

  it("drops a pending summary without writing", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle();
    act(() => result.current.drop());
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.8.4");
  });
});

describe("useWhatsNew on the Changelog page", () => {
  it.each(["/changelog", "/changelog/"])("on load at %s writes the version and does not open", async (path) => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle(path);
    expect(result.current.summary).toBeNull();
    expect(stored()).toBe("1.9.0");
  });

  it("never offers a summary on the Changelog page, not even for one render", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const offered: unknown[] = [];
    const view = renderHook(
      ({ path }) => {
        const value = useWhatsNew(path);
        offered.push(value.summary);
        return value;
      },
      { wrapper, initialProps: { path: "/changelog" } },
    );
    await waitFor(() => expect(stored()).toBe("1.9.0"));
    expect(view.result.current.summary).toBeNull();
    expect(offered.every((summary) => summary === null)).toBe(true);
  });

  it("writes and does not open when the user moves to it while a summary is pending", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const view = await settle("/");
    expect(view.result.current.summary?.kind).toBe("summary");
    expect(stored()).toBe("1.8.4");

    view.rerender({ path: "/changelog" });
    await waitFor(() => expect(stored()).toBe("1.9.0"));
    expect(view.result.current.summary).toBeNull();

    view.rerender({ path: "/" });
    expect(view.result.current.summary).toBeNull();
  });

  it("does not treat other pages as the Changelog page", async () => {
    window.localStorage.setItem(KEY, "1.8.4");
    installed("1.9.0");
    const { result } = await settle("/settings/changelog-notes");
    expect(result.current.summary?.kind).toBe("summary");
    expect(stored()).toBe("1.8.4");
  });
});
