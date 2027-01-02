import { useQueryClient } from "@tanstack/react-query";
import { CalendarOff, CircleSlash, Tags } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Button } from "@/components/ui/button";
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCaption, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyLine } from "@/features/working-style/components/EmptyLine";
import { formatNumber } from "@/features/working-style/format";
import { cn } from "@/lib/utils";
import { trendsKey, useTrendNames, type NameKind, type NameSource, type SourceId, type TrendsParams } from "../api";
import { coverageLine, namesState, ofSessions, SOURCE_NAMES } from "../figures";
import { TREND_CARD_INFO } from "../trendInfo";
import { SettingsLink } from "./SettingsLink";

const HEADINGS: Record<NameKind["kind"], string> = { skill: "Skills", subagent: "Subagents", plugin: "Plugins" };

const Line = ({ children }: { children: string }) => <p className="text-xs text-muted-foreground">{children}</p>;

const KindNames = ({ kind, source }: { kind: NameKind; source: NameSource }) => {
  const sourceName = SOURCE_NAMES[source.source];
  const heading = HEADINGS[kind.kind];
  const coverage = coverageLine(kind);

  return (
    <div className="space-y-1">
      <h4 className="text-xs font-medium">{heading}</h4>
      {coverage && <Line>{coverage}</Line>}
      {kind.names === null ? (
        <Line>{`Not available for ${sourceName}.`}</Line>
      ) : kind.names.length === 0 ? (
        // With invocations but no name, the coverage line says it: "none" would not be true.
        !coverage && <Line>{`No ${kind.kind} names stored for this period.`}</Line>
      ) : (
        <Table className="tabular-nums">
          <TableCaption className="sr-only">{`${heading} by name, ${sourceName}`}</TableCaption>
          <TableHeader>
            <TableRow>
              <TableHead scope="col">Name</TableHead>
              <TableHead scope="col" className="text-right">
                Invocations
              </TableHead>
              <TableHead scope="col" className="text-right">
                Sessions
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {kind.names.map((row) => (
              <TableRow key={row.name ?? ""}>
                <TableHead scope="row" className="whitespace-normal wrap-anywhere">
                  {row.name ?? "Name not recorded"}
                </TableHead>
                <TableCell className="text-right">{formatNumber(row.invocations)}</TableCell>
                <TableCell className="text-right">{ofSessions(row.sessions, source.sessions)}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </div>
  );
};

const SourceNames = ({ sourceId, source }: { sourceId: SourceId; source: NameSource | undefined }) => {
  const name = SOURCE_NAMES[sourceId];

  return (
    <section className="min-w-0 space-y-2" aria-label={name} data-source={sourceId}>
      <h3 className="text-xs font-semibold text-subtle-foreground">{name}</h3>
      {source ? (
        source.kinds.map((kind) => <KindNames key={kind.kind} kind={kind} source={source} />)
      ) : (
        <EmptyLine icon={CalendarOff} title={`No stored ${name} sessions in this period.`} />
      )}
    </section>
  );
};

const Names = ({ params, shown }: { params: TrendsParams; shown: readonly SourceId[] }) => {
  const queryClient = useQueryClient();
  const { data, error, refetch } = useTrendNames(params);

  // An error replaces the names, also after an earlier good answer.
  if (error) {
    return <QueryErrorAlert title="Names could not load" error={error} onRetry={() => void refetch()} />;
  }
  if (!data) return <Skeleton className="h-24 w-full" data-slot="names-loading" />;

  switch (namesState(data)) {
    case "stopped":
      return (
        <p className="text-xs text-muted-foreground">
          Trends does not use the stored names, because your withdrawal for names is not saved.{" "}
          <SettingsLink hash="usage-history" />
        </p>
      );
    case "unavailable":
      // The figures were visible, so something changed between the two requests: both are asked again.
      return (
        <div className="flex flex-col items-center gap-1">
          <EmptyLine icon={CircleSlash} title="Names cannot be shown now." />
          <Button variant="outline" size="sm" onClick={() => void queryClient.resetQueries({ queryKey: trendsKey })}>
            Try again
          </Button>
        </div>
      );
    case "off":
      return (
        <p className="text-xs text-muted-foreground">
          Names are not shown, because keeping names is off. <SettingsLink hash="usage-history" />
        </p>
      );
    case "names":
      return (
        <div className={cn("grid gap-4", shown.length > 1 && "lg:grid-cols-2")}>
          {shown.map((sourceId) => (
            <SourceNames key={sourceId} sourceId={sourceId} source={data.sources.find((s) => s.source === sourceId)} />
          ))}
        </div>
      );
  }
};

/** The names card (#640): a table per kind and shown source, no chart. It asks for itself, so the others never wait. */
export const NamesCard = ({ params, shown }: { params: TrendsParams; shown: readonly SourceId[] }) => {
  const info = TREND_CARD_INFO.names;

  return (
    <Card data-slot="names-card">
      <CardHeader>
        <CardTitle>
          <h2>{info.title}</h2>
        </CardTitle>
        <CardAction>
          <InfoDialog label={info.title} info={info} icon={Tags} />
        </CardAction>
      </CardHeader>
      <CardContent className="space-y-3">
        <Names params={params} shown={shown} />
        <p className="text-xs text-muted-foreground">{info.cardLine}</p>
      </CardContent>
    </Card>
  );
};
