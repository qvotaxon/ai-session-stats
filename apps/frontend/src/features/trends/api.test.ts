import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "@/infrastructure/api";
import { namesSchema, trendsApi, trendsSchema } from "./api";
import { answer, namesAnswer, source, week } from "./testData";

describe("trendsSchema", () => {
  it("parse_FullAnswerWithoutHeldSessions_Accepts", () => {
    expect(trendsSchema.parse(answer())).toEqual(answer());
  });

  it("parse_NullFigures_StayNull", () => {
    const parsed = trendsSchema.parse(answer({ sources: [source([week({ toolCalls: null })])] }));
    expect(parsed.sources[0].weeks[0].toolCalls).toBeNull();
  });

  it.each(["sessions", "inputTokens", "toolCalls", "harnessSessions"] as const)("parse_Missing_%s_Refuses", (field) => {
    const incomplete: Record<string, unknown> = { ...week() };
    delete incomplete[field];
    const data = { ...answer(), sources: [{ ...source([]), weeks: [incomplete] }] };
    expect(trendsSchema.safeParse(data).success).toBe(false);
  });

  it.each(["hooks", "hookFailures"] as const)("parse_MissingHookFigure_%s_Refuses", (field) => {
    const incomplete: Record<string, unknown> = { ...week() };
    delete incomplete[field];
    const data = { ...answer(), sources: [{ ...source([]), weeks: [incomplete] }] };
    expect(trendsSchema.safeParse(data).success).toBe(false);
  });

  it("parse_UnknownConsentState_Refuses", () => {
    expect(trendsSchema.safeParse({ ...answer(), usageHistory: "maybe" }).success).toBe(false);
  });
});

describe("namesSchema", () => {
  it("parse_FullAnswer_AcceptsAndKeepsEveryNull", () => {
    expect(namesSchema.parse(namesAnswer())).toEqual(namesAnswer());
  });

  it.each(["usageHistory", "agentNames", "clearPending", "storeUnreadable", "sources"] as const)(
    "parse_Missing_%s_Refuses",
    (field) => {
      const incomplete: Record<string, unknown> = { ...namesAnswer() };
      delete incomplete[field];
      expect(namesSchema.safeParse(incomplete).success).toBe(false);
    },
  );

  it.each([
    [{ kind: "skill", names: [] }],
    [{ kind: "skill", invocations: 1 }],
    [{ kind: "skill", invocations: 1, names: [{ name: "a", invocations: 1 }] }],
    [{ kind: "agent", invocations: 1, names: [] }],
  ])("parse_IncompleteKind_%o_Refuses", (kind) => {
    const data = { ...namesAnswer(), sources: [{ source: "claude", sessions: 1, kinds: [kind] }] };
    expect(namesSchema.safeParse(data).success).toBe(false);
  });
});

describe("trendsApi.names", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("names_Params_AsksTheNamesPathWithThem", async () => {
    const get = vi.spyOn(apiClient, "get").mockResolvedValue({ data: namesAnswer() });
    const params = { from: "2026-09-28", project: "a".repeat(64) };

    await expect(trendsApi.names(params)).resolves.toEqual(namesAnswer());

    expect(get).toHaveBeenCalledWith("/trends/names", { params, signal: undefined });
  });
});
