import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { protectionApi, type Protection } from "../api/protectionApi";
import { ProtectionCard } from "./ProtectionCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("../api/protectionApi", () => ({ protectionApi: { get: vi.fn(), enable: vi.fn(), disable: vi.fn() } }));

const RULES = [
  "Edit(//c/Users/example/AppData/Local/SessionInsights/app/**)",
  "Edit(//c/Users/example/AppData/Local/SessionInsights/tools/**)",
  "Edit(//c/Users/example/.claude/settings.json)",
];
const state = (value: Protection["state"], reason: string | null = null): Protection => ({
  state: value,
  reason,
  rules: value === "unavailable" ? [] : RULES,
  missing: value === "disabled" ? RULES : value === "partial" ? RULES.slice(1) : [],
});

describe("ProtectionCard", () => {
  beforeEach(() => {
    vi.mocked(showToast).mockReset();
    vi.mocked(protectionApi.get).mockReset().mockResolvedValue(state("disabled"));
    vi.mocked(protectionApi.enable).mockReset().mockResolvedValue(state("enabled"));
    vi.mocked(protectionApi.disable).mockReset().mockResolvedValue(state("disabled"));
  });

  it("writes nothing until the user confirms: opening the dialog shows the exact rules and the caveats", async () => {
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);

    await user.click(await screen.findByRole("button", { name: "Add deny rules…" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Add these deny rules?" });
    for (const rule of RULES) expect(within(dialog).getByText(rule)).toBeInTheDocument();
    expect(dialog).toHaveTextContent("not a security boundary for shell commands");
    expect(dialog).toHaveTextContent("formatting may change");
    expect(dialog).toHaveTextContent("also blocks Claude Code's own edits of that file");
    expect(dialog).toHaveTextContent("Uninstalling Session Insights removes them too");
    expect(protectionApi.enable).not.toHaveBeenCalled();

    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));
    expect(protectionApi.enable).not.toHaveBeenCalled();
  });

  it("adds the rules on confirm, sends nothing from the page and confirms with a toast", async () => {
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);
    await user.click(await screen.findByRole("button", { name: "Add deny rules…" }));

    await user.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Add rules" }));

    await waitFor(() => expect(protectionApi.enable).toHaveBeenCalledWith());
    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("success", "Deny rules added to Claude Code's settings."),
    );
    expect(await screen.findByText("On: 3 rules in place")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Remove rules…" })).toBeInTheDocument();
  });

  it("removes the rules only after an inline confirmation that says what stays", async () => {
    vi.mocked(protectionApi.get).mockResolvedValue(state("enabled"));
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);

    await user.click(await screen.findByRole("button", { name: "Remove rules…" }));
    expect(protectionApi.disable).not.toHaveBeenCalled();
    expect(screen.getByText(/Everything else in the settings file stays/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Yes, remove" })).toHaveFocus();

    await user.click(screen.getByRole("button", { name: "Yes, remove" }));

    await waitFor(() => expect(protectionApi.disable).toHaveBeenCalledWith());
    expect(await screen.findByText("Off")).toBeInTheDocument();
  });

  it("backs out of the inline confirmation with No or Esc", async () => {
    vi.mocked(protectionApi.get).mockResolvedValue(state("enabled"));
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);

    await user.click(await screen.findByRole("button", { name: "Remove rules…" }));
    await user.click(screen.getByRole("button", { name: "No" }));
    expect(screen.getByRole("button", { name: "Remove rules…" })).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Remove rules…" }));
    await user.keyboard("{Escape}");
    expect(screen.getByRole("button", { name: "Remove rules…" })).toBeInTheDocument();
    expect(protectionApi.disable).not.toHaveBeenCalled();
  });

  it("offers only to complete the rules when some are present, and says why it does not offer to remove them", async () => {
    vi.mocked(protectionApi.get).mockResolvedValue(state("partial"));
    renderWithQuery(<ProtectionCard />);

    expect(await screen.findByText("Partly on: some rules are missing")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Add missing rules…" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Remove rules…" })).not.toBeInTheDocument();
    expect(screen.getByText(/a rule you wrote yourself looks the same as one added here/)).toBeInTheDocument();
  });

  it("lists in the dialog only the rules an add would write when some are already there", async () => {
    vi.mocked(protectionApi.get).mockResolvedValue(state("partial"));
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);

    await user.click(await screen.findByRole("button", { name: "Add missing rules…" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Add these deny rules?" });
    expect(within(dialog).queryByText(RULES[0]!)).not.toBeInTheDocument();
    expect(within(dialog).getByText(RULES[1]!)).toBeInTheDocument();
    expect(within(dialog).getByText(RULES[2]!)).toBeInTheDocument();
    expect(dialog).toHaveTextContent("The others are already there");
  });

  it("keeps each rule on one line, so it never breaks in the middle of a token", async () => {
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);
    await user.click(await screen.findByRole("button", { name: "Add deny rules…" }));

    const dialog = await screen.findByRole("alertdialog");
    const item = within(dialog).getByText(RULES[1]!);
    expect(item.className).toContain("w-max");
    expect(item.parentElement!.className).toContain("overflow-x-auto");
    expect(item.parentElement!.className).not.toContain("break-all");
  });

  it("shows the reason and manual instructions, and no button, when it is unavailable", async () => {
    vi.mocked(protectionApi.get).mockResolvedValue(state("unavailable", "A folder path is a network path."));
    renderWithQuery(<ProtectionCard />);

    expect(await screen.findByText("A folder path is a network path.")).toBeInTheDocument();
    expect(screen.getByText(/add Edit deny rules for them/)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("shows an error with a way to try again when the state cannot load", async () => {
    vi.mocked(protectionApi.get).mockRejectedValue(new Error("Protection offline"));
    renderWithQuery(<ProtectionCard />);

    expect(await screen.findByText("Protection offline")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Try again" })).toBeInTheDocument();
  });

  it("reports a failed write precisely and leaves the state as it was", async () => {
    vi.mocked(protectionApi.enable).mockRejectedValue(new Error("Settings file changed"));
    const user = userEvent.setup();
    renderWithQuery(<ProtectionCard />);
    await user.click(await screen.findByRole("button", { name: "Add deny rules…" }));

    await user.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Add rules" }));

    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("error", "Could not add the deny rules", "Settings file changed"),
    );
    expect(screen.getByText("Off")).toBeInTheDocument();
  });
});
