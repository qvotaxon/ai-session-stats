import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it } from "vitest";
import { ReportSendDetails } from "./ReportSendDetails";

const open = async (source: "claude" | "copilot") => {
  render(<ReportSendDetails source={source} />);
  await userEvent.setup().click(screen.getByRole("button", { name: "What is sent, and what stays" }));
};

it("says all of what a Copilot report leaves behind", async () => {
  await open("copilot");

  expect(screen.getByText(/Copilot CLI saves a copy of the run/)).toHaveTextContent(
    "Copilot CLI saves a copy of the run. Session Insights tries to delete it afterwards, also after a cancel or a timeout. When it could not confirm that, or when it was stopped during the run, this card says so and names the report version. Copilot's own logs and session store may keep parts that Session Insights cannot remove. Copies of earlier runs can still be in Copilot CLI; the user guide says how to delete them.",
  );
});

it("says what stays with Claude Code after a Claude report", async () => {
  await open("claude");

  expect(screen.getByText(/asks Claude Code not to save a transcript/)).toHaveTextContent(
    "Session Insights asks Claude Code not to save a transcript of the run. Claude Code can still keep some files of its own.",
  );
});

it.each(["claude", "copilot"] as const)(
  "says that a deleted %s report stays listed until a restart",
  async (source) => {
    await open(source);

    expect(screen.getByText(/The report is saved/)).toHaveTextContent(
      "To delete it, remove the folder with this session's ID; it holds every version. Then restart Session Insights; until then the report stays in the list.",
    );
  },
);
