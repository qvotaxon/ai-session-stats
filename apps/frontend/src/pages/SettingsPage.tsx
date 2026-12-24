import { Link } from "@tanstack/react-router";
import { FileText, History } from "lucide-react";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { AppVersionRow } from "@/features/app-update/AppVersionRow";
import { KeyboardCard } from "@/features/settings/components/KeyboardCard";
import { NotificationsCard } from "@/features/settings/components/NotificationsCard";
import { ProtectionCard } from "@/features/settings/components/ProtectionCard";
import { SettingsCard, SettingsRow } from "@/features/settings/components/SettingsCard";
import { TerminalCard } from "@/features/settings/components/TerminalCard";
import { UsageHistoryCard } from "@/features/usage-history/components/UsageHistoryCard";

const SettingsPage = () => (
  <div className="space-y-3">
    <PageHeader title="Settings" description="How the app is set up on this machine. A change saves at once." />
    <div className="grid max-w-3xl gap-3">
      <TerminalCard />
      <NotificationsCard />
      <KeyboardCard />
      <ProtectionCard />
      <UsageHistoryCard />
      <SettingsCard title="About and diagnostics">
        <AppVersionRow />
        <SettingsRow title="Release history" description="What changed in each version, included with this build.">
          <Button variant="outline" asChild>
            <Link to="/changelog">
              <History aria-hidden /> Changelog
            </Link>
          </Button>
        </SettingsRow>
        <SettingsRow
          title="Diagnostics"
          description="The backend log of the latest day. It may contain local paths, so review it before sharing."
        >
          <Button variant="outline" asChild>
            <Link to="/application-log">
              <FileText aria-hidden /> Application log
            </Link>
          </Button>
        </SettingsRow>
      </SettingsCard>
    </div>
  </div>
);

export default SettingsPage;
