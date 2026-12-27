import { Info, Sparkles } from "lucide-react";
import { Link } from "@tanstack/react-router";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { ReportPanel } from "@/features/reports/components/ReportPanel";
import { ContinueButton } from "@/features/continue/components/ContinueButton";
import { OpenInDesktopButton } from "@/features/continue/components/OpenInDesktopButton";
import { ReportStatusBadge } from "@/features/reports/components/ReportStatusBadge";
import { formatDateTime, formatDuration } from "@/lib/format";
import type { SessionDetail } from "../schemas";
import { CountListCard } from "./detail/CountListCard";
import { GuardsPanel } from "./detail/GuardsPanel";
import { HooksChart } from "./detail/HooksChart";
import { KpiGrid } from "./detail/KpiGrid";
import { TimelineChart } from "./detail/TimelineChart";
import { TokenBreakdownChart } from "./detail/TokenBreakdownChart";
import { TokensByModelChart } from "./detail/TokensByModelChart";
import { TurnsCard } from "./detail/TurnsCard";
import { ToolCallsChart, ToolDurationChart } from "./detail/ToolCharts";
import { ProviderLabel } from "./SessionCells";

const evidenceLabel: Record<SessionDetail["harness"]["observations"][number]["evidence"], string> = {
  contract: "Version line printed by the plugin",
  hookPath: "Indirect hook-path evidence",
  invocation: "invocation",
  unknown: "unknown",
  conflicting: "conflicting",
};

const HarnessEvidence = ({ session }: { session: SessionDetail }) => (
  <Card>
    <CardHeader>
      <CardTitle>MSDC harness evidence</CardTitle>
      <CardDescription>
        Observed versions, not the currently installed version. A session can span updates.
      </CardDescription>
    </CardHeader>
    <CardContent>
      {session.harness.observations.length === 0 ? (
        <p className="text-muted-foreground">Harness version unknown. No supported evidence was recorded.</p>
      ) : (
        <ul className="max-h-72 space-y-2 overflow-auto">
          {session.harness.observations.map((observation, position) => (
            <li key={`${observation.at}|${observation.kind}|${observation.version}|${position}`}>
              <span className="font-medium">{observation.version ?? "Unknown version"}</span>
              {" · "}
              {observation.kind}
              {" · "}
              {evidenceLabel[observation.evidence]}
              {" · "}
              {observation.at ? formatDateTime(observation.at) : "Timestamp unknown"}
              {observation.cliVersion ? ` · CLI ${observation.cliVersion}` : ""}
            </li>
          ))}
        </ul>
      )}
      <Link to="/harness" className="mt-3 inline-block text-brand underline-offset-4 hover:underline">
        Explore harness health
      </Link>
    </CardContent>
  </Card>
);

/** The session's detail in the side panel: a header with the actions, then the content in tabs. */
export const SessionDetailView = ({ session }: { session: SessionDetail }) => (
  <div className="space-y-3 p-3">
    <header className="space-y-2">
      <div className="flex flex-wrap items-center gap-2 text-xs">
        <ProviderLabel source={session.source} />
        {session.latestReportStatus && <ReportStatusBadge status={session.latestReportStatus} />}
      </div>
      <h2 className="text-[13px] leading-snug font-semibold break-words">{session.title || session.id}</h2>
      <p className="text-muted-foreground">
        {session.project ?? "No project"} · started {formatDateTime(session.startedAt)}
        {session.endedAt ? ` · ended ${formatDateTime(session.endedAt)}` : ""} ·{" "}
        {formatDuration(session.durationSeconds)}
      </p>
      <p className="font-mono text-[11.5px] break-all text-subtle-foreground">{session.id}</p>
      {/* Size sm, so the three actions fit on one row of the narrow panel next to its scrollbar. */}
      <div className="flex flex-wrap items-start gap-2">
        <ContinueButton sessionId={session.id} canContinue={session.canContinue} />
        {session.source === "claude" && (
          <OpenInDesktopButton sessionId={session.id} canContinue={session.canContinue} />
        )}
        <Button asChild variant="outline" size="sm">
          <Link to="/evolve" search={{ sessionId: session.id }}>
            Find skill opportunities
          </Link>
        </Button>
      </div>
    </header>

    <Tabs defaultValue="overview">
      <TabsList variant="line" aria-label="Session detail">
        <TabsTrigger value="overview">Overview</TabsTrigger>
        <TabsTrigger value="usage">Usage</TabsTrigger>
        <TabsTrigger value="harness">Harness</TabsTrigger>
        <TabsTrigger value="report">Report</TabsTrigger>
      </TabsList>

      <TabsContent value="overview" className="space-y-3">
        {session.recap && (
          <Alert>
            <Sparkles aria-hidden />
            <AlertTitle>
              Recap
              {session.recapAt ? (
                <span className="ml-2 text-xs font-normal text-muted-foreground">
                  {formatDateTime(session.recapAt)}
                </span>
              ) : null}
            </AlertTitle>
            <AlertDescription className="whitespace-pre-line">{session.recap}</AlertDescription>
          </Alert>
        )}
        {session.notes.length > 0 && (
          <Alert>
            <Info aria-hidden />
            <AlertTitle>Not available for this CLI</AlertTitle>
            <AlertDescription>
              <ul className="list-disc space-y-1 pl-4">
                {session.notes.map((note) => (
                  <li key={note}>{note}</li>
                ))}
              </ul>
            </AlertDescription>
          </Alert>
        )}
        <KpiGrid session={session} />
      </TabsContent>

      <TabsContent value="usage">
        <div className="grid grid-cols-1 gap-3 @3xl:grid-cols-2">
          <TokenBreakdownChart tokens={session.tokens} />
          <TokensByModelChart models={session.tokensByModel} />
          <ToolCallsChart tools={session.toolCalls.byTool} />
          <ToolDurationChart tools={session.toolCalls.byTool} />
          <HooksChart hooks={session.hooks} />
          <GuardsPanel guards={session.guards} />
          <TurnsCard turns={session.turns} />
          <CountListCard
            title="Subagents"
            description="Subagent runs by type"
            items={session.subagents.byType}
            emptyMessage="No subagents were used."
          />
          <CountListCard
            title="Skills"
            description="Skills invoked"
            items={session.skills}
            emptyMessage="No skills were used."
          />
          <div className="@3xl:col-span-2">
            <TimelineChart timeline={session.timeline} />
          </div>
        </div>
      </TabsContent>

      <TabsContent value="harness">
        <HarnessEvidence session={session} />
      </TabsContent>

      <TabsContent value="report">
        <ReportPanel sessionId={session.id} source={session.source} />
      </TabsContent>
    </Tabs>
  </div>
);
