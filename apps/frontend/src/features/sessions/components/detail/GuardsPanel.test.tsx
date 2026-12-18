import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import type { SessionDetail } from "../../schemas";
import { GuardsPanel } from "./GuardsPanel";

type Split = { person: number; automatic: number; notRecorded: number };

/** Guards with a permission denial count; `split` undefined leaves the key out, like an old payload. */
const guardsWith = (denials: number, split: Split | null | undefined): SessionDetail["guards"] => {
  const guards: SessionDetail["guards"] = {
    ...makeDetail().guards,
    total: denials,
    blockedHooks: 0,
    hookFailures: 0,
    permissionDenials: denials,
    items: denials > 0 ? [{ kind: "permissionDenial", name: "powershell", count: denials }] : [],
  };
  delete guards.permissionDenialsByDecider;
  if (split !== undefined) guards.permissionDenialsByDecider = split;
  return guards;
};

const HEADING = "Permission denials by who decided";
const NOT_AVAILABLE = "Who decided is not available for this CLI.";

const heading = () => screen.queryByRole("heading", { name: HEADING });

/** The text of the cell right of the cell whose text is exactly `label`, or null when there is no such row. */
const countOf = (label: string) => {
  const cell = screen.queryAllByRole("cell").find((c) => c.textContent === label);
  return cell?.nextElementSibling?.textContent ?? null;
};

describe("GuardsPanel permission denials by who decided", () => {
  it("shows the heading and a row per decider for a Copilot session with denials", () => {
    render(<GuardsPanel guards={guardsWith(3, { person: 1, automatic: 1, notRecorded: 1 })} />);

    expect(heading()).not.toBeNull();
    expect(countOf("By a person")).toBe("1");
    expect(countOf("Automatic")).toBe("1");
    expect(countOf("Not recorded")).toBe("1");
  });

  it("says who decided is not available for a null split, and shows no decider rows", () => {
    render(<GuardsPanel guards={guardsWith(2, null)} />);

    expect(screen.queryByText(NOT_AVAILABLE)).not.toBeNull();
    expect(countOf("By a person")).toBeNull();
  });

  it("shows no heading for a session without denials", () => {
    render(<GuardsPanel guards={guardsWith(0, { person: 0, automatic: 0, notRecorded: 0 })} />);

    expect(heading()).toBeNull();
  });

  it("shows a zero as a real count", () => {
    render(<GuardsPanel guards={guardsWith(2, { person: 0, automatic: 2, notRecorded: 0 })} />);

    expect(countOf("By a person")).toBe("0");
    expect(countOf("Automatic")).toBe("2");
  });

  it("renders the not-available line for an old payload without the key, and does not throw", () => {
    render(<GuardsPanel guards={guardsWith(2, undefined)} />);

    expect(screen.queryByText(NOT_AVAILABLE)).not.toBeNull();
  });

  it("shows no heading and no rows without denials, also when another guard makes the card show its content", () => {
    const guards = { ...guardsWith(0, { person: 0, automatic: 0, notRecorded: 0 }), total: 1, blockedHooks: 1 };
    render(<GuardsPanel guards={{ ...guards, items: [{ kind: "blockedHook", name: "no-secrets", count: 1 }] }} />);

    expect(screen.queryByText("no-secrets")).not.toBeNull();
    expect(heading()).toBeNull();
    expect(countOf("By a person")).toBeNull();
  });

  describe("accessible name of the card (its content is inside a role=img wrapper)", () => {
    const nameOf = () => screen.getByRole("img", { name: /^Guards\./ }).getAttribute("aria-label");

    it("says who decided for a Copilot split", () => {
      render(<GuardsPanel guards={guardsWith(3, { person: 1, automatic: 1, notRecorded: 1 })} />);

      expect(nameOf()).toBe(
        "Guards. Permission denied 3. Permission denials by who decided: 1 by a person, 1 automatic, 1 not recorded",
      );
    });

    it("says that who decided is not available when the split is null", () => {
      render(<GuardsPanel guards={guardsWith(2, null)} />);

      expect(nameOf()).toBe(
        "Guards. Permission denied 2. Permission denials by who decided: not available for this CLI",
      );
    });

    it("does not mention who decided without denials", () => {
      const guards = { ...guardsWith(0, { person: 0, automatic: 0, notRecorded: 0 }), total: 1, blockedHooks: 1 };
      render(<GuardsPanel guards={{ ...guards, items: [{ kind: "blockedHook", name: "no-secrets", count: 1 }] }} />);

      expect(nameOf()).toBe("Guards. Blocked by hook 1");
    });
  });
});
