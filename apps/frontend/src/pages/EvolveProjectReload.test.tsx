import { act, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import { createTestQueryClient, renderApp } from "@/common/testSetup/renderHelpers";
import { evolveApi } from "@/features/evolve/evolveApi";
import { ApiError } from "@/infrastructure/api";

vi.mock("@/features/evolve/evolveApi", () => ({ evolveApi: { projects: vi.fn(), analyze: vi.fn() } }));

const projectId = "a".repeat(64);
const project = (claudeSessionCount: number, copilotSessionCount: number) => ({
  id: projectId,
  name: "Demo",
  sessionCount: claudeSessionCount + copilotSessionCount,
  claudeSessionCount,
  copilotSessionCount,
});

const chooseAndTick = async () => {
  const user = userEvent.setup();
  const queryClient = createTestQueryClient();
  vi.mocked(evolveApi.projects).mockResolvedValue([project(0, 2)]);
  renderApp("/evolve", queryClient);
  await screen.findByRole("option", { name: "Demo · 2 sessions" });
  await user.selectOptions(screen.getByLabelText("Project"), projectId);
  await user.click(screen.getByRole("checkbox"));
  const reload = async (projects: ReturnType<typeof project>[]) => {
    vi.mocked(evolveApi.projects).mockResolvedValue(projects);
    await act(() => queryClient.invalidateQueries({ queryKey: ["evolve", "projects"] }));
  };
  return { user, reload };
};

beforeEach(() => {
  vi.resetAllMocks();
});

it("drops a chosen project that is gone after a reload, with the tick", async () => {
  const { user, reload } = await chooseAndTick();
  vi.mocked(evolveApi.analyze).mockRejectedValue(
    new ApiError("The CLI failed.", 422, "Unprocessable Entity", "The CLI failed."),
  );
  await user.click(screen.getByRole("button", { name: "Analyze" }));
  await screen.findByRole("button", { name: "Try again" });

  await reload([]);
  await screen.findByText("No sessions have a recorded project folder.");

  expect(screen.getByLabelText("Project")).toHaveValue("");
  expect(screen.getByRole("checkbox")).not.toBeChecked();
  expect(screen.getByRole("button", { name: /^Analy/ })).toBeDisabled();
  expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
  // The project is really gone, not only hidden: a new tick must not send it.
  await user.click(screen.getByRole("checkbox"));
  expect(screen.getByRole("button", { name: /^Analy/ })).toBeDisabled();
  expect(evolveApi.analyze).toHaveBeenCalledTimes(1);
});

it("clears the tick when a reload changes which CLIs the project has sessions of", async () => {
  const { reload } = await chooseAndTick();

  await reload([project(1, 2)]);

  await screen.findByRole("option", { name: "Demo · 3 sessions" });
  expect(screen.getByRole("checkbox")).not.toBeChecked();
  expect(screen.getByRole("button", { name: "Analyze" })).toBeDisabled();
});

it("keeps the tick when a reload changes neither", async () => {
  const { reload } = await chooseAndTick();

  await reload([project(0, 5)]);

  await screen.findByRole("option", { name: "Demo · 5 sessions" });
  expect(screen.getByRole("checkbox")).toBeChecked();
  expect(screen.getByRole("button", { name: "Analyze" })).toBeEnabled();
});
