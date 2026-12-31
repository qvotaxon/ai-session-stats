import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { evolveApi } from "@/features/evolve/evolveApi";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";

vi.mock("@/features/evolve/evolveApi", () => ({ evolveApi: { projects: vi.fn(), analyze: vi.fn() } }));
vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn() } }));

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(evolveApi.projects).mockResolvedValue([]);
  vi.mocked(sessionsApi.list).mockResolvedValue({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
});

it.each([
  { cli: "claude", service: "Anthropic's service" },
  { cli: "copilot", service: "GitHub's Copilot service" },
])("describes the consent with where the requests of $cli go", async ({ cli, service }) => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Local CLI"), cli);

  const consent = screen.getByRole("checkbox");

  expect(consent).toHaveAccessibleDescription(expect.stringContaining(`By default it sends them to ${service}`));
  expect(consent).toHaveAccessibleDescription(
    expect.stringContaining("Session Insights does not check that configuration."),
  );
});
