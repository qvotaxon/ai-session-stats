import { CalendarOff, CircleSlash } from "lucide-react";
import { useEffect, useState, type ReactNode } from "react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { ClearOutcome, ClearPendingNotice } from "@/features/usage-history/components/ClearPendingNotice";
import { useUsageHistoryConsent } from "@/features/usage-history/api";
import { lostRecordNotice } from "@/features/usage-history/cardRules";
import { useClearRetry } from "@/features/usage-history/useClearRetry";
import { EmptyLine } from "@/features/working-style/components/EmptyLine";
import { cn } from "@/lib/utils";
import { useKeptLists, useTrends, type SourceId, type TrendsData, type TrendsParams } from "../api";
import { crossesYear, formatDay, pageState, parseDay, SOURCE_NAMES, SOURCES } from "../figures";
import { rangeFrom, type TrendsSearch } from "../searchParams";
import { TREND_CARD_INFO, type TrendCardId } from "../trendInfo";
import { NamesCard } from "./NamesCard";
import { SettingsLink } from "./SettingsLink";
import { TrendCard } from "./TrendCard";
import { TrendsFilters } from "./TrendsFilters";

export const WAITING_POLL_MS = 15_000;
export const WAITING_LIMIT_MS = 600_000;

const CARDS = Object.keys(TREND_CARD_INFO) as TrendCardId[];

/** What stands in place of the figures: one card with one neutral line. */
const Instead = ({ title, children }: { title: string; children?: ReactNode }) => (
  <Card>
    <CardContent className="space-y-1 text-center">
      <EmptyLine icon={CircleSlash} title={title} />
      {children && <p className="text-xs text-muted-foreground">{children}</p>}
    </CardContent>
  </Card>
);

/** Off says nothing about stored data by itself, so data that no permission on record covers is said. */
const Off = () => {
  const stored = lostRecordNotice(useUsageHistoryConsent().data)?.kind === "usage-history";
  return (
    <Instead title="Usage history is off, so no trends are shown.">
      {stored && <span className="block">Usage history is still stored. Settings has the choices.</span>}
      <SettingsLink hash="usage-history" />
    </Instead>
  );
};

/** The lines that stand above the cards, in a fixed order; each one that applies shows. */
const notes = (data: TrendsData, search: TrendsSearch, shown: readonly SourceId[], withYear: boolean): string[] => {
  const lines: string[] = [];
  const day = (text: string) => formatDay(parseDay(text), withYear);
  const sources = data.sources.filter((source) => shown.includes(source.source));

  if (data.usageHistory === "new-text-pending") {
    lines.push("No new history is kept until you answer in Settings.");
  }
  if (data.usageHistory === "new-text-declined") {
    lines.push("You did not accept the changed text, so no new history is kept. Settings has the choices.");
  }
  if (data.usageHistory === "given" && data.heldSessions === undefined) {
    lines.push(
      "Session Insights has not finished reading your sessions since it started, so these figures can be incomplete.",
    );
  }
  if (data.heldSessions === 1) {
    lines.push(
      "1 session is no longer updated, so that none of its usage is counted twice. Its figures up to its last update are kept.",
    );
  } else if (data.heldSessions !== undefined && data.heldSessions > 1) {
    lines.push(
      `${data.heldSessions} sessions are no longer updated, so that none of their usage is counted twice. Their figures up to their last update are kept.`,
    );
  }
  if (search.project) {
    for (const source of sources) {
      for (const range of source.otherProjectKeys) {
        lines.push(
          `From ${day(range.from)} to ${day(range.to)}, ${SOURCE_NAMES[source.source]} history is stored under another project key, so it is not known which of it belongs to this project.`,
        );
      }
    }
  }
  if (search.source === "both" && data.sources.length === 1) {
    const missing = SOURCES.find((source) => source !== data.sources[0].source)!;
    lines.push(`No stored ${SOURCE_NAMES[missing]} sessions${search.project ? " for this project" : ""}.`);
  }
  for (const source of sources) {
    lines.push(
      `${SOURCE_NAMES[source.source]} history starts on ${day(source.historyFrom)}. Earlier sessions are not in it.`,
    );
  }
  return lines;
};

