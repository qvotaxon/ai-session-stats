import { CartesianGrid, Line, LineChart, XAxis, YAxis } from "recharts";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { toChartData } from "../chartData";
import type { SeriesState } from "../comparison";
import { formatNumber, formatWithUnit } from "../format";

const config = {
  value: { label: "Your figure", color: "var(--chart-1)" },
  median: { label: "Your median of earlier weeks", color: "var(--chart-5)" },
} satisfies ChartConfig;

type MedianLabelProps = { x?: number; y?: number; index?: number; last: number };

/** The direct label of the dashed median line: drawn once, above the line at its right end. */
const MedianLabel = ({ x, y, index, last }: MedianLabelProps) =>
  index === last && x !== undefined && y !== undefined ? (
    <text x={x} y={y - 6} textAnchor="end" className="fill-muted-foreground text-[11px]">
      {config.median.label}
    </text>
  ) : null;

/**
 * Complete weeks only. The value line has a gap where a week is below its minimum, and the median is one flat dashed
 * line that exists only when the card compares. The week in progress is not plotted. The figures are read from the
 * card's figures table, so the chart itself is hidden from assistive technology. The unit is on the axis and in the
 * tooltip, and the median line is labelled on the line.
 */
export const SeriesChart = ({ chart, unit }: { chart: SeriesState["chart"]; unit: string }) => {
  const data = toChartData(chart);
  return (
    <div aria-hidden="true" data-slot="series-chart">
      <ChartContainer config={config} className="aspect-auto h-32 w-full">
        <LineChart accessibilityLayer={false} data={data} margin={{ left: 4, right: 8, top: 4 }}>
          <CartesianGrid vertical={false} />
          <XAxis dataKey="label" tickLine={false} axisLine={false} interval="preserveStartEnd" />
          <YAxis
            width={56}
            tickLine={false}
            axisLine={false}
            tickFormatter={formatNumber}
            label={{ value: unit, angle: -90, position: "insideLeft", className: "fill-muted-foreground text-[11px]" }}
          />
          <ChartTooltip
            content={
              <ChartTooltipContent
                hideIndicator
                formatter={(value, name) => (
                  <div className="flex flex-1 items-center justify-between gap-4">
                    <span className="text-muted-foreground">{config[name as keyof typeof config]?.label ?? name}</span>
                    <span className="font-medium tabular-nums">{formatWithUnit(Number(value), unit)}</span>
                  </div>
                )}
              />
            }
          />
          <Line dataKey="value" stroke="var(--color-value)" strokeWidth={2} dot isAnimationActive={false} />
          {chart.median !== null && (
            <Line
              dataKey="median"
              stroke="var(--color-median)"
              strokeWidth={1.5}
              strokeDasharray="4 4"
              dot={false}
              activeDot={false}
              isAnimationActive={false}
              label={<MedianLabel last={data.length - 1} />}
            />
          )}
        </LineChart>
      </ChartContainer>
    </div>
  );
};
