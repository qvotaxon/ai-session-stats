import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { makeRun } from "@/common/testSetup/fixtures";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { saveBlob } from "@/lib/download";
import { ApiError } from "@/infrastructure/api";
import { reportsApi } from "../api/reportsApi";
import { ReportPanel } from "./ReportPanel";

vi.mock("../api/reportsApi", () => ({
  reportsApi: { list: vi.fn(), create: vi.fn(), cancel: vi.fn(), content: vi.fn(), download: vi.fn() },
}));
vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("@/lib/download", () => ({ saveBlob: vi.fn() }));

const api = vi.mocked(reportsApi);

describe("ReportPanel", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.list.mockResolvedValue([]);
  });

  it("offers to generate when there is no report", async () => {
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);
    expect(await screen.findByText(/No report yet/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Generate session report" })).toBeEnabled();
  });

  it("says a digest goes to the CLI's configured provider, for Copilot", async () => {
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);
    const button = await screen.findByRole("button", { name: "Generate session report" });

    expect(button).toHaveAccessibleDescription(
      /Generating a report gives the GitHub Copilot CLI a digest of this session: its title, project folder name, times, models, token counts, names and counts of tools, hooks, subagents and skills, code change counts, premium requests, recap, and up to 60 of your newest prompts \(the first 1,000 characters of each\)\./,
    );
    expect(button).not.toHaveAccessibleDescription(/resumes|entire session|full session content/);
    expect(button).toHaveAccessibleDescription(/By default it sends it to GitHub's Copilot service/);
    expect(button).toHaveAccessibleDescription(/Session Insights does not check that configuration/);
    expect(screen.getByText(/configure it to use another AI provider/)).toBeInTheDocument();
    expect(button).toHaveAccessibleDescription(/Where it goes depends on how that CLI is configured/);
    expect(screen.queryByText(/selected requests/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/Anthropic/)).not.toBeInTheDocument();
    expect(screen.queryByText(/only GitHub/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/never leaves your device/i)).not.toBeInTheDocument();
  });

  it("names Anthropic's service as the default for Claude, and keeps the description on re-run", async () => {
    api.list.mockResolvedValue([makeRun()]);
    api.content.mockResolvedValue("# Report");
    renderWithQuery(<ReportPanel sessionId="s-1" source="claude" />);
    const button = await screen.findByRole("button", { name: "Re-run analysis" });

    expect(button).toHaveAccessibleDescription(
      /resumes this entire session in the Claude Code CLI, so the full session content is processed by it/,
    );
    expect(button).toHaveAccessibleDescription(/By default it sends it to Anthropic's service/);
    expect(screen.queryByText(/GitHub's Copilot service/)).not.toBeInTheDocument();
  });

  it("generates, shows the button busy while running, then polls until the markdown report shows", async () => {
    const user = userEvent.setup();
    const running = makeRun({ status: "running", finishedAt: null, durationMs: null });
    api.create.mockResolvedValue(makeRun({ status: "queued" }));
    api.list
      .mockResolvedValueOnce([]) // initial load
      .mockResolvedValueOnce([running]) // after the POST
      .mockResolvedValue([makeRun()]); // the next poll
    api.content.mockResolvedValue("# Hello report\n\n| a | b |\n|---|---|\n| 1 | 2 |");

    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);
    await user.click(await screen.findByRole("button", { name: "Generate session report" }));

    expect(api.create).toHaveBeenCalledWith("s-1");
    const busy = await screen.findByRole("button", { name: "Generating…" });
    // Busy keeps focus and ignores clicks instead of disabling the button (components.md, Button states).
    expect(busy).toHaveAttribute("aria-busy", "true");
    expect(screen.getByRole("button", { name: "Cancel" })).toBeInTheDocument();

    expect(await screen.findByRole("heading", { name: "Hello report" }, { timeout: 5000 })).toBeInTheDocument();
    expect(screen.getByRole("table")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Re-run analysis" })).toBeEnabled();
  }, 10_000);

  it("opens the latest succeeded version automatically and offers re-run and download", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([
      makeRun({ id: "run-3", version: 3, status: "failed", error: "boom" }),
      makeRun({ id: "run-2", version: 2 }),
      makeRun({ id: "run-1", version: 1 }),
    ]);
    api.content.mockImplementation((_s, runId) => Promise.resolve(`# Report from ${runId}`));
    api.download.mockResolvedValue(new Blob(["x"]));

    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByRole("heading", { name: "Report from run-2" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Re-run analysis" })).toBeEnabled();

    await user.click(screen.getByRole("button", { name: /Download/ }));
    await waitFor(() => expect(saveBlob).toHaveBeenCalledWith(expect.any(Blob), "session-s-1-v2.md"));
  });

  it("shows the error of a failed run", async () => {
    api.list.mockResolvedValue([makeRun({ status: "failed", error: "CLI exited with code 2" })]);
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);
    expect(await screen.findByText("CLI exited with code 2")).toBeInTheDocument();
    expect(api.content).not.toHaveBeenCalled();
  });

  it("toasts when a run is already active (409)", async () => {
    const user = userEvent.setup();
    api.create.mockRejectedValue(new ApiError("conflict", 409, "Conflict", null));
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await user.click(await screen.findByRole("button", { name: "Generate session report" }));

    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("warn", "A report is already running", expect.any(String)),
    );
  });

  it("toasts as already running only for a real running report, with its own code", async () => {
    const user = userEvent.setup();
    api.create.mockRejectedValue(
      new ApiError("conflict", 409, "Conflict", "A report run is already queued.", "report_running"),
    );
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await user.click(await screen.findByRole("button", { name: "Generate session report" }));

    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("warn", "A report is already running", expect.any(String)),
    );
  });

  it("does not say a report is already running when an update is starting, and the card says why", async () => {
    const user = userEvent.setup();
    api.create.mockRejectedValue(
      new ApiError(
        "An update is starting. Try again in a few minutes.",
        409,
        "Conflict",
        "An update is starting. Try again in a few minutes.",
        "update_starting",
      ),
    );
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await user.click(await screen.findByRole("button", { name: "Generate session report" }));

    expect(await screen.findByText("Could not start the report")).toBeInTheDocument();
    expect(screen.getByText(/An update is starting. Try again in a few minutes./)).toBeInTheDocument();
    expect(showToast).not.toHaveBeenCalledWith("warn", "A report is already running", expect.anything());
  });

  it("shows a failed start inline with Try again", async () => {
    const user = userEvent.setup();
    api.create.mockRejectedValueOnce(new Error("backend down")).mockResolvedValueOnce(makeRun({ status: "queued" }));
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await user.click(await screen.findByRole("button", { name: "Generate session report" }));

    expect(await screen.findByText("backend down")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Generate session report" })).toHaveAttribute("data-state", "failed");

    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2));
  });

  it("cancels a running run", async () => {
    const user = userEvent.setup();
    const running = makeRun({ status: "running", finishedAt: null });
    api.list.mockResolvedValue([running]);
    api.cancel.mockResolvedValue(makeRun({ status: "cancelled" }));
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await user.click(await screen.findByRole("button", { name: "Cancel" }));

    await waitFor(() => expect(api.cancel).toHaveBeenCalledWith("s-1", "run-1"));
  });

  it.each([
    {
      savedCopy: "deleted",
      error: "Cancelled by the user.",
      text: "Report v1 was cancelled. What was already sent cannot be taken back.",
    },
    {
      savedCopy: "notStarted",
      error: "Cancelled before it started.",
      text: "Report v1 was cancelled before it started.",
    },
    { savedCopy: null, error: "Cancelled before it started.", text: "Report v1 was cancelled before it started." },
    {
      savedCopy: null,
      error: "Cancelled by the user.",
      text: "Report v1 was cancelled. What was already sent cannot be taken back.",
    },
  ] as const)(
    "says whether a cancelled run had sent anything ($savedCopy, $error)",
    async ({ savedCopy, error, text }) => {
      api.list.mockResolvedValue([makeRun({ status: "cancelled", savedCopy, error })]);
      renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

      expect(await screen.findByText(text)).toBeInTheDocument();
      expect(screen.queryByText(/could not confirm/)).not.toBeInTheDocument();
    },
  );

  it.each(["succeeded", "failed", "cancelled"] as const)(
    "says that the copy of a %s run may still be there, and where to delete it",
    async (status) => {
      api.list.mockResolvedValue([makeRun({ status, savedCopy: "notConfirmed" })]);
      api.content.mockResolvedValue("# Report");
      renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

      const notice = await screen.findByText(/could not confirm that the copy saved by Copilot CLI was deleted/);
      expect(notice).toHaveTextContent(/enter \/resume in Copilot CLI .* in the folder ai-session-stats-report\./);
    },
  );

  it("names a later run whose copy may still be there while an older report is on screen", async () => {
    api.list.mockResolvedValue([
      makeRun({ id: "run-2", version: 2, status: "cancelled", savedCopy: "notConfirmed" }),
      makeRun({ id: "run-1", version: 1 }),
    ]);
    api.content.mockResolvedValue("# Report from run-1");
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByRole("heading", { name: "Report from run-1" })).toBeInTheDocument();
    expect(screen.getByText("A copy of report v2 may still be there")).toBeInTheDocument();
    expect(screen.getByText(/could not confirm/)).toHaveTextContent(
      "When report v2 ended, Session Insights could not confirm that the copy saved by Copilot CLI was deleted. The copy can still be there,",
    );
  });

  it.each([
    { notConfirmed: [4, 2], names: "v2 and v4" },
    { notConfirmed: [4, 3, 2], names: "v2, v3 and v4" },
  ])("names all runs whose copy may still be there in one notice ($names)", async ({ notConfirmed, names }) => {
    api.list.mockResolvedValue(
      [4, 3, 2, 1].map((version) =>
        makeRun({
          id: `run-${version}`,
          version,
          status: version === 1 ? "succeeded" : "failed",
          savedCopy: notConfirmed.includes(version) ? "notConfirmed" : "deleted",
        }),
      ),
    );
    api.content.mockResolvedValue("# Report");
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByText(`Copies of reports ${names} may still be there`)).toBeInTheDocument();
    expect(screen.getByText(/could not confirm/)).toHaveTextContent(
      `When reports ${names} ended, Session Insights could not confirm that the copies saved by Copilot CLI were deleted. They can still be there,`,
    );
  });

  it("shows no notice when every copy of several runs is gone", async () => {
    api.list.mockResolvedValue([
      makeRun({ id: "run-2", version: 2, status: "cancelled" }),
      makeRun({ id: "run-1", version: 1 }),
    ]);
    api.content.mockResolvedValue("# Report");
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByRole("heading", { name: "Report" })).toBeInTheDocument();
    expect(screen.queryByText(/may still be there/)).not.toBeInTheDocument();
  });

  it("names the run on screen when it is the one whose copy may still be there", async () => {
    api.list.mockResolvedValue([makeRun({ savedCopy: "notConfirmed" })]);
    api.content.mockResolvedValue("# Report");
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByText("A copy of report v1 may still be there")).toBeInTheDocument();
    expect(screen.getAllByRole("status")).toHaveLength(1);
  });

  it.each(["deleted", "notStarted", null] as const)("says nothing about a copy when it is %s", async (savedCopy) => {
    api.list.mockResolvedValue([makeRun({ status: "failed", error: "It broke.", savedCopy })]);
    renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    expect(await screen.findByText("It broke.")).toBeInTheDocument();
    expect(screen.queryByText(/could not confirm/)).not.toBeInTheDocument();
  });

  it("never renders raw HTML from the report", async () => {
    api.list.mockResolvedValue([makeRun()]);
    api.content.mockResolvedValue('# Title\n\n<b data-testid="raw">bold</b><script>window.__pwned = 1</script>');
    const { container } = renderWithQuery(<ReportPanel sessionId="s-1" source="copilot" />);

    await screen.findByRole("heading", { name: "Title" });
    expect(screen.queryByTestId("raw")).not.toBeInTheDocument();
    expect(container.querySelector("script")).toBeNull();
  });
});
