import { useId } from "react";
import { AlertCircle, CircleCheck, Info, TriangleAlert } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { useSetNotificationsEnabled, useSettings } from "../hooks/useSettings";
import { BLOCKED_LEAD, isBlockedByWindows, NOTIFICATION_STATE_MESSAGES } from "../notificationState";
import type { Settings } from "../schemas";
import { SettingsCard, SettingsRow } from "./SettingsCard";

/** The tray writes the Windows state on its own poll, so the card asks again now and then while it is open. */
const REFRESH_MS = 30_000;

const SWITCH_DESCRIPTION =
  "Shows a Windows notification when a session needs you. A notification shows only a project label and the session source, never a session title, a prompt or a transcript. Off until you turn it on.";

const TEST_NOTE =
  'To check that it works, right-click the Session Insights tray icon and choose "Show a test notification". The test works with the switch off too.';
const SCREEN_NOTE =
  "A notification can show the project label in the Action Center, on a shared screen and on some Windows builds also on the lock screen. Windows, not Session Insights, controls this, and some builds have a setting for it.";
const BROWSER_NOTE =
  'Session Insights never asks your browser to open an app. If a web page asks to open one, cancel it and never tick "Always allow".';

const WindowsStatus = ({ notifications }: { notifications: Settings["notifications"] }) => {
  const { enabled, windowsState } = notifications;
  const message = NOTIFICATION_STATE_MESSAGES[windowsState];
  // Draw attention only while the user has asked for notifications; with the switch off the state is information.
  const attention = enabled && message.needsAction;
  const Icon = windowsState === "enabled" ? CircleCheck : attention ? TriangleAlert : Info;
  const tone = windowsState === "enabled" ? "text-success" : attention ? "text-warning" : "text-muted-foreground";
  return (
    <div role="status" aria-label="Windows status" className="flex items-start gap-2 px-3 py-2.5">
      <Icon aria-hidden className={`mt-0.5 size-4 shrink-0 ${tone}`} />
      <div className="min-w-0">
        {enabled && isBlockedByWindows(windowsState) && <p className="font-medium">{BLOCKED_LEAD}</p>}
        <p className="font-medium">{message.title}</p>
        <p className="max-w-xl text-xs text-muted-foreground">{message.action}</p>
      </div>
    </div>
  );
};

export const NotificationsCard = () => {
  const controlId = useId();
  const query = useSettings(REFRESH_MS);
  const save = useSetNotificationsEnabled();

  if (query.isPending) {
    return <Skeleton className="h-20 w-full" role="status" aria-label="Loading notification settings" />;
  }
  if (query.isError) {
    return (
      <QueryErrorAlert
        title="Could not load the notification settings"
        error={query.error}
        onRetry={() => void query.refetch()}
      />
    );
  }

  const { notifications } = query.data;
  // Show the choice while it saves; a failed save leaves the stored value, so the switch goes back by itself.
  const checked = save.isPending ? save.variables : notifications.enabled;
  return (
    <SettingsCard title="Notifications">
      <SettingsRow controlId={controlId} title="Windows notifications" description={SWITCH_DESCRIPTION}>
        <Switch
          id={controlId}
          aria-describedby={`${controlId}-description`}
          checked={checked}
          disabled={save.isPending}
          onCheckedChange={(next) => save.mutate(next)}
        />
      </SettingsRow>
      {save.isError && (
        <div className="px-3 py-2.5">
          <Alert variant="destructive">
            <AlertCircle aria-hidden />
            <AlertTitle>Could not save the notifications setting</AlertTitle>
            <AlertDescription>
              <p>{save.error.message} Nothing was changed.</p>
            </AlertDescription>
          </Alert>
        </div>
      )}
      <WindowsStatus notifications={notifications} />
      <div className="space-y-1 px-3 py-2.5 text-xs text-muted-foreground">
        <p>{TEST_NOTE}</p>
        <p>{SCREEN_NOTE}</p>
        <p>{BROWSER_NOTE}</p>
      </div>
    </SettingsCard>
  );
};