const Figures = ({ data, search, params }: { data: TrendsData; search: TrendsSearch; params: TrendsParams }) => {
  const chosen: readonly SourceId[] = search.source === "both" ? SOURCES : [search.source];
  const present = chosen.filter((id) => data.sources.some((source) => source.source === id));
  // With Both and one source without history, the other is shown as if it was chosen alone.
  const shown = search.source === "both" && present.length === 1 ? present : chosen;
  const withYear = crossesYear(data.sources.filter((source) => shown.includes(source.source)));

  return (
    <>
      <div className="space-y-0.5 text-xs text-muted-foreground" data-slot="trend-notes">
        {notes(data, search, shown, withYear).map((line) => (
          <p key={line}>{line}</p>
        ))}
      </div>
      <div className={cn("grid gap-3", shown.length === 1 && "lg:grid-cols-2")}>
        {CARDS.map((id) =>
          id === "names" ? (
            <NamesCard key={id} params={params} shown={shown} />
          ) : (
            <TrendCard
              key={id}
              id={id}
              shown={shown}
              sources={data.sources}
              withYear={withYear}
              className={cn(shown.length === 1 && id === "tokens" && "lg:col-span-2")}
            />
          ),
        )}
      </div>
    </>
  );
};

/**
 * The Trends view (#70): the filters, the states that stand in place of the figures, and the cards. It takes the
 * filters as properties; `TrendsPage` connects them to the URL.
 */
export const TrendsView = ({
  search,
  onSearchChange,
}: {
  search: TrendsSearch;
  onSearchChange: (search: TrendsSearch) => void;
}) => {
  const from = rangeFrom(search.range, new Date());
  const params = { ...(from && { from }), ...(search.project && { project: search.project }) };

  // The first figures can take a while after consent: the page asks again, for a limited time.
  const [gaveUp, setGaveUp] = useState(false);
  const query = useTrends(params, (data) =>
    !gaveUp && data && pageState(data) === "waiting" ? WAITING_POLL_MS : false,
  );
  const { data, error } = query;
  const state = data && pageState(data);
  const waiting = state === "waiting";
  useEffect(() => {
    if (!waiting) return;
    const timer = setTimeout(() => setGaveUp(true), WAITING_LIMIT_MS);
    return () => clearTimeout(timer);
  }, [waiting]);

  // The filter bar stays while another choice loads, so focus is not lost. An answer without figures empties the kept
  // lists, and so does a reset (see `useKeptLists`).
  const [kept, keep] = useKeptLists();
  useEffect(() => {
    if (!data) return;
    keep(
      pageState(data) === "figures"
        ? { projects: data.projects, sessionsWithoutProjectName: data.sessionsWithoutProjectName }
        : null,
    );
  }, [data, keep]);
  const lists = data ? (state === "figures" ? data : null) : kept;

  const clearRetry = useClearRetry();

  const body = () => {
    // An error replaces the figures, also after an earlier good answer.
    if (error) {
      return <QueryErrorAlert title="Trends could not load" error={error} onRetry={() => void query.refetch()} />;
    }
    if (!data) {
      return (
        <div className="grid gap-3" data-slot="trends-loading">
          {CARDS.map((id) => (
            <Skeleton key={id} className="h-40 w-full" />
          ))}
        </div>
      );
    }
    switch (pageState(data)) {
      case "clearPending":
        return <ClearPendingNotice retry={clearRetry} />;
      case "off":
        return <Off />;
      case "noRecord":
        return (
          <Instead title="The record of your permission cannot be found or read, so no history is shown.">
            <SettingsLink hash="usage-history" />
          </Instead>
        );
      case "stopped":
        return (
          <Instead title="Trends does not use the stored history, because your withdrawal is not saved.">
            <SettingsLink hash="usage-history" />
          </Instead>
        );
      case "storeUnreadable":
        return (
          <Instead title="Usage history cannot be updated because one of its files cannot be read. Nothing was deleted." />
        );
      case "waiting":
        return (
          <Instead title="No figures yet. They appear here after your sessions have been read.">
            {gaveUp && "If this stays, look at Usage history in Settings, or restart Session Insights."}
          </Instead>
        );
      case "empty":
        return (
          <Card>
            <CardContent>
              <EmptyLine icon={CalendarOff} title="No figures yet." />
            </CardContent>
          </Card>
        );
      case "figures":
        return <Figures data={data} search={search} params={params} />;
    }
  };

  return (
    <div className="space-y-3">
      <PageHeader title="Trends" description="Weekly figures from your stored usage history." />
      {lists && <TrendsFilters search={search} onSearchChange={onSearchChange} lists={lists} />}
      <ClearOutcome
        retry={clearRetry}
        notice={error ? "gone" : !data ? "loading" : state === "clearPending" ? "shown" : "gone"}
        historyKept={data?.usageHistory === "given"}
      />
      {body()}
    </div>
  );
};
