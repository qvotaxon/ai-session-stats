import { fireEvent, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import { makeSummary } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { evolveApi } from "@/features/evolve/evolveApi";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { ApiError } from "@/infrastructure/api";

vi.mock("@/features/evolve/evolveApi", () => ({ evolveApi: { projects: vi.fn(), analyze: vi.fn() } }));
vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn() } }));

const sessionId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
const projectId = "a".repeat(64);
type User = ReturnType<typeof userEvent.setup>;
const changeTime = (label: string) => {
  fireEvent.change(screen.getByLabelText(label), { target: { value: "2026-03-01T10:30" } });
  return Promise.resolve();
};

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(evolveApi.projects).mockResolvedValue([{ id: projectId, name: "Demo", sessionCount: 2 }]);
  vi.mocked(sessionsApi.list).mockResolvedValue({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
});

it("analyzes a project with an open-ended local time range and links to supporting sessions", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze).mockResolvedValue({
    sessionsScanned: 2,
    requestsAnalyzed: 2,
    sampled: false,
    opportunities: [
      {
        id: "run-tests",
        title: "Run and summarize tests",
        outline: "Capture how to run tests.",
        instructions: "# Run tests",
        occurrences: 2,
        sessionCount: 1,
        evidence: [{ sessionId, title: "Test session", occurrences: 2 }],
      },
    ],
  });
  renderApp("/evolve");
  await screen.findByRole("option", { name: "Demo · 2 sessions" });
  await user.selectOptions(screen.getByLabelText("Project"), projectId);
  const localStart = "2026-03-01T10:30";
  fireEvent.change(screen.getByLabelText("From (optional)"), { target: { value: localStart } });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));

  expect(await screen.findByRole("link", { name: "Test session" })).toHaveAttribute("href", `/sessions/${sessionId}`);
  expect(vi.mocked(evolveApi.analyze).mock.calls[0]?.[0]).toEqual({
    projectId,
    from: new Date(localStart).toISOString(),
    to: undefined,
    cli: "copilot",
    consent: true,
  });
});

it("uses the linked session and prevents submission of an inverted range", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze).mockResolvedValue({
    sessionsScanned: 1,
    requestsAnalyzed: 0,
    sampled: false,
    opportunities: [],
  });
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  expect(screen.getByLabelText("Scope")).toHaveValue("session");
  const from = screen.getByLabelText("From (optional)");
  fireEvent.change(from, { target: { value: "2026-03-02T10:30" } });
  fireEvent.change(screen.getByLabelText("To (optional)"), { target: { value: "2026-03-01T10:30" } });
  expect(screen.getByRole("alert")).toHaveTextContent("The start time must be on or before the end time.");
  expect(screen.getByRole("button", { name: "Analyze" })).toBeDisabled();
  expect(evolveApi.analyze).not.toHaveBeenCalled();

  fireEvent.change(from, { target: { value: "" } });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  expect(await screen.findByText(/No repeated task patterns were strong enough/)).toBeInTheDocument();
  expect(vi.mocked(evolveApi.analyze).mock.calls[0]?.[0]).toMatchObject({ sessionId });
});

it("clears consent and previous results when the selected CLI changes", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze).mockResolvedValue({
    sessionsScanned: 2,
    requestsAnalyzed: 2,
    sampled: false,
    opportunities: [],
  });
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByText(/Analyzed 2 requests/);

  await user.selectOptions(screen.getByLabelText("Local CLI"), "claude");

  expect(screen.getByRole("checkbox")).not.toBeChecked();
  expect(screen.queryByText(/Analyzed 2 requests/)).not.toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Analyze" })).toBeDisabled();
});

it("does not claim the analysis is local or model-free", async () => {
  renderApp("/evolve");
  await screen.findByRole("heading", { name: "Evolve" });
  expect(screen.getByText("Find recurring requests that could become reusable skills.")).toBeInTheDocument();
  expect(screen.queryByText(/uses no AI models/i)).not.toBeInTheDocument();
  expect(screen.queryByText(/stays on this device/i)).not.toBeInTheDocument();
});

