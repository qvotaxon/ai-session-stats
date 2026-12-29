import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { Table, TableBody, TableCaption, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { cn } from "@/lib/utils";

interface ChartFiguresProps {
  /** The title of the chart card; names the trigger and the table. */
  title: string;
  /** The first column names the row, the others hold its figures. */
  columns: readonly string[];
  rows: ReadonlyArray<{ key: string; name: string; cells: readonly string[] }>;
  /** How many leading columns hold text; the columns after them hold figures and are right-aligned. */
  textColumns?: number;
}

/**
 * The figures of a chart on the Usage tab as a real table, closed until asked for, so that every value is reachable by
 * keyboard and screen reader (docs/design-system/patterns.md, "Chart with a figures table").
 */
export const ChartFigures = ({ title, columns, rows, textColumns = 1 }: ChartFiguresProps) => (
  <Collapsible className="mt-3">
    <CollapsibleTrigger aria-label={`Figures for ${title}`}>Figures</CollapsibleTrigger>
    <CollapsibleContent>
      <Table className="tabular-nums">
        <TableCaption className="sr-only">{`${title}: figures`}</TableCaption>
        <TableHeader>
          <TableRow>
            {columns.map((column, index) => (
              <TableHead
                key={column}
                scope="col"
                className={cn("px-2 whitespace-normal", index >= textColumns && "text-right")}
              >
                {column}
              </TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((row) => (
            <TableRow key={row.key}>
              <TableHead scope="row" className="px-2 wrap-anywhere whitespace-normal">
                {row.name}
              </TableHead>
              {row.cells.map((cell, index) => (
                <TableCell
                  key={columns[index + 1]}
                  className={cn("px-2 whitespace-normal", index + 1 >= textColumns && "text-right")}
                >
                  {cell}
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </CollapsibleContent>
  </Collapsible>
);
