import { useId } from "react";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";

/**
 * The inline confirmation of a deletion (patterns.md, "Destructive actions"). `align` follows the control it confirms:
 * `end` under an action at the right of a row, `start` under actions at the left, as in a notice.
 */
export const InlineConfirm = ({
  question,
  yes,
  onYes,
  onNo,
  align = "end",
  note,
}: {
  question: string;
  /** A sentence under the question, about what the deletion leaves behind. */
  note?: string;
  yes: string;
  onYes: () => void;
  onNo: () => void;
  align?: "start" | "end";
}) => {
  const questionId = useId();
  const noteId = useId();
  return (
    <div
      data-align={align}
      className={cn("flex max-w-xs flex-col gap-2", align === "end" ? "items-end text-right" : "items-start text-left")}
      onKeyDown={(event) => {
        if (event.key === "Escape") onNo();
      }}
    >
      <p id={questionId} className="text-xs">
        {question}
      </p>
      {note && (
        <p id={noteId} className="text-xs text-muted-foreground">
          {note}
        </p>
      )}
      <div className="flex gap-2">
        <Button
          autoFocus
          size="sm"
          variant="destructive"
          aria-describedby={note ? `${questionId} ${noteId}` : questionId}
          onClick={onYes}
        >
          {yes}
        </Button>
        <Button size="sm" variant="outline" onClick={onNo}>
          No
        </Button>
      </div>
    </div>
  );
};
