import { Lock, ShieldCheck, TriangleAlert } from "lucide-react";
import { useState } from "react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { useDisableProtection, useEnableProtection, useProtection } from "../hooks/useProtection";
import { SettingsCard, SettingsRow } from "./SettingsCard";

const TITLE = "Protect Claude Code settings";
const DESCRIPTION =
  "Adds deny rules to your own Claude Code settings file, so Claude Code's file tools cannot edit this app's install folders or that file. They stop file edits by Claude Code only, not shell commands, so they are not a security boundary. Nothing is written until you confirm, and you can remove the rules again.";

/** Each rule stays on one line, so it never breaks in the middle of a token; a long one scrolls sideways. */
const RuleList = ({ rules }: { rules: readonly string[] }) => (
  <ul className="space-y-1 overflow-x-auto rounded-md border bg-muted px-3 py-2 font-mono text-xs" tabIndex={0}>
    {rules.map((rule) => (
      <li key={rule} className="w-max">
        {rule}
      </li>
    ))}
  </ul>
);

export const ProtectionCard = () => {
  const query = useProtection();
  const enable = useEnableProtection();
  const disable = useDisableProtection();
  const [confirmAdd, setConfirmAdd] = useState(false);
  const [confirmRemove, setConfirmRemove] = useState(false);

  if (query.isPending) return <Skeleton className="h-20 w-full" role="status" aria-label="Loading protection" />;
  if (query.isError) {
    return (
      <QueryErrorAlert
        title="Could not load the protection setting"
        error={query.error}
        onRetry={() => void query.refetch()}
      />
    );
  }

  const { state, reason, rules, missing } = query.data;

  if (state === "unavailable") {
    return (
      <SettingsCard title={TITLE}>
        <SettingsRow title="Not available here" description={DESCRIPTION}>
          <Badge variant="neutral" size="dense">
            <Lock aria-hidden />
            Unavailable
          </Badge>
        </SettingsRow>
        <div className="space-y-1 px-3 py-2.5 text-xs text-muted-foreground">
          <p>{reason}</p>
          <p>
            To protect the files yourself, add Edit deny rules for them to the permissions of your Claude Code settings,
            in the path form Claude Code documents (an absolute Windows path such as C:\Users\x is written //c/Users/x).
            Use Edit, never Write: a Write rule does not match.
          </p>
        </div>
      </SettingsCard>
    );
  }

  return (
    <SettingsCard title={TITLE}>
      <SettingsRow title="Deny rules for file edits" description={DESCRIPTION}>
        <div className="flex flex-col items-end gap-2">
          {state === "enabled" && (
            <Badge variant="success" size="dense">
              <ShieldCheck aria-hidden />
              On: {rules.length} rules in place
            </Badge>
          )}
          {state === "partial" && (
            <Badge variant="warning" size="dense">
              <TriangleAlert aria-hidden />
              Partly on: some rules are missing
            </Badge>
          )}
          {state === "disabled" && (
            <Badge variant="neutral" size="dense">
              Off
            </Badge>
          )}
          {confirmRemove ? (
            <div
              className="flex max-w-xs flex-col items-end gap-2 text-right"
              onKeyDown={(event) => {
                if (event.key === "Escape") setConfirmRemove(false);
              }}
            >
              <p id="protection-remove-confirm" className="text-xs">
                Remove these {rules.length} rules? Everything else in the settings file stays, but its formatting may
                change. You can add them again.
              </p>
              <div className="flex gap-2">
                <Button
                  autoFocus
                  size="sm"
                  variant="destructive"
                  aria-describedby="protection-remove-confirm"
                  onClick={() => {
                    setConfirmRemove(false);
                    disable.mutate();
                  }}
                >
                  Yes, remove
                </Button>
                <Button size="sm" variant="outline" onClick={() => setConfirmRemove(false)}>
                  No
                </Button>
              </div>
            </div>
          ) : (
            <div className="flex gap-2">
              {state !== "enabled" && (
                <Button variant="outline" disabled={enable.isPending} onClick={() => setConfirmAdd(true)}>
                  {state === "partial" ? "Add missing rules…" : "Add deny rules…"}
                </Button>
              )}
              {state === "enabled" && (
                <Button variant="outline" disabled={disable.isPending} onClick={() => setConfirmRemove(true)}>
                  Remove rules…
                </Button>
              )}
            </div>
          )}
          {state === "partial" && (
            <p className="max-w-xs text-right text-xs text-muted-foreground">
              Removing is offered once all rules are in place: a rule you wrote yourself looks the same as one added
              here, and would be deleted with them.
            </p>
          )}
        </div>
      </SettingsRow>

      <AlertDialog open={confirmAdd} onOpenChange={setConfirmAdd}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Add these deny rules?</AlertDialogTitle>
            <AlertDialogDescription>
              {state === "partial"
                ? "These exact rules are missing, and are added to permissions.deny in your Claude Code settings file. The others are already there. Nothing else in it is changed."
                : "These exact rules are added to permissions.deny in your Claude Code settings file. Nothing else in it is changed."}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <RuleList rules={missing} />
          <ul className="list-disc space-y-1 pl-5 text-xs text-muted-foreground">
            <li>They are not a security boundary for shell commands: a command can still change these files.</li>
            <li>
              The rule on the settings file also blocks Claude Code's own edits of that file, for example from
              /statusline or /config. Remove the rules here first, or edit the file yourself, to change it.
            </li>
            <li>
              The settings file is rewritten as plain JSON, so its formatting may change (comments are not supported and
              stop the change). No backup copy is made.
            </li>
            <li>You can remove exactly these rules again here. Uninstalling Session Insights removes them too.</li>
          </ul>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={() => enable.mutate()}>Add rules</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </SettingsCard>
  );
};
