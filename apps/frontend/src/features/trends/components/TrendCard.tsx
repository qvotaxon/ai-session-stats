import {
  Bot,
  CalendarDays,
  CalendarOff,
  Cpu,
  Layers,
  ShieldCheck,
  Webhook,
  Wrench,
  type LucideIcon,
} from "lucide-react";
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { EmptyLine } from "@/features/working-style/components/EmptyLine";
import { cn } from "@/lib/utils";
import type { SourceId, TrendSource } from "../api";
import { buildCard, hasStoredWeek, SOURCE_NAMES } from "../figures";
import { TREND_CARD_INFO, type ChartCardId } from "../trendInfo";
import { FiguresTable } from "./FiguresTable";
import { WeekChart } from "./WeekChart";

const ICONS: Record<ChartCardId, LucideIcon> = {
  tokens: Layers,
  models: Cpu,
  sessions: CalendarDays,
  tools: Wrench,
  hooks: Webhook,
  skills: Bot,
  harness: ShieldCheck,
};

const SourceBlock = ({
  id,
  sourceId,
  source,
  withYear,
}: {
  id: ChartCardId;
  sourceId: SourceId;
  source: TrendSource | undefined;
  withYear: boolean;
}) => {
  const name = SOURCE_NAMES[sourceId];
  const card = hasStoredWeek(source) ? buildCard(id, source, withYear) : null;

  return (
    <section className="min-w-0 space-y-2" aria-label={name} data-source={sourceId}>
      <h3 className="text-xs font-semibold text-subtle-foreground">{name}</h3>
      {card === null ? (
        <EmptyLine icon={CalendarOff} title={`No stored ${name} sessions in this period.`} />
      ) : (
        <>
          {card.charts.map((chart) =>
            chart.emptyReason === null ? (
              <WeekChart key={chart.id} chart={chart} />
            ) : (
              <EmptyLine key={chart.id} icon={CalendarOff} title={chart.emptyReason} />
            ),
          )}
          <FiguresTable caption={`${TREND_CARD_INFO[id].title} per week, ${name}`} table={card.table} />
        </>
      )}
    </section>
  );
};

/** One card of the Trends page: a chart and a table per shown source. The sources are never mixed in one chart. */
export const TrendCard = ({
  id,
  shown,
  sources,
  withYear,
  className,
}: {
  id: ChartCardId;
  shown: readonly SourceId[];
  sources: readonly TrendSource[];
  withYear: boolean;
  className?: string;
}) => {
  const info = TREND_CARD_INFO[id];

  return (
    <Card className={className} data-slot="trend-card" data-card={id}>
      <CardHeader>
        <CardTitle>
          <h2>{info.title}</h2>
        </CardTitle>
        <CardAction>
          <InfoDialog label={info.title} info={info} icon={ICONS[id]} />
        </CardAction>
      </CardHeader>
      <CardContent className="space-y-3">
        <div className={cn("grid gap-4", shown.length > 1 && "lg:grid-cols-2")}>
          {shown.map((sourceId) => (
            <SourceBlock
              key={sourceId}
              id={id}
              sourceId={sourceId}
              source={sources.find((source) => source.source === sourceId)}
              withYear={withYear}
            />
          ))}
        </div>
        <p className="text-xs text-muted-foreground">{info.cardLine}</p>
      </CardContent>
    </Card>
  );
};
