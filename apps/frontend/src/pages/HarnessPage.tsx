import { Link } from "@tanstack/react-router";
import { Activity, ListTree, Plug, Webhook } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HarnessInstallations } from "@/features/overview/HarnessInstallations";
import {
  healthEventAttributionInfo,
  hookFailuresInfo,
  sessionEvidenceInfo,
  sessionsPerVersionInfo,
  usageInfo,
  versionEvidenceInfo,
} from "@/features/overview/harnessInfo";
import { useOverview } from "@/features/overview/api";
import { usageText } from "@/features/overview/harnessUsage";
import { SourceBadge } from "@/features/sessions/components/SourceBadge";
import {
  failureRateText,
  hasEnoughSample,
  HOOK_FAILURE_WARNING_FROM_PERCENT,
  hookFailureLevel,
  MIN_SAMPLE,
  TOOL_FAILURE_WARNING_FROM_PERCENT,
  toolFailureLevel,
  type ThresholdLevel,
} from "@/features/overview/metricThresholds";
import { ThresholdBadge } from "@/features/overview/ThresholdBadge";
import { formatInteger } from "@/lib/format";

const rate = (failed: number, total: number) =>
  total === 0
    ? "Not attributed"
    : `${formatInteger(failed)} / ${formatInteger(total)} (${failureRateText(failed, total)})`;

const hookTotal = (failures: number, runs: number) =>
  runs === 0
    ? "No hook runs recorded"
    : `${formatInteger(failures)} hook ${failures === 1 ? "failure" : "failures"} of ${formatInteger(runs)} hook ${
        runs === 1 ? "run" : "runs"
      } (${failureRateText(failures, runs)})`;

/** A failure rate as text; past its threshold (docs/metrics.md) it is a warning badge with the same text. */
const RateCell = ({ failures, total, level }: { failures: number; total: number; level: ThresholdLevel }) =>
  level === "warning" ? (
    <ThresholdBadge
      level={level}
      label={rate(failures, total)}
      srPrefix="Warning: "
      className="text-[length:inherit]"
    />
  ) : (
    rate(failures, total)
  );

