import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { Table, TableBody, TableCaption, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";

interface ChartFiguresProps {
  /** The title of the chart card; names the trigger and the table. */
  title: string;
  /** The first column names the row, the others hold its figures. */
  columns: readonly string[];
  rows: ReadonlyArray<{ key: string; name: string; cells: readonly string[] }>;
}

/**
 * The figures of a chart on the Usage tab as a real table, closed until asked for, so that every value is reachable by
 * keyboard and screen reader (docs/design-system/patterns.md, "Chart with a figures table").
 */
export const ChartFigures = ({ title, columns, rows }: ChartFiguresProps) => (
  <Collapsible className="mt-3">
    <CollapsibleTrigger aria-label={`Figures for ${title}`}>Figures</CollapsibleTrigger>
    <CollapsibleContent>
      <Table className="tabular-nums">
        <TableCaption className="sr-only">{`${title}: figures`}</TableCaption>
        <TableHeader>
          <TableRow>
            {columns.map((column) => (
              <TableHead key={column} scope="col" className="px-2 whitespace-normal">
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
                <TableCell key={columns[index + 1]} className="px-2 whitespace-normal">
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
