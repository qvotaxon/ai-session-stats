import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import type { SessionDetail } from "../../schemas";
import { KpiGrid } from "./KpiGrid";

type Split = { person: number; automatic: number; notRecorded: number };

/** A session with a permission denial count; `split` undefined leaves the key out, like an old payload. */
const sessionWith = (denials: number, split: Split | null | undefined): SessionDetail => {
  const detail = makeDetail();
  const guards: SessionDetail["guards"] = { ...detail.guards, total: denials, permissionDenials: denials };
  delete guards.permissionDenialsByDecider;
  if (split !== undefined) guards.permissionDenialsByDecider = split;
  return { ...detail, guards };
};

const grid = () => screen.getByLabelText("Key metrics");

const labels = () => Array.from(grid().querySelectorAll("dt")).map((dt) => dt.textContent);

/** The value and the hint of the tile whose label is exactly `label`, or nulls when there is no such tile. */
const tile = (label: string) => {
  const dt = Array.from(grid().querySelectorAll("dt")).find((d) => d.textContent === label);
  return {
    value: dt?.nextElementSibling?.textContent ?? null,
    hint: dt?.parentElement?.querySelector("p")?.textContent ?? null,
  };
};

describe("KpiGrid permission denials tile", () => {
  it("shows the split in the hint, and leaves the Guards hint as it is", () => {
    render(<KpiGrid session={sessionWith(4, { person: 2, automatic: 1, notRecorded: 1 })} />);

    expect(tile("Permission denials")).toEqual({ value: "4", hint: "2 by a person · 1 automatic · 1 not recorded" });
    expect(tile("Guards").hint).toBe("1 blocked · 4 denied");
  });

  it("keeps the zero parts of the split", () => {
    render(<KpiGrid session={sessionWith(4, { person: 0, automatic: 0, notRecorded: 4 })} />);

    expect(tile("Permission denials").hint).toBe("0 by a person · 0 automatic · 4 not recorded");
  });

  it("says who decided is not available for a null split", () => {
    render(<KpiGrid session={sessionWith(2, null)} />);

    expect(tile("Permission denials")).toEqual({ value: "2", hint: "Who decided: not available for this CLI" });
  });

  it("says who decided is not available for an old payload without the key", () => {
    render(<KpiGrid session={sessionWith(2, undefined)} />);

    expect(tile("Permission denials")).toEqual({ value: "2", hint: "Who decided: not available for this CLI" });
  });

  it("shows the tile at zero denials with a plain hint, never the split", () => {
    render(<KpiGrid session={sessionWith(0, { person: 0, automatic: 0, notRecorded: 0 })} />);

    expect(tile("Permission denials")).toEqual({ value: "0", hint: "No permission denials" });
    expect(within(grid()).queryByText(/by a person/)).toBeNull();
  });

  it("says no permission denials, not not available, for a Claude session at zero", () => {
    render(<KpiGrid session={sessionWith(0, null)} />);

    expect(tile("Permission denials").hint).toBe("No permission denials");
  });

  it("puts the tile directly after Assistant turns", () => {
    render(<KpiGrid session={sessionWith(1, { person: 1, automatic: 0, notRecorded: 0 })} />);

    const order = labels();
    expect(order[order.indexOf("Assistant turns") + 1]).toBe("Permission denials");
  });

  it("keeps API time directly after the tile", () => {
    render(<KpiGrid session={sessionWith(1, { person: 1, automatic: 0, notRecorded: 0 })} />);

    const order = labels();
    const at = order.indexOf("Assistant turns");
    expect(order.slice(at, at + 3)).toEqual(["Assistant turns", "Permission denials", "API time"]);
  });
});