const HarnessPage = () => {
  const query = useOverview();
  return (
    <div className="space-y-3">
      <PageHeader
        title="MSDC harness"
        description="Compare observed versions and inspect the evidence behind potential regressions."
      />
      <HarnessInstallations />
      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-1">
            Version evidence and session health
            <InfoDialog label="version evidence and session health" info={versionEvidenceInfo} icon={Plug} />
          </CardTitle>
          <CardDescription>
            All indexed history. Rows are separated by provider, harness version, and recorded CLI version.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {query.isPending ? (
            <p role="status" className="text-xs text-muted-foreground">
              Loading harness evidence...
            </p>
          ) : query.isError ? (
            <QueryErrorAlert
              title="Could not load harness evidence"
              error={query.error}
              onRetry={() => void query.refetch()}
            />
          ) : (
            <>
              <p className="flex flex-wrap items-center gap-x-3 gap-y-1">
                <span className="inline-flex items-center gap-1">
                  Session evidence: {formatInteger(query.data.sessionsWithVersionEvidence)} /{" "}
                  {formatInteger(query.data.totalSessions)}.
                  <InfoDialog label="session evidence" info={sessionEvidenceInfo} icon={Plug} />
                </span>
                <span className="inline-flex items-center gap-1">
                  Health-event attribution: {formatInteger(query.data.attributedHealthEvents)} /{" "}
                  {formatInteger(query.data.totalHealthEvents)}.{" "}
                  {formatInteger(query.data.totalHealthEvents - query.data.attributedHealthEvents)} tool/hook events
                  remain unattributed.
                  <InfoDialog label="health-event attribution" info={healthEventAttributionInfo} icon={Plug} />
                </span>
              </p>
              <p className="flex flex-wrap items-center gap-x-2 gap-y-1">
                <span className="inline-flex items-center gap-1">
                  <span>
                    Hooks, all indexed history: {hookTotal(query.data.hookFailures, query.data.hooks)}, whether or not a
                    harness version is attributed.
                  </span>
                  <InfoDialog label="hook failures" info={hookFailuresInfo} icon={Webhook} />
                </span>
                {hookFailureLevel(query.data.hookFailures, query.data.hooks) === "warning" && (
                  <ThresholdBadge level="warning" label={`Warning: ${HOOK_FAILURE_WARNING_FROM_PERCENT}% or more`} />
                )}
                {query.data.hooks > 0 && !hasEnoughSample(query.data.hooks) && (
                  <span className="text-muted-foreground">
                    Too little data for a verdict: it needs {MIN_SAMPLE} hook runs.
                  </span>
                )}
              </p>
              {query.data.harnessVersions.length === 0 ? (
                <div className="flex flex-col items-center gap-1 rounded-lg border border-dashed p-6 text-center">
                  <Plug className="size-5 text-subtle-foreground" aria-hidden />
                  <p className="font-semibold">No harness versions recorded</p>
                  <p className="text-muted-foreground">
                    No harness-version evidence found. Unknown does not mean the harness was absent.
                  </p>
                </div>
              ) : (
                <div className="-mx-3 border-y">
                  <Table>
                    <TableHeader>
                      <TableRow>
                        <TableHead>Provider / CLI</TableHead>
                        <TableHead>Harness</TableHead>
                        <TableHead className="text-right">
                          <span className="inline-flex items-center gap-1">
                            Sessions{" "}
                            <InfoDialog label="sessions per version" info={sessionsPerVersionInfo} icon={ListTree} />
                          </span>
                        </TableHead>
                        <TableHead>
                          <span className="inline-flex items-center gap-1">
                            Usage <InfoDialog label="usage" info={usageInfo} icon={Activity} />
                          </span>
                        </TableHead>
                        <TableHead className="text-right">Tool failures</TableHead>
                        <TableHead className="text-right">Hook failures</TableHead>
                        <TableHead>Supporting sessions</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {query.data.harnessVersions.map((version) => (
                        <TableRow key={`${version.source}-${version.version}-${version.cliVersion}`}>
                          <TableCell>
                            <div className="flex items-center gap-2">
                              <SourceBadge source={version.source} dense />
                              <span className="text-xs text-muted-foreground">
                                {version.cliVersion ?? "CLI version unknown"}
                              </span>
                            </div>
                          </TableCell>
                          <TableCell className="font-mono text-[11.5px] font-medium">{version.version}</TableCell>
                          <TableCell className="text-right">{formatInteger(version.sessions)}</TableCell>
                          <TableCell className="text-muted-foreground">{usageText(version)}</TableCell>
                          <TableCell className="text-right">
                            <RateCell
                              failures={version.toolFailures}
                              total={version.toolCalls}
                              level={toolFailureLevel(version.toolFailures, version.toolCalls)}
                            />
                          </TableCell>
                          <TableCell className="text-right">
                            <RateCell
                              failures={version.hookFailures}
                              total={version.hooks}
                              level={hookFailureLevel(version.hookFailures, version.hooks)}
                            />
                          </TableCell>
                          <TableCell>
                            <details>
                              <summary className="cursor-pointer text-brand">View sessions</summary>
                              <div className="space-y-1 py-2">
                                {version.sessionIds.map((id) => (
                                  <Link
                                    key={id}
                                    to="/sessions/$sessionId"
                                    params={{ sessionId: id }}
                                    className="block font-mono text-[11.5px] text-brand underline-offset-2 hover:underline"
                                  >
                                    {id}
                                  </Link>
                                ))}
                              </div>
                            </details>
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                </div>
              )}
            </>
          )}
          <div className="space-y-2 text-xs text-muted-foreground">
            <p>
              A failure rate is marked from {TOOL_FAILURE_WARNING_FROM_PERCENT}% of tool calls or{" "}
              {HOOK_FAILURE_WARNING_FROM_PERCENT}% of hook runs, and only with at least {MIN_SAMPLE} calls or runs; a
              row below that stays unmarked. The thresholds are based on observed data and are revisited as more data
              exists. A Claude hook that is recorded as blocking an action or stopping the turn does not count as a
              failed hook run.
            </p>
            <p>
              These are session-health comparisons, not measured plugin-component effectiveness. Projects, models, and
              task difficulty can differ. No causal regression verdicts or version-specific token totals are inferred.
            </p>
          </div>
        </CardContent>
      </Card>
    </div>
  );
};

export default HarnessPage;
