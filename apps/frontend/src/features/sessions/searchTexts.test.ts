import { beforeEach, describe, expect, it } from "vitest";
import { forgetSearches, keepSearch, searchText } from "./searchTexts";

describe("searchTexts", () => {
  beforeEach(() => forgetSearches());

  it("gives the text of a key back, however many searches came after it", () => {
    const first = keepSearch("made-up client");
    for (let i = 0; i < 100; i += 1) keepSearch(`later ${i}`);
    expect(searchText(first)).toBe("made-up client");
  });

  it("gives the same text another key each time, one that does not hold the text", () => {
    const first = keepSearch("zebrafish");
    const second = keepSearch("zebrafish");
    expect(first).not.toBe(second);
    expect(first).not.toContain("zebrafish");
    expect(searchText(second)).toBe("zebrafish");
  });

  it("gives an empty search no key", () => {
    expect(keepSearch("")).toBeUndefined();
  });

  it("gives no text for a key it does not know, or no key", () => {
    keepSearch("zebrafish");
    expect(searchText("6f9619ff-8b86-4d01-b42d-00c04fc964ff")).toBe("");
    expect(searchText(undefined)).toBe("");
  });

  it("forgets everything, as a reload does", () => {
    const key = keepSearch("zebrafish");
    forgetSearches();
    expect(searchText(key)).toBe("");
  });
});
