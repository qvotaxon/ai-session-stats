import { formatInteger } from "@/lib/format";
import type { UsageHistory } from "../api";
import { asideText, heldSessionsText, UNREADABLE_STORE_TEXT } from "../cardRules";
import { StoredFacts } from "./StoredHistoryFacts";

interface UsageHistoryStorageProps {
  usage: UsageHistory | undefined;
  withdrawn: boolean;
}

/** What is stored, in every state, with what the card has to say about it in muted lines that ask for nothing. */
export function UsageHistoryStorage({ usage, withdrawn }: UsageHistoryStorageProps) {
  const rows = usage?.summary?.rows;
  const lines = [
    heldSessionsText(usage?.heldSessions),
    // Not with an unfinished Clear, where "Nothing was deleted" can be untrue.
    usage?.storeUnreadable && !usage.clearPending ? UNREADABLE_STORE_TEXT : "",
    (usage?.asideConsentFiles?.length ?? 0) > 0 ? asideText(withdrawn) : "",
  ].filter(Boolean);

  return (
    <div className="space-y-2 px-3 py-2.5">
      <p className="font-medium">Stored usage history</p>
      <StoredFacts
        label="What is stored"
        usage={usage}
        more={[{ term: "Rows", value: typeof rows === "number" ? formatInteger(rows) : undefined }]}
      />
      {lines.map((line) => (
        <p key={line} className="text-xs text-muted-foreground">
          {line}
        </p>
      ))}
    </div>
  );
}
