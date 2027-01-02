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
  { cli: "claude", service: "Anthropic" },
  { cli: "copilot", service: "GitHub" },
])("describes the consent with where the requests of $cli go", async ({ cli, service }) => {
  const user = userEvent.setup();
  renderApp("/evolve");
  await user.selectOptions(await screen.findByLabelText("Local CLI"), cli);

  const consent = screen.getByRole("checkbox");

  expect(consent).toHaveAccessibleName(expect.stringContaining(`(${service} by default)`));
  expect(consent).toHaveAccessibleDescription(
    expect.stringContaining(
      "Session Insights filters nothing out, so a password, another person's name or a file path in those requests goes along.",
    ),
  );
  expect(consent).toHaveAccessibleDescription(
    expect.stringContaining("The provider may be outside the EU and can keep a copy."),
  );
  await user.click(screen.getByRole("button", { name: "What is sent, and what stays" }));
  expect(screen.getByText(/Session Insights does not check that configuration\./)).toBeInTheDocument();
});
