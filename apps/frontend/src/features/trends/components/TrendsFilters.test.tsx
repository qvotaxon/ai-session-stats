import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { DEFAULT_TRENDS_SEARCH } from "../searchParams";
import { answer } from "../testData";
import { TrendsFilters } from "./TrendsFilters";

describe("TrendsFilters", () => {
  // A session folder can lead to a network share, so the note names no place for the transcripts (#708).
  it("render_SessionsWithoutProjectName_SaysWhereNamesComeFromWithoutNamingAPlace", () => {
    render(
      <TrendsFilters
        search={DEFAULT_TRENDS_SEARCH}
        onSearchChange={() => {}}
        lists={answer({ sessionsWithoutProjectName: [{ source: "claude", sessions: 2 }] })}
      />,
    );

    const note = screen.getByText(/^Sessions without a known project name/);

    expect(note).toHaveTextContent(
      /^Sessions without a known project name: Claude 2\. They count under All projects\. Project names come from your transcripts and are not stored\.$/,
    );
  });
});
