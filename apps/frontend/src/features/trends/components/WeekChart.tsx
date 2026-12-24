import { CartesianGrid, Line, LineChart, ReferenceLine, XAxis, YAxis } from "recharts";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { formatNumber } from "@/features/working-style/format";
import { formatPercent } from "@/lib/format";
import type { ChartModel } from "../figures";

/** A series differs by its dash as well as its colour; the legend shows both. */
const DASHES = ["", "6 3", "2 3", "8 3 2 3", "12 4"] as const;

const styleOf = (index: number, other: boolean | undefined) => {
  const slot = other ? DASHES.length - 1 : index;
  return { color: `var(--chart-${slot + 1})`, dash: DASHES[slot] };
};

/**
 * Lines over complete weeks, with a dot per week so that one week is visible. A week without a value is a gap. The
 * chart is hidden from assistive technology: every value is in the table under it.
 */
export const WeekChart = ({ chart }: { chart: ChartModel }) => {
  const format = chart.format === "percent" ? formatPercent : formatNumber;
  const series = chart.series.map((entry, index) => ({ ...entry, ...styleOf(index, entry.other), id: `s${index}` }));
  const config: ChartConfig = Object.fromEntries(series.map(({ id, label, color }) => [id, { label, color }]));
  const data = chart.points.map((point) => ({
    weekId: point.weekId,
    ...Object.fromEntries(series.map(({ id, key }) => [id, point.values[key]])),
  }));
  const labels = new Map(chart.points.map((point) => [point.weekId, point.label]));
  const breaks = chart.points.filter((point, index) => point.otherKey && !chart.points[index - 1]?.otherKey);
  // Recharts gives values that are all 0 a range of 0 to 4, which a percentage axis would show as 400%.
  const noShare =
    chart.format === "percent" && chart.points.every((point) => Object.values(point.values).every((v) => !v));

  return (
    <div aria-hidden="true" data-slot="week-chart">
      <ChartContainer config={config} className="aspect-auto h-40 w-full">
        {/* Off: it makes the svg a focus stop, inside a container that assistive technology does not see. */}
        <LineChart accessibilityLayer={false} data={data} margin={{ left: 4, right: 24, top: 4 }}>
          <CartesianGrid vertical={false} />
          <XAxis
            dataKey="weekId"
            tickLine={false}
            axisLine={false}
            interval="preserveStartEnd"
            tickFormatter={(weekId: string) => labels.get(weekId) ?? weekId}
          />
          <YAxis
            // A count is whole; only a percentage axis has fractions.
            allowDecimals={chart.format === "percent"}
            width={56}
            tickLine={false}
            axisLine={false}
            tickFormatter={format}
            {...(noShare && { domain: [0, 1] })}
            label={{
              value: chart.unit,
              angle: -90,
              position: "insideLeft",
              style: { textAnchor: "middle" },
              className: "fill-muted-foreground text-[11px]",
            }}
          />
          <ChartTooltip
            content={
              <ChartTooltipContent
                hideIndicator
                labelFormatter={(_, payload) => labels.get(String(payload[0]?.payload?.weekId))}
                formatter={(value, name) => (
                  <div className="flex flex-1 items-center justify-between gap-4">
                    <span className="text-muted-foreground">{config[String(name)]?.label}</span>
                    <span className="font-medium tabular-nums">{format(Number(value))}</span>
                  </div>
                )}
              />
            }
          />
          {breaks.map((point) => (
            <ReferenceLine
              key={point.weekId}
              x={point.weekId}
              stroke="var(--input)"
              strokeWidth={1}
              label={{
                value: "Other project key",
                position: "insideTopLeft",
                className: "fill-muted-foreground text-[11px]",
              }}
            />
          ))}
          {series.map(({ id, color, dash }) => (
            <Line
              key={id}
              dataKey={id}
              stroke={color}
              strokeWidth={2}
              strokeDasharray={dash}
              dot={{ strokeDasharray: "0" }}
              isAnimationActive={false}
            />
          ))}
        </LineChart>
      </ChartContainer>
      {series.length > 1 && (
        <ul className="flex flex-wrap justify-center gap-x-4 gap-y-1 pt-1 text-xs text-muted-foreground">
          {series.map(({ id, label, color, dash }) => (
            <li key={id} className="flex items-center gap-1.5">
              <svg width="24" height="8" className="shrink-0">
                <line x1="0" y1="4" x2="24" y2="4" stroke={color} strokeWidth="2" strokeDasharray={dash} />
              </svg>
              {label}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
};
