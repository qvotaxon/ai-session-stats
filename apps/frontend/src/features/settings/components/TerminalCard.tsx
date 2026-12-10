import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { useSetTerminal, useSettings } from "../hooks/useSettings";
import { SettingsCard, SettingsRow } from "./SettingsCard";

export const TerminalCard = () => {
  const query = useSettings();
  const setTerminal = useSetTerminal();

  if (query.isPending) return <Skeleton className="h-20 w-full" role="status" aria-label="Loading settings" />;
  if (query.isError) {
    return (
      <QueryErrorAlert title="Could not load the settings" error={query.error} onRetry={() => void query.refetch()} />
    );
  }

  const { terminal, terminals } = query.data;
  return (
    <SettingsCard title="Terminal">
      <SettingsRow
        controlId="terminal"
        title="Terminal for Continue in CLI"
        description='Where "Continue in CLI" opens a session. Options that are not installed on this machine are disabled. Your sessions are not changed.'
      >
        <Select value={terminal} onValueChange={(value) => setTerminal.mutate(value)} disabled={setTerminal.isPending}>
          <SelectTrigger id="terminal" aria-describedby="terminal-description" className="w-56">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {terminals.map((option) => (
              <SelectItem key={option.id} value={option.id} disabled={!option.available}>
                {option.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </SettingsRow>
    </SettingsCard>
  );
};
