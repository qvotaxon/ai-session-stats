import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { evolveApi } from "@/features/evolve/evolveApi";

vi.mock("@/features/evolve/evolveApi", () => ({ evolveApi: { projects: vi.fn(), analyze: vi.fn() } }));

const projectId = "a".repeat(64);
const title = "What is sent, and what stays";

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(evolveApi.projects).mockResolvedValue([
    { id: projectId, name: "Demo", sessionCount: 2, claudeSessionCount: 0, copilotSessionCount: 2 },
  ]);
});

const open = async (cli: "claude" | "copilot") => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Local CLI"), cli);
  await user.click(screen.getByRole("button", { name: title }));
};

it("says all of what a Copilot run leaves behind", async () => {
  await open("copilot");

  expect(screen.getByText(/Copilot CLI saves a copy of the run/)).toHaveTextContent(
    "Copilot CLI saves a copy of the run. Session Insights tries to delete it afterwards, also after a timeout, and says so on this page when it could not confirm that. If you close, reload or leave this page during a run, it still tries, but you get no message when that fails. If you stop Session Insights during a run, the copy can stay in Copilot CLI and you get no message. Copilot's own logs and session store may keep parts that Session Insights cannot remove. Copies of earlier runs can still be in Copilot CLI; the user guide says how to delete them.",
  );
});

it("says what stays after a Claude Code run", async () => {
  await open("claude");

  expect(screen.getByText(/asks Claude Code not to save a transcript/)).toHaveTextContent(
    "Session Insights asks Claude Code not to save a transcript of the run, and does not save the results itself. Claude Code can still keep some files of its own.",
  );
});

it("opens by keyboard while a run is busy", async () => {
  vi.mocked(evolveApi.analyze).mockReturnValue(new Promise(() => {}));
  const user = userEvent.setup();
  renderApp("/evolve");
  await screen.findByRole("option", { name: "Demo · 2 sessions" });
  await user.selectOptions(screen.getByLabelText("Project"), projectId);
  await user.click(screen.getByRole("checkbox"));
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByRole("button", { name: "Analyzing…" });

  const trigger = screen.getByRole("button", { name: title });
  trigger.focus();
  await user.keyboard("{Enter}");

  expect(trigger).toHaveAttribute("aria-expanded", "true");
  expect(screen.getByText(/Copilot CLI saves a copy of the run/)).toBeVisible();
});
