import { useMutation, useQuery } from "@tanstack/react-query";
import { Link, useSearch } from "@tanstack/react-router";
import { CircleAlert, Lightbulb } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { SavedCopyNotice } from "@/common/SavedCopyNotice";
import { PageHeader } from "@/components/layout/PageHeader";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { evolveApi } from "@/features/evolve/evolveApi";
import { isApiError } from "@/infrastructure/api";
import { PaginationBar } from "@/features/sessions/components/PaginationBar";
import { useSessionsList } from "@/features/sessions/hooks/useSessions";

const selectClass =
  "h-(--control-height) w-full rounded-md border border-input bg-card px-2 text-[length:var(--font-size-base)] focus-visible:border-ring disabled:opacity-50";
const labelClass = "block space-y-1 text-xs font-medium";

const SessionPicker = ({ id, onChange }: { id: string; onChange: (id: string) => void }) => {
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const query = useSessionsList({ page, pageSize: 10, search, sort: "lastActivityAt", direction: "desc" });

  return (
    <div className="space-y-2">
      <label className={labelClass}>
        Search sessions
        <Input
          placeholder="Title, project, or session ID"
          value={search}
          onChange={(event) => {
            setSearch(event.target.value);
            setPage(1);
          }}
        />
      </label>
      <label className={labelClass}>
        Session
        <select className={selectClass} value={id} onChange={(event) => onChange(event.target.value)}>
          <option value="">Select a session</option>
          {id && !query.data?.items.some((session) => session.id === id) && <option value={id}>{id}</option>}
          {query.data?.items.map((session) => (
            <option key={session.id} value={session.id}>
              {session.title || session.id} · {session.source} · {new Date(session.startedAt).toLocaleDateString()}
            </option>
          ))}
        </select>
      </label>
      {query.isPending && (
        <p role="status" className="text-xs text-muted-foreground">
          Loading sessions…
        </p>
      )}
      {query.isError && (
        <QueryErrorAlert title="Could not load sessions" error={query.error} onRetry={() => void query.refetch()} />
      )}
      {query.data && !query.isError && <PaginationBar {...query.data} onPageChange={setPage} />}
    </div>
  );
};

const ProjectPicker = ({ id, onChange }: { id: string; onChange: (id: string) => void }) => {
  const query = useQuery({ queryKey: ["evolve", "projects"], queryFn: ({ signal }) => evolveApi.projects(signal) });
  const names = new Map<string, number>();
  for (const project of query.data ?? []) {
    const name = project.name.toLowerCase();
    names.set(name, (names.get(name) ?? 0) + 1);
  }
  return (
    <div className="space-y-2">
      <label className={labelClass}>
        Project
        <select className={selectClass} value={id} onChange={(event) => onChange(event.target.value)}>
          <option value="">Select a project</option>
          {query.data?.map((project) => (
            <option key={project.id} value={project.id}>
              {project.name}
              {(names.get(project.name.toLowerCase()) ?? 0) > 1 ? ` (${project.id.slice(0, 8)})` : ""}
              {` · ${project.sessionCount} ${project.sessionCount === 1 ? "session" : "sessions"}`}
            </option>
          ))}
        </select>
      </label>
      {query.isPending && (
        <p role="status" className="text-xs text-muted-foreground">
          Loading projects…
        </p>
      )}
      {query.isError && (
        <QueryErrorAlert title="Could not load projects" error={query.error} onRetry={() => void query.refetch()} />
      )}
      {query.data?.length === 0 && (
        <p className="text-xs text-muted-foreground">No sessions have a recorded project folder.</p>
      )}
    </div>
  );
};

const EvolvePage = () => {
  const { sessionId: initialSession } = useSearch({ from: "/evolve" });
  return <EvolveForm key={initialSession} initialSession={initialSession} />;
};

