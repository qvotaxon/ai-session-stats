import { CartesianGrid, Line, LineChart, XAxis, YAxis } from "recharts";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { toChartData } from "../chartData";
import type { SeriesState } from "../comparison";

const config = {
  value: { label: "Your figure", color: "var(--chart-1)" },
  median: { label: "Your median of earlier weeks", color: "var(--chart-5)" },
} satisfies ChartConfig;

/**
 * Complete weeks only. The value line has a gap where a week is below its minimum, and the median is one flat dashed
 * line that exists only when the card compares. The week in progress is not plotted. The figures are read from the
 * table next to it, so the chart itself is hidden from assistive technology.
 */
export const SeriesChart = ({ chart }: { chart: SeriesState["chart"] }) => {
  const data = toChartData(chart);
  return (
    <div aria-hidden="true" data-slot="series-chart">
      <ChartContainer config={config} className="aspect-auto h-32 w-full">
        <LineChart data={data} margin={{ left: 4, right: 8, top: 4 }}>
          <CartesianGrid vertical={false} />
          <XAxis dataKey="label" tickLine={false} axisLine={false} interval="preserveStartEnd" />
          <YAxis width={40} tickLine={false} axisLine={false} />
          <ChartTooltip content={<ChartTooltipContent />} />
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
            />
          )}
        </LineChart>
      </ChartContainer>
    </div>
  );
};
