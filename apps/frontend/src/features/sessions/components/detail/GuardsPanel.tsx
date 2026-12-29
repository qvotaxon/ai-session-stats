import { useId } from "react";
import { Cell, Pie, PieChart } from "recharts";
import { Badge } from "@/components/ui/badge";
import {
  ChartContainer,
  ChartLegend,
  ChartLegendContent,
  ChartTooltip,
  ChartTooltipContent,
  type ChartConfig,
} from "@/components/ui/chart";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatInteger } from "@/lib/format";
import type { SessionDetail } from "../../schemas";
import { ChartCard } from "./ChartCard";
import { ChartFigures } from "./ChartFigures";

const config = {
  blockedHook: { label: "Blocked by hook", color: "var(--chart-3)" },
  permissionDenial: { label: "Permission denied", color: "var(--chart-4)" },
  hookFailure: { label: "Hook failed", color: "var(--chart-failed)" },
} satisfies ChartConfig;

type Kind = keyof typeof config;

const PermissionDenialsByDecider = ({ guards }: { guards: SessionDetail["guards"] }) => {
  const headingId = useId();
  const split = guards.permissionDenialsByDecider;
  const rows = split
    ? [
        { label: "By a person", value: split.person },
        { label: "Automatic", value: split.automatic },
        { label: "Not recorded", value: split.notRecorded },
      ]
    : [];

  return (
    <section aria-labelledby={headingId} className="mt-4 space-y-2">
      <h4 id={headingId} className="text-sm font-medium">
        Permission denials by who decided
      </h4>
      {split ? (
        <>
          <div className="rounded-md border">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Decided by</TableHead>
                  <TableHead className="text-right">Denials</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {rows.map((row) => (
                  <TableRow key={row.label}>
                    <TableCell>{row.label}</TableCell>
                    <TableCell className="text-right tabular-nums">{formatInteger(row.value)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
          <p className="text-xs text-muted-foreground">
            From Copilot&apos;s permission events. Not recorded: Copilot&apos;s log does not say who decided for that
            call.
          </p>
        </>
      ) : (
        <p className="text-xs text-muted-foreground">Who decided is not available for this CLI.</p>
      )}
    </section>
  );
};

/** The split as one sentence for the card's accessible name, which hides the table inside it from assistive tech. */
const decidedBySummary = (guards: SessionDetail["guards"]) => {
  const split = guards.permissionDenialsByDecider;
  const parts = split
    ? `${formatInteger(split.person)} by a person, ${formatInteger(split.automatic)} automatic, ${formatInteger(split.notRecorded)} not recorded`
    : "not available for this CLI";
  return `Permission denials by who decided: ${parts}`;
};

export const GuardsPanel = ({ guards }: { guards: SessionDetail["guards"] }) => {
  const totals: Array<{ kind: Kind; value: number }> = [
    { kind: "blockedHook", value: guards.blockedHooks },
    { kind: "permissionDenial", value: guards.permissionDenials },
    { kind: "hookFailure", value: guards.hookFailures },
  ];
  const data = totals.filter((t) => t.value > 0);
  const items = [...guards.items].sort((a, b) => b.count - a.count);

  return (
    <ChartCard
      title="Guards"
      description="Blocked hooks, permission denials and hook failures"
      summary={[
        data.map((d) => `${config[d.kind].label} ${formatInteger(d.value)}`).join(", "),
        guards.permissionDenials > 0 ? decidedBySummary(guards) : "",
      ]
        .filter(Boolean)
        .join(". ")}
      empty={guards.total === 0 && items.length === 0}
      emptyMessage="No guards triggered in this session."
      figures={
        data.length > 0 && (
          <ChartFigures
            title="Guards"
            columns={["Kind", "Count"]}
            rows={data.map((d) => ({ key: d.kind, name: config[d.kind].label, cells: [formatInteger(d.value)] }))}
          />
        )
      }
    >
      {/* The names table never scrolls: a scroll box is a keyboard stop without a name. So it has the full width. */}
      <div className="space-y-4">
        <ChartContainer config={config} className="aspect-auto h-60 w-full">
          <PieChart accessibilityLayer={false}>
            <ChartTooltip content={<ChartTooltipContent nameKey="kind" hideLabel />} />
            <Pie
              data={data}
              dataKey="value"
              nameKey="kind"
              innerRadius="50%"
              outerRadius="80%"
              paddingAngle={2}
              rootTabIndex={-1}
            >
              {data.map((entry) => (
                <Cell key={entry.kind} fill={`var(--color-${entry.kind})`} />
              ))}
            </Pie>
            <ChartLegend content={<ChartLegendContent nameKey="kind" />} />
          </PieChart>
        </ChartContainer>
        <div className="rounded-md border">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Kind</TableHead>
                <TableHead>Name</TableHead>
                <TableHead className="text-right">Count</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {items.map((item) => (
                <TableRow key={`${item.kind}:${item.name}`}>
                  <TableCell>
                    <Badge variant="outline">{config[item.kind].label}</Badge>
                  </TableCell>
                  <TableCell className="wrap-anywhere whitespace-normal">{item.name}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatInteger(item.count)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      </div>
      {guards.permissionDenials > 0 && <PermissionDenialsByDecider guards={guards} />}
    </ChartCard>
  );
};
