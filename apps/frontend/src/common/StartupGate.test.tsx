import { screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { StartupGate } from "./StartupGate";

afterEach(() => vi.unstubAllGlobals());

describe("StartupGate", () => {
  it("keeps the dashboard unmounted until initialization completes", async () => {
    let ready = false;
    const fetchStatus = vi.fn(async () => ({
      ok: true,
      json: async () => ({ status: ready ? "ready" : "starting" }),
    }));
    vi.stubGlobal("fetch", fetchStatus);
    renderWithQuery(
      <StartupGate>
        <h1>Dashboard</h1>
      </StartupGate>,
    );
    expect(await screen.findByRole("status")).toHaveTextContent("Starting Session Insights");
    expect(screen.queryByRole("heading", { name: "Dashboard" })).not.toBeInTheDocument();
    ready = true;
    await waitFor(() => expect(screen.getByRole("heading", { name: "Dashboard" })).toBeInTheDocument(), {
      timeout: 3000,
    });
  });

  it("explains initialization failures instead of showing an endless spinner alone", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: true, json: async () => ({ status: "failed" }) }));
    renderWithQuery(<StartupGate>Dashboard</StartupGate>);
    expect(await screen.findByText(/Initialization failed/)).toBeInTheDocument();
    expect(screen.queryByText("Dashboard")).not.toBeInTheDocument();
  });

  it("says what it is preparing while starting", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: true, json: async () => ({ status: "starting" }) }));
    renderWithQuery(<StartupGate>Dashboard</StartupGate>);
    expect(
      await screen.findByText("Preparing your sessions. The dashboard will open automatically."),
    ).toBeInTheDocument();
  });

  it("reports readiness request failures", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: false }));
    renderWithQuery(<StartupGate>Dashboard</StartupGate>);
    expect(await screen.findByText("Could not check whether Session Insights is ready.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Try again" })).toBeInTheDocument();
  });

  describe("configuration error", () => {
    const refusedBody = (reason: string) => ({
      ok: true,
      json: async () => ({ status: "configuration-error", refused: [{ option: "ClaudeRoot", reason }] }),
    });

    it.each([
      ["outside-profile", /must be a folder inside your own user profile/],
      ["other-owner", /another Windows account owns/],
      ["owner-unknown", /owner of the folder could not be read/],
      ["not-local", /not on a local drive, or it could not be checked/],
      ["not-fully-qualified", /not a full folder path/],
    ])("shows the option and the reason %s", async (reason, text) => {
      vi.stubGlobal("fetch", vi.fn().mockResolvedValue(refusedBody(reason)));
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      expect(await screen.findByText("Session Insights did not start")).toBeInTheDocument();
      expect(screen.getByText(/The setting SessionInsights:ClaudeRoot is not used/)).toHaveTextContent(text);
      expect(screen.queryByText("Dashboard")).not.toBeInTheDocument();
    });

    it("says what to do and shows no path", async () => {
      vi.stubGlobal("fetch", vi.fn().mockResolvedValue(refusedBody("outside-profile")));
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      const alert = await screen.findByRole("alert");
      expect(alert).toHaveTextContent("Change or remove the setting.");
      expect(alert).toHaveTextContent("choose Restart server in the tray icon menu, then Open dashboard");
      expect(alert).toHaveTextContent("start Session Insights from the Start Menu");
      expect(alert.textContent).not.toMatch(/[A-Za-z]:\\/);
    });

    const variableBody = (variables: { option: string; reason: string }[]) => ({
      ok: true,
      json: async () => ({ status: "configuration-error", refused: variables }),
    });

    it.each([
      ["other-owner", /another Windows account owns/],
      ["owner-unknown", /owner of the folder could not be read/],
      ["not-local", /not on a local drive, or it could not be checked/],
      ["not-fully-qualified", /not a full folder path/],
    ])(
      "names the environment variable and the reason when an inherited variable is refused (%s)",
      async (reason, text) => {
        vi.stubGlobal("fetch", vi.fn().mockResolvedValue(variableBody([{ option: "CLAUDE_CONFIG_DIR", reason }])));
        renderWithQuery(<StartupGate>Dashboard</StartupGate>);
        expect(await screen.findByText("Session Insights did not start")).toBeInTheDocument();
        const line = screen.getByText(/The environment variable CLAUDE_CONFIG_DIR is not used/);
        expect(line).toHaveTextContent(text);
        expect(line.textContent).not.toContain("SessionInsights:");
      },
    );

    it("tells the user how to change an environment variable", async () => {
      vi.stubGlobal(
        "fetch",
        vi.fn().mockResolvedValue(variableBody([{ option: "COPILOT_HOME", reason: "other-owner" }])),
      );
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      const alert = await screen.findByRole("alert");
      expect(alert).toHaveTextContent("The environment variable COPILOT_HOME is not used");
      expect(alert).toHaveTextContent(
        "Change or remove the environment variable in your Windows user or system environment variables.",
      );
      expect(alert).toHaveTextContent("choose Restart server in the tray icon menu, then Open dashboard");
      expect(alert).not.toHaveTextContent("Change or remove the setting.");
    });

    it("shows what to do for both a setting and a variable when both are refused", async () => {
      vi.stubGlobal(
        "fetch",
        vi.fn().mockResolvedValue(
          variableBody([
            { option: "ClaudeRoot", reason: "outside-profile" },
            { option: "COPILOT_HOME", reason: "not-local" },
          ]),
        ),
      );
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      const alert = await screen.findByRole("alert");
      expect(alert).toHaveTextContent("The setting SessionInsights:ClaudeRoot is not used");
      expect(alert).toHaveTextContent("The environment variable COPILOT_HOME is not used");
      expect(alert).toHaveTextContent("Change or remove the setting.");
      expect(alert).toHaveTextContent(
        "Change or remove the environment variable in your Windows user or system environment variables.",
      );
    });

    it("shows no folder path for a refused variable", async () => {
      vi.stubGlobal(
        "fetch",
        vi.fn().mockResolvedValue(variableBody([{ option: "CLAUDE_CONFIG_DIR", reason: "other-owner" }])),
      );
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      const alert = await screen.findByRole("alert");
      expect(alert.textContent).not.toMatch(/[A-Za-z]:\\/);
    });

    it("stops polling", async () => {
      const fetchStatus = vi.fn().mockResolvedValue(refusedBody("outside-profile"));
      vi.stubGlobal("fetch", fetchStatus);
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      await screen.findByText("Session Insights did not start");
      const calls = fetchStatus.mock.calls.length;
      await new Promise((resolve) => setTimeout(resolve, 1500));
      expect(fetchStatus.mock.calls.length).toBe(calls);
    });

    it("has no action", async () => {
      vi.stubGlobal("fetch", vi.fn().mockResolvedValue(refusedBody("outside-profile")));
      renderWithQuery(<StartupGate>Dashboard</StartupGate>);
      await screen.findByText("Session Insights did not start");
      expect(screen.queryByRole("button")).not.toBeInTheDocument();
      expect(screen.queryByRole("link")).not.toBeInTheDocument();
    });
  });
});