const EvolveForm = ({ initialSession }: { initialSession?: string }) => {
  const [scope, setScope] = useState<"session" | "project">(initialSession ? "session" : "project");
  const [sessionId, setSessionId] = useState(initialSession ?? "");
  const [projectId, setProjectId] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [cli, setCli] = useState<"claude" | "copilot">("copilot");
  const [consent, setConsent] = useState(false);
  const analysis = useMutation({ mutationFn: evolveApi.analyze });
  const analyzeButton = useRef<HTMLButtonElement>(null);
  const start = from ? new Date(from) : undefined;
  const end = to ? new Date(to) : undefined;
  const invalidRange = start && end && start > end;
  const scopeId = scope === "session" ? sessionId : projectId;

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!scopeId || invalidRange || analysis.isPending) return;
    analysis.mutate({
      ...(scope === "session" ? { sessionId } : { projectId }),
      from: start?.toISOString(),
      to: end?.toISOString(),
      cli,
      consent,
    });
  }

  // The server starts no CLI for fewer than two requests, and answers 0 when a project has them from one session only.
  const nothingSent = analysis.data !== undefined && analysis.data.requestsAnalyzed < 2;

  return (
    <div className="space-y-3">
      <PageHeader title="Evolve" description="Find recurring requests that could become reusable skills." />
      <Card>
        <CardHeader>
          <CardTitle>Find skill opportunities</CardTitle>
          <CardDescription>
            Find recurring tasks in your requests and turn them into reusable skill instructions.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={submit}>
            <fieldset disabled={analysis.isPending} className="space-y-3">
              <label className={labelClass}>
                Scope
                <select
                  className={selectClass}
                  value={scope}
                  onChange={(event) => {
                    setScope(event.target.value === "session" ? "session" : "project");
                    analysis.reset();
                  }}
                >
                  <option value="project">Project</option>
                  <option value="session">Single session</option>
                </select>
              </label>
              {scope === "session" ? (
                <SessionPicker
                  id={sessionId}
                  onChange={(id) => {
                    setSessionId(id);
                    analysis.reset();
                  }}
                />
              ) : (
                <ProjectPicker
                  id={projectId}
                  onChange={(id) => {
                    setProjectId(id);
                    analysis.reset();
                  }}
                />
              )}
              <label className={labelClass}>
                Local CLI
                <select
                  className={selectClass}
                  value={cli}
                  onChange={(event) => {
                    setCli(event.target.value === "claude" ? "claude" : "copilot");
                    setConsent(false);
                    analysis.reset();
                  }}
                >
                  <option value="copilot">GitHub Copilot CLI</option>
                  <option value="claude">Claude Code CLI</option>
                </select>
              </label>
              <div className="grid gap-3 sm:grid-cols-2">
                <label className={labelClass}>
                  From (optional)
                  <Input
                    type="datetime-local"
                    value={from}
                    onChange={(event) => {
                      setFrom(event.target.value);
                      analysis.reset();
                    }}
                  />
                </label>
                <label className={labelClass}>
                  To (optional)
                  <Input
                    type="datetime-local"
                    value={to}
                    onChange={(event) => {
                      setTo(event.target.value);
                      analysis.reset();
                    }}
                  />
                </label>
              </div>
              <p className="text-xs text-muted-foreground">
                Times are local and filter individual requests, not session start dates.
              </p>
              <label className="flex items-start gap-2">
                <Checkbox
                  checked={consent}
                  onChange={(event) => {
                    setConsent(event.target.checked);
                    analysis.reset();
                  }}
                  className="mt-1"
                  aria-describedby="evolve-provider-remark"
                />
                <span>
                  I consent to sending the selected user requests to the installed{" "}
                  {cli === "claude" ? "Claude Code" : "GitHub Copilot"} CLI for analysis. The CLI may send them to its
                  configured AI service and retain its own session history. Session Insights does not call an AI web API
                  directly.
                </span>
              </label>
              <p id="evolve-provider-remark" className="text-xs text-muted-foreground">
                Where the requests go depends on how the {cli === "claude" ? "Claude Code" : "GitHub Copilot"} CLI is
                configured. By default it sends them to{" "}
                {cli === "claude" ? "Anthropic's service" : "GitHub's Copilot service"}, but you or your organization
                can configure it to use another AI provider. Session Insights does not check that configuration. The CLI
                also gets which requests come from the same session. Session Insights does not add the name or ID of
                that session.
              </p>
              {invalidRange && (
                <p role="alert" className="flex items-center gap-1 text-xs text-destructive">
                  <CircleAlert className="size-3.5" aria-hidden />
                  The start time must be on or before the end time.
                </p>
              )}
            </fieldset>
            <div className="mt-3 space-y-2">
              <Button
                ref={analyzeButton}
                type="submit"
                icon={<Lightbulb />}
                state={analysis.isPending ? "busy" : analysis.isSuccess ? "done" : analysis.isError ? "failed" : "idle"}
                disabled={!scopeId || !consent || invalidRange}
              >
                {analysis.isPending ? "Analyzing…" : analysis.isSuccess ? "Analyze again" : "Analyze"}
              </Button>
              {analysis.isError && (
                <QueryErrorAlert
                  title="Could not analyze skill opportunities"
                  error={analysis.error}
                  onRetry={() => {
                    // The alert and its button go away on retry: keep keyboard focus on the Analyze button.
                    analyzeButton.current?.focus();
                    if (analysis.variables) analysis.mutate(analysis.variables);
                  }}
                />
              )}
              {isApiError(analysis.error) && analysis.error.savedCopyMayRemain && (
                <SavedCopyNotice folder="ai-session-stats-evolve" />
              )}
            </div>
          </form>
        </CardContent>
      </Card>
      {analysis.data && (
        <section className="space-y-3" aria-labelledby="evolve-results">
          <h2 id="evolve-results" className="text-[13px] font-semibold">
            Skill opportunities
          </h2>
          <p role="status" className="text-xs text-muted-foreground">
            {nothingSent ? (
              "Nothing was sent to the CLI."
            ) : (
              <>
                Analyzed {analysis.data.requestsAnalyzed} requests from {analysis.data.sessionsScanned}{" "}
                {analysis.data.sessionsScanned === 1 ? "session" : "sessions"} using the local CLI.
                {analysis.data.sampled ? " The most recent requests were sampled." : ""}
              </>
            )}
          </p>
          {analysis.data.savedCopyMayRemain && <SavedCopyNotice folder="ai-session-stats-evolve" />}
          {analysis.data.opportunities.length === 0 && (
            <div className="flex flex-col items-center gap-1 rounded-lg border border-dashed p-6 text-center">
              <Lightbulb className="size-5 text-subtle-foreground" aria-hidden />
              <p className="font-semibold">No skill opportunities found</p>
              <p className="text-muted-foreground">
                {nothingSent && scope === "project" ? (
                  "A project analysis needs at least two requests, from at least two sessions. It uses the 60 most recent requests in the range. Try another range."
                ) : (
                  <>
                    No repeated task patterns were strong enough to turn into a skill.{" "}
                    {nothingSent && "An analysis needs at least two requests. "}
                    {scope === "project"
                      ? "In a project, a pattern must come back in at least two sessions. Try another range."
                      : "Try a wider range or analyze a whole project."}
                  </>
                )}
              </p>
            </div>
          )}
          {analysis.data.opportunities.map((opportunity) => (
            <Card key={opportunity.id}>
              <CardHeader>
                <div className="flex flex-wrap items-center gap-2">
                  <CardTitle>{opportunity.title}</CardTitle>
                  {opportunity.singleSession && <Badge variant="neutral">Single session</Badge>}
                  {!opportunity.generalised && <Badge variant="warning">May contain project details</Badge>}
                </div>
                <CardDescription>
                  {opportunity.occurrences} requests across {opportunity.sessionCount}{" "}
                  {opportunity.sessionCount === 1 ? "session" : "sessions"}
                </CardDescription>
              </CardHeader>
              <CardContent className="space-y-3">
                <p>{opportunity.outline}</p>
                <div>
                  <h3 className="text-xs font-medium text-subtle-foreground">Suggested skill</h3>
                  <pre className="mt-2 max-h-96 overflow-auto whitespace-pre-wrap rounded-md border bg-muted p-3 font-mono text-[11.5px]">
                    {opportunity.instructions}
                  </pre>
                </div>
                <div>
                  <h3 className="text-xs font-medium text-subtle-foreground">Supporting sessions</h3>
                  <ul className="mt-1 list-disc space-y-1 pl-5">
                    {opportunity.evidence.map((entry) => (
                      <li key={entry.sessionId}>
                        <Link
                          className="break-words text-brand underline-offset-2 hover:underline"
                          to="/sessions/$sessionId"
                          params={{ sessionId: entry.sessionId }}
                        >
                          {entry.title || entry.sessionId}
                        </Link>{" "}
                        ({entry.occurrences})
                      </li>
                    ))}
                  </ul>
                  {opportunity.sessionCount > opportunity.evidence.length && (
                    <p className="mt-1 text-xs text-muted-foreground">
                      Showing the top {opportunity.evidence.length} supporting sessions.
                    </p>
                  )}
                </div>
              </CardContent>
            </Card>
          ))}
        </section>
      )}
    </div>
  );
};

export default EvolvePage;