it("says the CLI's configured provider receives the requests, for both CLIs", async () => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await screen.findByRole("heading", { name: "Evolve" });
  expect(screen.getByText(/The provider may be outside the EU and can keep a copy\./)).toBeInTheDocument();
  expect(
    screen.getByRole("checkbox", { name: /I consent to sending.*\(GitHub by default\)/ }),
  ).toHaveAccessibleDescription(
    /Session Insights filters nothing out.*The provider may be outside the EU and can keep a copy\./,
  );

  await user.selectOptions(screen.getByLabelText("Local CLI"), "claude");

  expect(screen.getByRole("checkbox", { name: /I consent to sending.*\(Anthropic by default\)/ })).toBeInTheDocument();
  expect(screen.queryByText(/GitHub's Copilot service/)).not.toBeInTheDocument();
  expect(screen.queryByText(/GitHub by default/)).not.toBeInTheDocument();
  await user.click(screen.getByRole("button", { name: "What is sent, and what stays" }));
  expect(screen.getByText(/set the CLI to another provider\./)).toBeInTheDocument();
  expect(screen.queryByText(/only GitHub/i)).not.toBeInTheDocument();
  expect(screen.queryByText(/never leaves your device/i)).not.toBeInTheDocument();
});

it.each([
  { control: "Scope", change: (user: User) => user.selectOptions(screen.getByLabelText("Scope"), "session") },
  { control: "Project", change: (user: User) => user.selectOptions(screen.getByLabelText("Project"), projectId) },
  { control: "Local CLI", change: (user: User) => user.selectOptions(screen.getByLabelText("Local CLI"), "claude") },
  { control: "From", change: () => changeTime("From (optional)") },
  { control: "To", change: () => changeTime("To (optional)") },
])("clears the consent and disables Analyze when $control changes", async ({ change }) => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await screen.findByRole("option", { name: "Demo · 2 sessions" });
  await user.click(screen.getByRole("checkbox"));

  await change(user);

  expect(screen.getByRole("checkbox")).not.toBeChecked();
  expect(screen.getByRole("button", { name: "Analyze" })).toBeDisabled();
});

it("clears the consent when another session is chosen, and keeps it while searching and paging", async () => {
  const user = userEvent.setup();
  vi.mocked(sessionsApi.list).mockResolvedValue({
    items: [makeSummary({ id: sessionId, title: "Test session" })],
    page: 1,
    pageSize: 10,
    totalCount: 20,
    totalPages: 2,
  });
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Scope"), "session");
  await screen.findByRole("option", { name: /Test session/ });
  await user.click(screen.getByRole("checkbox"));

  await user.type(screen.getByLabelText("Search sessions"), "Test");
  await user.click(await screen.findByRole("button", { name: /next/i }));

  expect(screen.getByRole("checkbox")).toBeChecked();

  await user.selectOptions(screen.getByLabelText("Session"), sessionId);

  expect(screen.getByRole("checkbox")).not.toBeChecked();
  expect(screen.getByRole("button", { name: "Analyze" })).toBeDisabled();
});

it("says that a run on a project with both CLIs can use requests from both, as part of the consent's description", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.projects).mockResolvedValue([
    { id: projectId, name: "Demo", sessionCount: 15, claudeSessionCount: 12, copilotSessionCount: 3 },
  ]);
  renderApp("/evolve");
  await screen.findByRole("option", { name: "Demo · 15 sessions" });

  await user.selectOptions(screen.getByLabelText("Project"), projectId);

  const text =
    "This project has 12 Claude Code and 3 Copilot CLI sessions; a run can use requests from both, within the times you choose, and sends them all through the CLI you chose.";
  expect(screen.getByText(text)).toBeInTheDocument();
  expect(screen.getByRole("checkbox")).toHaveAccessibleDescription(expect.stringContaining(text));
});

