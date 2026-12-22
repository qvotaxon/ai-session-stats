import { Link } from "@tanstack/react-router";
import { CalendarOff, CircleSlash, TriangleAlert } from "lucide-react";
import { useEffect, useState, type ReactNode } from "react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { EmptyLine } from "@/features/working-style/components/EmptyLine";
import { cn } from "@/lib/utils";
import { useTrends, type SourceId, type TrendsData } from "../api";
import { crossesYear, formatDay, pageState, parseDay, SOURCE_NAMES, SOURCES } from "../figures";
import { rangeFrom, type TrendsSearch } from "../searchParams";
import { TREND_CARD_INFO, type TrendCardId } from "../trendInfo";
import { TrendCard } from "./TrendCard";
import { TrendsFilters, type ProjectLists } from "./TrendsFilters";

export const WAITING_POLL_MS = 15_000;
export const WAITING_LIMIT_MS = 600_000;

const CARDS = Object.keys(TREND_CARD_INFO) as TrendCardId[];

const SettingsLink = () => (
  <Link to="/settings" className="text-brand underline-offset-4 hover:underline">
    Open Settings
  </Link>
);

/** What stands in place of the figures: one card with one neutral line. */
const Instead = ({ title, children }: { title: string; children?: ReactNode }) => (
  <Card>
    <CardContent className="space-y-1 text-center">
      <EmptyLine icon={CircleSlash} title={title} />
      {children && <p className="text-xs text-muted-foreground">{children}</p>}
    </CardContent>
  </Card>
);

/** The lines that stand above the cards, in a fixed order; each one that applies shows. */
const notes = (data: TrendsData, search: TrendsSearch, shown: readonly SourceId[], withYear: boolean): string[] => {
  const lines: string[] = [];
  const day = (text: string) => formatDay(parseDay(text), withYear);
  const sources = data.sources.filter((source) => shown.includes(source.source));

  if (data.usageHistory === "new-text-pending" || data.usageHistory === "new-text-declined") {
    lines.push("No new history is kept until you answer in Settings.");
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

const Figures = ({ data, search }: { data: TrendsData; search: TrendsSearch }) => {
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
        {CARDS.map((id) => (
          <TrendCard
            key={id}
            id={id}
            shown={shown}
            sources={data.sources}
            withYear={withYear}
            className={cn(shown.length === 1 && id === "tokens" && "lg:col-span-2")}
          />
        ))}
      </div>
    </>
  );
};

/**
 * The Trends view (#70): the filters, the states that stand in place of the figures, and the cards. It takes the
 * filters as properties; the page that connects them to the URL comes with the route.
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
  const paramsKey = `${from ?? ""}|${search.project ?? ""}`;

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

  // The filter bar stays while another choice loads, so focus is not lost. The kept lists hold folder names, so an
  // answer without figures empties them, and a reset of the same request does not show them again.
  const [kept, setKept] = useState<(ProjectLists & { key: string }) | null>(null);
  if (data) {
    if (state !== "figures") {
      if (kept !== null) setKept(null);
    } else if (kept?.projects !== data.projects || kept.key !== paramsKey) {
      setKept({ key: paramsKey, projects: data.projects, sessionsWithoutProjectName: data.sessionsWithoutProjectName });
    }
  }
  const lists = data ? (state === "figures" ? data : null) : kept && (kept.key !== paramsKey || error) ? kept : null;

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
        return (
          <Alert variant="warning">
            <TriangleAlert aria-hidden="true" />
            <AlertDescription>
              <p>
                The Clear is not finished, so no figures are shown. A file could not be changed or deleted; another
                program may have it open.
              </p>
            </AlertDescription>
          </Alert>
        );
      case "off":
        return (
          <Instead title="Usage history is off, so no trends are shown.">
            <SettingsLink />
          </Instead>
        );
      case "noRecord":
        return (
          <Instead title="The record of your permission cannot be found or read, so no history is shown.">
            <SettingsLink />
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
        return <Figures data={data} search={search} />;
    }
  };

  return (
    <div className="space-y-3">
      <PageHeader title="Trends" description="Weekly figures from the usage history kept on this computer." />
      {lists && <TrendsFilters search={search} onSearchChange={onSearchChange} lists={lists} />}
      {body()}
    </div>
  );
};
