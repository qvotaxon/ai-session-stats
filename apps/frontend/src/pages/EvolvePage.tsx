import { useMutation } from "@tanstack/react-query";
import { Link, useSearch } from "@tanstack/react-router";
import { CircleAlert, Lightbulb } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { SavedCopyNotice } from "@/common/SavedCopyNotice";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { evolveApi } from "@/features/evolve/evolveApi";
import { EvolveSendDetails } from "@/features/evolve/EvolveSendDetails";
import { useEvolveProjects } from "@/features/evolve/useEvolveProjects";
import { useEvolveSources } from "@/features/evolve/useEvolveSources";
import { isApiError } from "@/infrastructure/api";
import { PaginationBar } from "@/features/sessions/components/PaginationBar";
import { useSessionsList } from "@/features/sessions/hooks/useSessions";
import type { SessionSource } from "@/features/sessions/schemas";
import { OwnFolderWarning } from "@/features/usage-history/components/OwnFolderWarning";
import { useFlaggedFolders } from "@/features/usage-history/useFlaggedFolders";
import { formatInteger } from "@/lib/format";

const selectClass =
  "h-(--control-height) w-full rounded-md border border-input bg-card px-2 text-[length:var(--font-size-base)] focus-visible:border-ring disabled:opacity-50";
const labelClass = "block space-y-1 text-xs font-medium";

const SessionPicker = ({ id, onChange }: { id: string; onChange: (id: string, source?: SessionSource) => void }) => {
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
        <select
          className={selectClass}
          value={id}
          onChange={(event) =>
            onChange(event.target.value, query.data?.items.find((item) => item.id === event.target.value)?.source)
          }
        >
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
  const query = useEvolveProjects();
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
  const [listedSource, setListedSource] = useState<SessionSource>();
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
  const { sources, counts, projectGone } = useEvolveSources(scope, sessionId, projectId, listedSource);
  const flagged = useFlaggedFolders(sources);
  // A reload of the project list can change what is sent without a click: a consent does not carry over (#958).
  const projectSources = scope === "project" ? sources.join() : "";
  const [shownSources, setShownSources] = useState(projectSources);
  if (projectSources !== shownSources) {
    setShownSources(projectSources);
    setConsent(false);
  }
  if (projectGone) setProjectId("");

  // A consent covers what was on screen when it was given, so every change of what is sent takes it back (#958).
  function changeSent() {
    setConsent(false);
    analysis.reset();
  }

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
                    changeSent();
                  }}
                >
                  <option value="project">Project</option>
                  <option value="session">Single session</option>
                </select>
              </label>
              {scope === "session" ? (
                <SessionPicker
                  id={sessionId}
                  onChange={(id, source) => {
                    setSessionId(id);
                    setListedSource(source);
                    changeSent();
                  }}
                />
              ) : (
                <ProjectPicker
                  id={projectId}
                  onChange={(id) => {
                    setProjectId(id);
                    changeSent();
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
                    changeSent();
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
                      changeSent();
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
                      changeSent();
                    }}
                  />
                </label>
              </div>
              <p className="text-xs text-muted-foreground">
                Times are local and filter individual requests, not session start dates.
              </p>
              <OwnFolderWarning id="evolve-folder-warning" sources={flagged} />
              <label className="flex items-start gap-2">
                <Checkbox
                  checked={consent}
                  onChange={(event) => {
                    setConsent(event.target.checked);
                    analysis.reset();
                  }}
                  className="mt-1"
                  aria-describedby="evolve-send-text evolve-folder-warning"
                />
                <span>
                  I consent to sending up to 60 of the selected requests (the first 1,000 characters of each) through
                  the {cli === "claude" ? "Claude Code" : "GitHub Copilot"} CLI to the AI provider it is set up to use (
                  {cli === "claude" ? "Anthropic" : "GitHub"} by default).
                </span>
              </label>
              <div id="evolve-send-text" className="space-y-1 text-xs text-muted-foreground">
                <p>
                  Session Insights filters nothing out, so a password, another person&apos;s name or a file path in
                  those requests goes along. The provider may be outside the EU and can keep a copy.
                </p>
                {counts && counts.claude > 0 && counts.copilot > 0 && (
                  <p>
                    {`This project has ${formatInteger(counts.claude)} Claude Code and ${formatInteger(counts.copilot)} Copilot CLI sessions; a run can use requests from both, within the times you choose, and sends them all through the CLI you chose.`}
                  </p>
                )}
              </div>
              {invalidRange && (
                <p role="alert" className="flex items-center gap-1 text-xs text-destructive">
                  <CircleAlert className="size-3.5" aria-hidden />
                  The start time must be on or before the end time.
                </p>
              )}
            </fieldset>
            <div className="mt-3 space-y-2">
              {/* Outside the fieldset: it must stay readable while a run is busy. */}
              <EvolveSendDetails cli={cli} />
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
                  // Without a consent there is nothing to repeat: a reload can have taken it back.
                  onRetry={
                    consent
                      ? () => {
                          // The alert and its button go away on retry: keep keyboard focus on the Analyze button.
                          analyzeButton.current?.focus();
                          if (analysis.variables) analysis.mutate(analysis.variables);
                        }
                      : undefined
                  }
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
            Analyzed {analysis.data.requestsAnalyzed} requests from {analysis.data.sessionsScanned}{" "}
            {analysis.data.sessionsScanned === 1 ? "session" : "sessions"} using the local CLI.
            {analysis.data.sampled ? " The most recent requests were sampled." : ""}
          </p>
          {analysis.data.savedCopyMayRemain && <SavedCopyNotice folder="ai-session-stats-evolve" />}
          {analysis.data.opportunities.length === 0 && (
            <div className="flex flex-col items-center gap-1 rounded-lg border border-dashed p-6 text-center">
              <Lightbulb className="size-5 text-subtle-foreground" aria-hidden />
              <p className="font-semibold">No skill opportunities found</p>
              <p className="text-muted-foreground">
                No repeated task patterns were strong enough to turn into a skill. Try a wider range or analyze a whole
                project.
              </p>
            </div>
          )}
          {analysis.data.opportunities.map((opportunity) => (
            <Card key={opportunity.id}>
              <CardHeader>
                <CardTitle>{opportunity.title}</CardTitle>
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