it.each([
  { name: "one CLI", counts: { claudeSessionCount: 2, copilotSessionCount: 0 } },
  { name: "no counts", counts: {} },
])("leaves the project sentence out with $name", async ({ counts }) => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.projects).mockResolvedValue([{ id: projectId, name: "Demo", sessionCount: 2, ...counts }]);
  renderApp("/evolve");
  await screen.findByRole("option", { name: "Demo · 2 sessions" });

  await user.selectOptions(screen.getByLabelText("Project"), projectId);

  expect(screen.queryByText(/This project has/)).not.toBeInTheDocument();
});

it.each([
  { cli: "copilot", copilotCopy: true },
  { cli: "claude", copilotCopy: false },
])("keeps the rest of what is sent closed until asked, for $cli", async ({ cli, copilotCopy }) => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Local CLI"), cli);
  expect(screen.queryByText(/does not check that configuration/)).not.toBeInTheDocument();

  await user.click(screen.getByRole("button", { name: "What is sent, and what stays" }));

  expect(screen.getByText(/does not check that configuration/)).toBeInTheDocument();
  expect(screen.queryAllByText(/Copilot CLI saves a copy of the run/)).toHaveLength(copilotCopy ? 1 : 0);
  expect(screen.queryAllByText(/Hooks and plugins from your own Copilot setup/)).toHaveLength(copilotCopy ? 1 : 0);
  expect(screen.queryAllByText(/Claude Code also loads your own CLAUDE\.md/)).toHaveLength(copilotCopy ? 0 : 1);
});

it("shows a failed analysis inline and runs it again with the same request", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze)
    .mockRejectedValueOnce(new Error("The CLI timed out."))
    .mockResolvedValueOnce({ sessionsScanned: 1, requestsAnalyzed: 3, sampled: false, opportunities: [] });
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));

  expect(await screen.findByRole("alert")).toHaveTextContent("The CLI timed out.");
  expect(screen.getByRole("button", { name: "Analyze" })).toHaveAttribute("data-state", "failed");
  await user.click(screen.getByRole("button", { name: "Try again" }));

  expect(await screen.findByText(/Analyzed 3 requests/)).toBeInTheDocument();
  expect(vi.mocked(evolveApi.analyze)).toHaveBeenCalledTimes(2);
  expect(vi.mocked(evolveApi.analyze).mock.calls[1]?.[0]).toEqual(vi.mocked(evolveApi.analyze).mock.calls[0]?.[0]);
});

it("keeps keyboard focus on the Analyze button when Try again removes the error", async () => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze)
    .mockRejectedValueOnce(new Error("The CLI timed out."))
    .mockResolvedValueOnce({ sessionsScanned: 1, requestsAnalyzed: 3, sampled: false, opportunities: [] });
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByRole("alert");

  await user.click(screen.getByRole("button", { name: "Try again" }));

  await screen.findByText(/Analyzed 3 requests/);
  expect(screen.getByRole("button", { name: "Analyze again" })).toHaveFocus();
});

it.each([true, false])("says with a result whether the copy may still be there (%s)", async (savedCopyMayRemain) => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze).mockResolvedValue({
    sessionsScanned: 2,
    requestsAnalyzed: 2,
    sampled: false,
    savedCopyMayRemain,
    opportunities: [],
  });
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByText(/Analyzed 2 requests/);

  expect(screen.queryAllByText(/in the folder ai-session-stats-evolve\./)).toHaveLength(savedCopyMayRemain ? 1 : 0);
});

it.each([true, false])("says with an error whether the copy may still be there (%s)", async (savedCopyMayRemain) => {
  const user = userEvent.setup();
  vi.mocked(evolveApi.analyze).mockRejectedValue(
    new ApiError("It timed out.", 422, "Unprocessable Entity", "It timed out.", null, false, savedCopyMayRemain),
  );
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByRole("heading", { name: "Evolve" });
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByText("It timed out.");

  expect(screen.queryAllByText(/in the folder ai-session-stats-evolve\./)).toHaveLength(savedCopyMayRemain ? 1 : 0);
});
