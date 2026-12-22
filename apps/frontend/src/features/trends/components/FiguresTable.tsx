import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { Table, TableBody, TableCaption, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import type { CardModel } from "../figures";

/**
 * The figures of a chart as a real table, closed until asked for and reachable by keyboard, so that no value is only
 * in a tooltip (docs/design-system/patterns.md, "Chart with a figures table").
 */
export const FiguresTable = ({ caption, table }: { caption: string; table: CardModel["table"] }) => (
  <Collapsible>
    <CollapsibleTrigger>Figures per week</CollapsibleTrigger>
    <CollapsibleContent>
      <Table className="tabular-nums">
        <TableCaption className="sr-only">{caption}</TableCaption>
        <TableHeader>
          <TableRow>
            <TableHead scope="col">Week</TableHead>
            {table.columns.map((column) => (
              <TableHead key={column} scope="col" className="whitespace-normal">
                {column}
              </TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {table.rows.map((row) => (
            <TableRow key={row.key}>
              <TableHead scope="row" className="whitespace-normal">
                {row.week}
              </TableHead>
              {row.note === null ? (
                row.cells.map((cell, index) => (
                  <TableCell key={table.columns[index]} className="whitespace-normal">
                    {cell}
                  </TableCell>
                ))
              ) : (
                <TableCell colSpan={table.columns.length} className="whitespace-normal text-muted-foreground">
                  {row.note}
                </TableCell>
              )}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </CollapsibleContent>
  </Collapsible>
);
