import { useId } from "react";
import { Button } from "@/components/ui/button";

/** The inline confirmation of a deletion (patterns.md, "Destructive actions"). */
export const InlineConfirm = ({
  question,
  yes,
  onYes,
  onNo,
}: {
  question: string;
  yes: string;
  onYes: () => void;
  onNo: () => void;
}) => {
  const questionId = useId();
  return (
    <div
      className="flex max-w-xs flex-col items-end gap-2 text-right"
      onKeyDown={(event) => {
        if (event.key === "Escape") onNo();
      }}
    >
      <p id={questionId} className="text-xs">
        {question}
      </p>
      <div className="flex gap-2">
        <Button autoFocus size="sm" variant="destructive" aria-describedby={questionId} onClick={onYes}>
          {yes}
        </Button>
        <Button size="sm" variant="outline" onClick={onNo}>
          No
        </Button>
      </div>
    </div>
  );
};
