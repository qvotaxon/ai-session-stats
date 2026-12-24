import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { ConsentTextView, type ConsentText, type OwnSessions } from "./ConsentTextView";

// Made-up texts: the view must show whatever the server sends, so no real consent wording is copied here.
const text: ConsentText = {
  title: "A made-up title",
  versionLabel: "Version 9",
  parts: [
    { label: null, text: "First paragraph, without a label.", strong: true },
    { label: "Second label", text: "Second paragraph  with two spaces.", strong: false },
    { label: "Third label", text: "Third paragraph.", strong: false },
  ],
  moreInformation: [
    { heading: "First heading", text: "First detail." },
    { heading: "Second heading", text: "Second detail." },
  ],
};

const ownSessions: OwnSessions = {
  block: {
    heading: "A made-up question?",
    warning: "A made-up warning.",
    confirmation: "A made-up confirmation.",
    consequence: "A made-up consequence.",
    record: "A made-up record.",
  },
  raised: [
    { source: "claude", kind: "other-owner", reason: "Another owner." },
    { source: "copilot", kind: "owner-unknown", reason: "Unknown owner." },
  ],
};

const View = ({
  value = ownSessions,
  onChange = () => {},
}: {
  value?: OwnSessions;
  onChange?: (confirmed: boolean) => void;
}) => {
  const [confirmed, setConfirmed] = useState(false);
  return (
    <ConsentTextView
      text={text}
      ownSessions={{
        ...value,
        confirmed,
        onConfirmedChange: (next) => {
          setConfirmed(next);
          onChange(next);
        },
      }}
    />
  );
};

/** The text of each element in document order. */
const inOrder = (expected: string[], container: HTMLElement) => {
  const content = container.textContent ?? "";
  const positions = expected.map((value) => content.indexOf(value));
  expect(positions).not.toContain(-1);
  expect(positions).toEqual([...positions].sort((a, b) => a - b));
};

describe("ConsentTextView", () => {
  it("shows a strong part in bold as a whole, and no other part", () => {
    const { container } = render(<ConsentTextView text={text} />);
    const bold = [...container.querySelectorAll("strong")].map((element) => element.textContent);
    expect(bold).toEqual(["First paragraph, without a label."]);
  });

  it("shows the version and every part in order and unchanged, with its label in front", () => {
    const { container } = render(<ConsentTextView text={text} />);
    const paragraphs = [...container.querySelectorAll("p")].map((paragraph) => paragraph.textContent);
    expect(paragraphs).toEqual([
      "Version 9",
      "First paragraph, without a label.",
      "Second label: Second paragraph  with two spaces.",
      "Third label: Third paragraph.",
    ]);
  });

  it("keeps More information closed until it is asked for, then shows every section in order", async () => {
    const user = userEvent.setup();
    const { container } = render(<ConsentTextView text={text} />);
    const trigger = screen.getByRole("button", { name: "More information" });
    expect(trigger).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("First detail.")).not.toBeInTheDocument();

    await user.click(trigger);

    expect(screen.getAllByRole("heading", { level: 4 }).map((heading) => heading.textContent)).toEqual([
      "First heading",
      "Second heading",
    ]);
    inOrder(["Third paragraph.", "First heading", "First detail.", "Second heading", "Second detail."], container);
  });

  it("shows no own-sessions block and no checkbox without one", () => {
    render(<ConsentTextView text={text} />);
    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
  });

  it("shows the block after the text, in order, with the CLI's name in front of each reason", () => {
    const { container } = render(<View />);
    expect(screen.getByRole("heading", { name: "A made-up question?", level: 3 })).toBeInTheDocument();
    expect(screen.getByRole("note")).toHaveTextContent("A made-up warning.");
    expect(screen.getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "Claude Code: Another owner.",
      "Copilot CLI: Unknown owner.",
    ]);
    inOrder(
      [
        "Third paragraph.",
        "A made-up question?",
        "A made-up warning.",
        "Another owner.",
        "Unknown owner.",
        "A made-up confirmation.",
        "A made-up consequence.",
        "A made-up record.",
      ],
      container,
    );
  });

  it("has one box for every folder, unticked, described by the consequence and the record", () => {
    render(<View />);
    const box = screen.getByRole("checkbox", { name: "A made-up confirmation." });
    expect(screen.getAllByRole("checkbox")).toHaveLength(1);
    expect(box).not.toBeChecked();
    expect(box).toHaveAccessibleDescription("A made-up consequence. A made-up record.");
  });

  it("reports a tick and an untick to the caller", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<View onChange={onChange} />);
    const box = screen.getByRole("checkbox");

    await user.click(box);
    expect(box).toBeChecked();
    await user.click(box);
    expect(box).not.toBeChecked();

    expect(onChange.mock.calls).toEqual([[true], [false]]);
  });

  it("says at the box that it must be ticked, only when the caller asks for it", () => {
    const value = { ...ownSessions, confirmed: false, onConfirmedChange: () => {} };
    const { rerender } = render(<ConsentTextView text={text} ownSessions={value} />);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    rerender(<ConsentTextView text={text} ownSessions={{ ...value, confirmRequired: true }} />);

    const box = screen.getByRole("checkbox");
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Tick this box only if it is true. Without it, no new usage history is stored.",
    );
    expect(box).toHaveAttribute("aria-invalid", "true");
    expect(box).toHaveAccessibleDescription(
      "Tick this box only if it is true. Without it, no new usage history is stored. A made-up consequence. A made-up record.",
    );
  });

  it.each(["not-local", "not-fully-qualified"])("never puts the %s reason beside the box", (kind) => {
    render(
      <View
        value={{
          ...ownSessions,
          raised: [...ownSessions.raised, { source: "claude", kind, reason: "Cannot be checked." }],
        }}
      />,
    );
    expect(screen.queryByText(/Cannot be checked\./)).not.toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(2);
  });

  it("shows a source it has no name for as it is, and no list without a reason", () => {
    const { rerender } = render(
      <ConsentTextView
        text={text}
        ownSessions={{
          block: ownSessions.block,
          raised: [{ source: "other-cli", kind: "other-owner", reason: "Another owner." }],
          confirmed: false,
          onConfirmedChange: () => {},
        }}
      />,
    );
    expect(screen.getByRole("listitem")).toHaveTextContent("other-cli: Another owner.");

    rerender(
      <ConsentTextView
        text={text}
        ownSessions={{ block: ownSessions.block, raised: [], confirmed: false, onConfirmedChange: () => {} }}
      />,
    );
    expect(screen.queryByRole("list")).not.toBeInTheDocument();
  });
});
