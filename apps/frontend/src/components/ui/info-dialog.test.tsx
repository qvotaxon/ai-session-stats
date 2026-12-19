import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Activity } from "lucide-react";
import { describe, expect, it } from "vitest";
import { InfoDialog } from "./info-dialog";
import { PRIVACY_TEXT, type MetricInfo } from "./metric-info";
import { TooltipProvider } from "./tooltip";

const info: MetricInfo = {
  title: "Usage",
  lead: "How often you started each version.",
  source: "transcripts",
  useItTo: ["See which versions you ran."],
  callout: "Not a measure of effectiveness.",
  terms: [
    { term: "Start", meaning: "a moment the harness was loaded." },
    { term: "Inferred", meaning: "read from the install folder." },
  ],
  aboutTheData: ["One start counts once."],
  readingTheFigures: ["Usage can be higher than Sessions."],
  howItIsCalculated: ["Starts are added up."],
  formula: "starts = line + inferred",
};

const renderDialog = (overrides: Partial<MetricInfo> = {}) =>
  render(
    <TooltipProvider>
      <InfoDialog label="usage" info={{ ...info, ...overrides }} icon={Activity} />
    </TooltipProvider>,
  );

const open = async () => {
  const user = userEvent.setup();
  const trigger = screen.getByRole("button", { name: "About usage" });
  await user.click(trigger);
  return { user, trigger, dialog: await screen.findByRole("dialog", { name: "Usage" }) };
};

const footerClose = (dialog: HTMLElement) => {
  const footer = dialog.querySelector<HTMLElement>('[data-slot="info-dialog-footer"]');
  if (!footer) throw new Error("no footer");
  return within(footer).getByRole("button", { name: "Close" });
};

describe("InfoDialog", () => {
  it("has a trigger named after its label, with a tooltip", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.hover(screen.getByRole("button", { name: "About usage" }));
    expect(await screen.findByRole("tooltip")).toHaveTextContent("About usage");
  });

  it("opens a dialog named by the title and described by the lead", async () => {
    renderDialog();
    const { dialog } = await open();
    expect(dialog).toHaveAccessibleDescription(info.lead);
  });

  it("shows the section headings in the fixed order", async () => {
    renderDialog();
    const { dialog } = await open();
    const headings = within(dialog)
      .getAllByRole("heading", { level: 3 })
      .map((heading) => heading.textContent);
    expect(headings).toEqual([
      "Use it to",
      "What the terms mean",
      "About the data",
      "Reading the figures",
      "How it is calculated",
    ]);
  });

  it("shows the callout as a note when given, and none when not", async () => {
    const { unmount } = renderDialog();
    const { dialog } = await open();
    const callout = within(dialog).getByRole("note");
    expect(callout).toHaveAttribute("data-variant", "info");
    expect(callout).toHaveTextContent(info.callout!);
    expect(within(dialog).queryByRole("alert")).not.toBeInTheDocument();
    unmount();

    renderDialog({ callout: undefined });
    const { dialog: plain } = await open();
    expect(within(plain).queryByRole("note")).not.toBeInTheDocument();
  });

  it("shows the terms as term and definition pairs", async () => {
    renderDialog();
    const { dialog } = await open();
    const terms = dialog.querySelectorAll("dt");
    const meanings = dialog.querySelectorAll("dd");
    expect([...terms].map((t) => t.textContent)).toEqual(["Start", "Inferred"]);
    expect([...meanings].map((m) => m.textContent)).toEqual([
      "a moment the harness was loaded.",
      "read from the install folder.",
    ]);
  });

  it("keeps how it is calculated closed until it is opened with the keyboard", async () => {
    renderDialog();
    const { user, dialog } = await open();
    expect(within(dialog).queryByText("starts = line + inferred")).not.toBeInTheDocument();
    within(dialog).getByRole("button", { name: "How it is calculated" }).focus();
    await user.keyboard("{Enter}");
    const formula = within(dialog).getByText("starts = line + inferred");
    expect(formula.tagName).toBe("CODE");
    expect(within(dialog).getByText("Starts are added up.")).toBeVisible();
  });

  it("ends with the privacy sentence of the data source, with a hidden lock icon", async () => {
    renderDialog();
    const { dialog } = await open();
    const bar = dialog.querySelector<HTMLElement>('[data-slot="info-dialog-privacy"]');
    expect(bar).toHaveTextContent(PRIVACY_TEXT.transcripts);
    expect(bar?.textContent).toBe(PRIVACY_TEXT.transcripts);
    expect(bar?.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
  });

  it("puts the focus on the footer Close button", async () => {
    renderDialog();
    const { dialog } = await open();
    expect(footerClose(dialog)).toHaveFocus();
  });

  it.each([
    ["Esc", async (user: ReturnType<typeof userEvent.setup>) => user.keyboard("{Escape}")],
    [
      "the X",
      async (user: ReturnType<typeof userEvent.setup>) => {
        const x = screen.getAllByRole("button", { name: "Close" }).find((b) => !b.textContent);
        await user.click(x!);
      },
    ],
    [
      "the footer Close button",
      async (user: ReturnType<typeof userEvent.setup>) => {
        await user.click(footerClose(screen.getByRole("dialog")));
      },
    ],
  ])("closes with %s and returns the focus to the trigger", async (_name, close) => {
    renderDialog();
    const { user, trigger } = await open();
    await close(user);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
  });
});
