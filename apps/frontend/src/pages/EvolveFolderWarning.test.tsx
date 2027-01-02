import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import { makeDetail, makeSummary } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { evolveApi } from "@/features/evolve/evolveApi";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { usageHistoryApi } from "@/features/usage-history/api";
import { makeConsentView } from "@/features/usage-history/testData";

vi.mock("@/features/evolve/evolveApi", () => ({ evolveApi: { projects: vi.fn(), analyze: vi.fn() } }));
vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));

const sessionId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
const projectId = "a".repeat(64);
const claudeWarning = "Session Insights cannot tell whether your Claude Code session folder is yours.";
const copilotWarning = "Session Insights cannot tell whether your Copilot CLI session folder is yours.";

type Source = "claude" | "copilot";

const consentWith = (sources: Source[], state: "not-asked" | "given" = "not-asked", paused = false) => {
  const view = makeConsentView();
  return makeConsentView({
    usageHistory: { ...view.usageHistory, state },
    ownSessions: {
      ...view.ownSessions,
      flagRaised: true,
      paused,
      raised: sources.map((source) => ({ source, kind: "other-owner", reason: "Made-up reason." })),
    },
  });
};

const spyConsent = (view: ReturnType<typeof makeConsentView>) =>
  vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(view);

const chooseProject = async (claudeSessionCount: number, copilotSessionCount: number) => {
  const user = userEvent.setup();
  const sessionCount = claudeSessionCount + copilotSessionCount;
  vi.mocked(evolveApi.projects).mockResolvedValue([
    { id: projectId, name: "Demo", sessionCount, claudeSessionCount, copilotSessionCount },
  ]);
  renderApp("/evolve");
  await screen.findByRole("option", { name: `Demo · ${sessionCount} sessions` });
  await user.selectOptions(screen.getByLabelText("Project"), projectId);
  return user;
};

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(sessionsApi.list).mockResolvedValue({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
});

it("warns once for each flagged folder of the project's CLIs, describes the consent with it and allows a run", async () => {
  spyConsent(consentWith(["claude", "claude", "copilot"]));

  const user = await chooseProject(2, 1);

  expect(await screen.findAllByText(claudeWarning)).toHaveLength(1);
  expect(screen.getAllByText(copilotWarning)).toHaveLength(1);
  expect(screen.getByRole("checkbox")).toHaveAccessibleDescription(expect.stringContaining(claudeWarning));
  expect(screen.getByRole("checkbox")).toHaveAccessibleDescription(
    expect.stringContaining("Start a run only if it holds only your own sessions."),
  );
  await user.click(screen.getByRole("checkbox"));
  expect(screen.getByRole("button", { name: "Analyze" })).toBeEnabled();
});

it("does not warn about the folder of a CLI that the project has no sessions of", async () => {
  spyConsent(consentWith(["claude"]));

  await chooseProject(0, 2);

  expect(screen.queryByText(/session folder is yours/)).not.toBeInTheDocument();
});

it("warns about the CLI of the session's own folder, whichever CLI is chosen", async () => {
  spyConsent(consentWith(["claude"]));
  vi.mocked(sessionsApi.get).mockResolvedValue(makeDetail({ id: sessionId, source: "claude" }));

  renderApp(`/evolve?sessionId=${sessionId}`);

  expect(await screen.findByText(claudeWarning)).toBeInTheDocument();
  expect(screen.getByLabelText("Local CLI")).toHaveValue("copilot");
  expect(screen.queryByText(copilotWarning)).not.toBeInTheDocument();
});

it("warns for the CLI used when the folders could not be read at all", async () => {
  spyConsent(consentWith([]));

  await chooseProject(0, 2);

  expect(await screen.findByText(copilotWarning)).toBeInTheDocument();
  expect(screen.queryByText(claudeWarning)).not.toBeInTheDocument();
});

it("warns about each flagged folder when the session cannot be looked up", async () => {
  spyConsent(consentWith(["claude"]));
  vi.mocked(sessionsApi.get).mockRejectedValue(new Error("Not found"));

  renderApp(`/evolve?sessionId=${sessionId}`);

  expect(await screen.findByText(claudeWarning)).toBeInTheDocument();
  expect(screen.queryByText(copilotWarning)).not.toBeInTheDocument();
});

it.each([
  { name: "usage history is on and not paused", view: consentWith(["copilot"], "given"), shown: 0 },
  { name: "usage history is paused", view: consentWith(["copilot"], "given", true), shown: 1 },
  { name: "no folder is flagged", view: makeConsentView(), shown: 0 },
])("shows $shown warnings when $name", async ({ view, shown }) => {
  const consent = spyConsent(view);

  await chooseProject(0, 2);
  await vi.waitFor(() => expect(consent).toHaveBeenCalled());
  await new Promise((resolve) => setTimeout(resolve, 0));

  expect(screen.queryAllByText(copilotWarning)).toHaveLength(shown);
});

it("warns with the source of the chosen list item while the session is looked up", async () => {
  spyConsent(consentWith(["claude", "copilot"]));
  vi.mocked(sessionsApi.list).mockResolvedValue({
    items: [makeSummary({ id: sessionId, source: "claude" })],
    page: 1,
    pageSize: 10,
    totalCount: 1,
    totalPages: 1,
  });
  vi.mocked(sessionsApi.get).mockReturnValue(new Promise(() => {}));
  const user = userEvent.setup();
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Scope"), "session");
  await screen.findByRole("option", { name: / · claude · / });

  await user.selectOptions(screen.getByLabelText("Session"), sessionId);

  expect(await screen.findByText(claudeWarning)).toBeInTheDocument();
  expect(screen.queryByText(copilotWarning)).not.toBeInTheDocument();
});

it("warns about every flagged folder while a linked session is looked up", async () => {
  spyConsent(consentWith(["claude", "copilot"]));
  vi.mocked(sessionsApi.get).mockReturnValue(new Promise(() => {}));

  renderApp(`/evolve?sessionId=${sessionId}`);

  expect(await screen.findByText(claudeWarning)).toBeInTheDocument();
  expect(screen.getByText(copilotWarning)).toBeInTheDocument();
});

it("keeps the tick of a direct link when the session lookup answers", async () => {
  spyConsent(consentWith(["claude", "copilot"]));
  let answer: (detail: ReturnType<typeof makeDetail>) => void = () => {};
  vi.mocked(sessionsApi.get).mockReturnValue(new Promise((resolve) => (answer = resolve)));
  const user = userEvent.setup();
  renderApp(`/evolve?sessionId=${sessionId}`);
  await screen.findByText(copilotWarning);
  await user.click(screen.getByRole("checkbox"));

  answer(makeDetail({ id: sessionId, source: "claude" }));

  await vi.waitFor(() => expect(screen.queryByText(copilotWarning)).not.toBeInTheDocument());
  expect(screen.getByRole("checkbox")).toBeChecked();
});
