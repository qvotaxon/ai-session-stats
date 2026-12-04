import { afterEach, describe, expect, it, vi } from "vitest";
import bootstrapSource from "./bootstrapToken.ts?raw";
import mainSource from "./main.tsx?raw";
import apiTokenSource from "./infrastructure/api/apiToken.ts?raw";

const VALID = "Zm9vYmFyLXRlc3QtdG9rZW4tbm90LXJlYWwtMDEyMzQ";

describe("token bootstrap", () => {
  afterEach(() => {
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/");
    vi.resetModules();
  });

  it("is the first import in main.tsx", () => {
    const firstImport = /^\s*import\s[^;]*?["']([^"']+)["'];/m.exec(mainSource);
    expect(firstImport?.[1]).toBe("./bootstrapToken");
  });

  it("imports apiToken directly, not through the api barrel", () => {
    expect(bootstrapSource).toContain('"./infrastructure/api/apiToken"');
    expect(bootstrapSource).not.toMatch(/from\s+["'](@\/infrastructure\/api|\.\/infrastructure\/api)["']/);
  });

  it("keeps apiToken free of app imports", () => {
    expect(apiTokenSource).not.toMatch(/from\s+["']/);
  });

  it("runs before the router is created, so the router never sees the fragment", async () => {
    vi.resetModules();
    window.history.replaceState(null, "", `/#token=${VALID}`);
    await import("./bootstrapToken");
    const { router } = await import("./routes/routes");
    expect(router.state.location.hash).toBe("");
    expect(window.sessionStorage.getItem("session-insights-token")).toBe(VALID);
  }, 30_000);
});
