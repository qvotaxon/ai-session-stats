// Deterministic half of the weekly planning run (ADR-0018, issue #246).
//
// This file holds the pure model: the issue graph with its waves and blockers, the blocking chains, and the lists
// the status update needs (needs the owner, proposed next items, proposals). Every function takes plain data and
// returns plain data. Nothing here writes anything: a result is a proposal for a person, never an action.
//
// Gate 1 of ADR-0018 applies to every issue: only issues the repository owner authored enter the model, compared
// exactly and case-insensitively. Anything that cannot be read cleanly fails closed: a blocker with an unknown state
// still blocks, a blocker closed for any reason but `completed` is reported, and a pull request without a clear
// `isCrossRepository === false` is not the owner's.

import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { DETECTION_REASON_PREFIX, DRY_RUN_ARTIFACT, REASON } from './external-blockers.mjs';
import { ghApi as dependenciesApi } from './issue-dependencies.mjs';
import { prReferencesIssue } from './issue-housekeeping.mjs';
import { MARKER, agentReadyCandidate, backlogProjectUrl, eligibleForProject, missingSections, planProjectFields, resolveDryRun, sanitizeText } from './issue-triage.mjs';

// Q7 thresholds. The status update and its tests read them from here.
export const EPIC_STALE_WEEKS = 4;
export const NEXT_PER_WAVE = 3;
export const MAX_BODY_CHARS = 20000;
export const MAX_PER_CATEGORY = 10;
// ADR-0018 caps a run at 50 Project writes: this many for adding items and filling fields (the sync), and one more
// for the weekly status update, which is its own single write and not counted here.
export const MAX_PROJECT_WRITES = 49;

// An issue with one of these labels is never proposed as a next item or as an agent-ready candidate.
const NOT_PROPOSABLE = Object.freeze(['blocked:external', 'status:blocked', 'status:in-progress', 'needs-human-decision']);
const PRIORITIES = Object.freeze(['must', 'should', 'could']);

const sameLogin = (a, b) => String(a ?? '').toLowerCase() === String(b ?? '').toLowerCase();
const byNumber = (a, b) => a - b;

// A wave is a milestone titled exactly "Wave N" that is also an option of the Project's Wave field.
export function waveOf(milestoneTitle, optionNames) {
  const title = String(milestoneTitle ?? '');
  return /^Wave [0-9]+$/.test(title) && optionNames.includes(title) ? title : null;
}

const waveRank = (wave) => (wave === null ? Number.POSITIVE_INFINITY : Number(wave.slice('Wave '.length)));

// `toBlocker` (issue-dependencies.mjs) gives `#n` for this repository and `owner/repo#n` for another one.
// A ref that is missing or unreadable counts as foreign, so the issue stays blocked.
const isForeign = (blocker) => !/^#\d+$/.test(String(blocker.ref ?? ''));

// issues: { number, title, state, stateReason, author, labels (names), milestone (title), body, isPullRequest }.
// blockers: issue number -> the `toBlocker` objects `{ id, number, state, stateReason, ref }` of depsApi.blockedBy.
// subIssues: epic number -> the epic's sub-issues, passed through for the epic checks.
export function buildModel({ issues, blockers = {}, subIssues = {}, owner, waveOptions = [] }) {
  const nodes = issues
    .filter((item) => !item.isPullRequest && sameLogin(item.author, owner))
    .map((item) => {
      const labels = [...(item.labels ?? [])];
      const all = (blockers[item.number] ?? []).map((blocker) => ({ ...blocker, foreign: isForeign(blocker) }));
      const children = subIssues[item.number] ?? [];
      return {
        number: item.number,
        title: item.title,
        state: item.state,
        stateReason: item.stateReason ?? null,
        closedAt: item.closedAt ?? null,
        labels,
        milestone: item.milestone ?? null,
        wave: waveOf(item.milestone, waveOptions),
        body: item.body ?? '',
        // An epic has the exact label `type:epic` (no other label counts) or at least one sub-issue.
        isEpic: labels.includes('type:epic') || children.length > 0,
        subIssues: children,
        blockers: all,
        // Anything not clearly closed still blocks.
        openBlockers: all.filter((blocker) => blocker.state !== 'closed'),
        closedNotCompleted: all.filter((blocker) => blocker.state === 'closed' && blocker.stateReason !== 'completed'),
      };
    })
    .sort((a, b) => a.number - b.number);
  return {
    owner,
    issues: nodes,
    open: nodes.filter((node) => node.state === 'open'),
    byNumber: new Map(nodes.map((node) => [node.number, node])),
  };
}

// The longest chain of open blockers per wave, the cycles, the wave inversions, the open blockers in other
// repositories, and the blockers closed without `completed`.
export function blockingChains(model) {
  const edges = new Map(
    model.open.map((node) => [
      node.number,
      node.openBlockers
        .filter((blocker) => !blocker.foreign && model.byNumber.get(blocker.number)?.state === 'open')
        .map((blocker) => blocker.number)
        .sort(byNumber),
    ]),
  );

  const visiting = new Set();
  const paths = new Map();
  const cycles = new Map();
  const visit = (number, stack) => {
    if (paths.has(number)) return paths.get(number);
    visiting.add(number);
    stack.push(number);
    let tail = [];
    for (const next of edges.get(number)) {
      if (visiting.has(next)) {
        const cycle = stack.slice(stack.indexOf(next));
        const start = cycle.indexOf(Math.min(...cycle));
        const canonical = [...cycle.slice(start), ...cycle.slice(0, start)];
        cycles.set(canonical.join(','), canonical);
        continue;
      }
      const candidate = visit(next, stack);
      if (candidate.length > tail.length) tail = candidate;
    }
    stack.pop();
    visiting.delete(number);
    const path = [number, ...tail];
    paths.set(number, path);
    return path;
  };
  for (const node of model.open) visit(node.number, []);

  const longest = new Map();
  for (const node of model.open) {
    const path = paths.get(node.number);
    const current = longest.get(node.wave);
    if (path.length >= 2 && (!current || path.length > current.length)) longest.set(node.wave, path);
  }
  const chains = [...longest]
    .map(([wave, path]) => ({ wave, length: path.length, path }))
    .sort((a, b) => waveRank(a.wave) - waveRank(b.wave));

  const inversions = [];
  for (const node of model.open) {
    if (node.wave === null) continue;
    for (const number of edges.get(node.number)) {
      const blocker = model.byNumber.get(number);
      // A blocker without a wave ranks after every wave.
      if (waveRank(blocker.wave) > waveRank(node.wave)) {
        inversions.push({ issue: node.number, wave: node.wave, blocker: number, blockerWave: blocker.wave });
      }
    }
  }

  const foreignBlockers = model.open.flatMap((node) =>
    node.openBlockers.filter((blocker) => blocker.foreign).map((blocker) => ({ issue: node.number, blocker: blocker.ref })),
  );
  const closedNotCompleted = model.open.flatMap((node) =>
    node.closedNotCompleted.map((blocker) => ({ issue: node.number, blocker: blocker.ref, stateReason: blocker.stateReason })),
  );
  // The label says blocked, but no native blocker is recorded: the owner either adds the blocker or drops the label.
  const blockedWithoutBlocker = model.open
    .filter((node) => node.labels.includes('status:blocked') && node.blockers.length === 0)
    .map((node) => ({ number: node.number, title: node.title }));

  return {
    chains,
    cycles: [...cycles.values()].sort((a, b) => a[0] - b[0]),
    inversions,
    foreignBlockers,
    closedNotCompleted,
    blockedWithoutBlocker,
  };
}

// ---- needs the owner, next items, proposals ----

const hasNotProposableLabel = (node) => node.labels.some((label) => NOT_PROPOSABLE.includes(label));

function priorityOf(node) {
  const ranks = node.labels
    .filter((label) => label.startsWith('priority:'))
    .map((label) => PRIORITIES.indexOf(label.slice('priority:'.length)))
    .filter((rank) => rank >= 0);
  return ranks.length ? PRIORITIES[Math.min(...ranks)] : null;
}
const priorityRank = (node) => {
  const priority = priorityOf(node);
  return priority === null ? PRIORITIES.length : PRIORITIES.indexOf(priority);
};
const effortOf = (node) => node.labels.filter((label) => label.startsWith('effort:')).sort()[0] ?? null;

// Candidates for `agent-ready`: only a proposal, nothing adds the label.
const agentReadyCandidates = (model) =>
  model.open.filter(
    (node) =>
      agentReadyCandidate(node) &&
      !hasNotProposableLabel(node) &&
      node.openBlockers.length === 0 &&
      node.closedNotCompleted.length === 0,
  );

const reference = (node) => ({ number: node.number, title: node.title });

// A draft pull request of the owner whose FIRST body line starts with `Fixes #n` is waiting to be marked ready
// (AGENTS.md: `Refs #n` until the review gate has passed). prs: `gh pr list --json` objects.
const isOwnerPr = (pr, owner) => pr.isCrossRepository === false && sameLogin(pr.author?.login, owner);
const isWaitingPr = (pr, owner) => pr.isDraft === true && isOwnerPr(pr, owner) && /^Fixes #\d+/.test(String(pr.body ?? '').split(/\r?\n/)[0]);

export function needsOwner({ model, prs }) {
  return {
    needsHumanDecision: model.open.filter((node) => node.labels.includes('needs-human-decision')).map(reference),
    agentReadyCandidates: agentReadyCandidates(model).map(reference),
    pullRequestsWaiting: prs
      .filter((pr) => isWaitingPr(pr, model.owner))
      .map((pr) => ({ number: pr.number, title: pr.title }))
      .sort((a, b) => a.number - b.number),
    // Epics are left out: an epic body is a list of its sub-issues, not a task (owner decision pending, default).
    bodiesToRewrite: model.open
      .filter((node) => !node.isEpic)
      .map((node) => ({ number: node.number, title: node.title, missing: missingSections(node.body) }))
      .filter((entry) => entry.missing.length > 0),
    closedBlockers: model.open.flatMap((node) =>
      node.closedNotCompleted.map((blocker) => ({ issue: node.number, blocker: blocker.ref, stateReason: blocker.stateReason })),
    ),
  };
}

// Per wave, the open issues to pick up next: not an epic, not blocked or in progress, no open native blocker.
// Sorted by priority (must, should, could, none), then number. Effort is shown and never used for ranking.
export function nextPerWave(model, { limit = NEXT_PER_WAVE } = {}) {
  const byWave = new Map();
  for (const node of model.open) {
    if (node.wave === null || node.isEpic || hasNotProposableLabel(node) || node.openBlockers.length > 0) continue;
    byWave.set(node.wave, [...(byWave.get(node.wave) ?? []), node]);
  }
  return [...byWave]
    .sort(([a], [b]) => waveRank(a) - waveRank(b))
    .map(([wave, nodes]) => ({
      wave,
      items: nodes
        .sort((a, b) => priorityRank(a) - priorityRank(b) || a.number - b.number)
        .slice(0, limit)
        .map((node) => ({ number: node.number, title: node.title, priority: priorityOf(node), effort: effortOf(node) })),
    }));
}

// Proposals for the owner to accept or ignore. Each is data; the workflow changes no milestone, no priority and no
// label.
//  - waves: an open issue without a wave gets the highest wave among its open blockers, else the lowest open wave;
//  - priorityRaises: a blocker with a lower priority than an issue it blocks gets that issue's priority;
//  - agentReady: the agent-ready candidates.
// A wave is not proposed for an epic (label `type:epic` or sub-issues), an issue with a not-proposable label, an issue
// that is in progress (open owner pull request that references it, or `status:in-progress`), or a sub-issue whose
// parent epic has no wave yet: the epic is scheduled first. prs: `gh pr list --json` objects.
export function proposals(model, prs = []) {
  const openWaves = model.open.map((node) => node.wave).filter((wave) => wave !== null);
  const lowestOpen = openWaves.length ? openWaves.reduce((a, b) => (waveRank(b) < waveRank(a) ? b : a)) : null;
  const parentOf = new Map(model.issues.flatMap((node) => node.subIssues.map((sub) => [sub.number, node.number])));
  const waves = [];
  for (const node of model.open) {
    if (node.wave !== null || node.isEpic || hasNotProposableLabel(node) || expectedStatus(node, prs, model.owner) === 'In Progress') continue;
    if (parentOf.has(node.number) && model.byNumber.get(parentOf.get(node.number))?.wave === null) continue;
    const blockerWaves = node.openBlockers
      .map((blocker) => (blocker.foreign ? null : model.byNumber.get(blocker.number)?.wave ?? null))
      .filter((wave) => wave !== null);
    if (blockerWaves.length) {
      waves.push({ issue: node.number, wave: blockerWaves.reduce((a, b) => (waveRank(b) > waveRank(a) ? b : a)), reason: 'highest wave among its blockers' });
    } else if (lowestOpen !== null) {
      waves.push({ issue: node.number, wave: lowestOpen, reason: 'lowest open wave' });
    }
  }

  const raises = new Map();
  for (const node of model.open) {
    for (const blocker of node.openBlockers) {
      const target = blocker.foreign ? undefined : model.byNumber.get(blocker.number);
      if (!target || target.state !== 'open' || priorityRank(target) <= priorityRank(node)) continue;
      const current = raises.get(target.number);
      if (!current || priorityRank(node) < priorityRank(model.byNumber.get(current.because))) {
        raises.set(target.number, { issue: target.number, from: priorityOf(target), to: priorityOf(node), because: node.number });
      }
    }
  }

  return {
    waves,
    priorityRaises: [...raises.values()].sort((a, b) => a.issue - b.issue),
    agentReady: agentReadyCandidates(model).map(reference),
  };
}

// ---- week facts, drift and upstream runs ----

const DAY = 24 * 3600 * 1000;
const MINUTE = 60 * 1000;

// The reported week runs Monday 00:00 UTC to the next Monday 00:00 UTC. `weekEnd` is the latest such Monday at or
// before `now`, so every run between two Mondays reports the same week. Only UTC methods: no time zone matters.
export function weekWindow(now) {
  const time = new Date(now);
  const sinceMonday = (time.getUTCDay() + 6) % 7;
  const weekEnd = new Date(Date.UTC(time.getUTCFullYear(), time.getUTCMonth(), time.getUTCDate() - sinceMonday));
  const weekStart = new Date(weekEnd.getTime() - 7 * DAY);
  return { weekStart, weekEnd, startDate: weekStart.toISOString().slice(0, 10) };
}

// weekStart <= time < weekEnd. An unreadable time is outside.
const inWindow = (iso, window) => {
  const time = Date.parse(iso);
  return time >= window.weekStart.getTime() && time < window.weekEnd.getTime();
};
const firstLine = (text) => String(text ?? '').split(/\r?\n/)[0];

// Issues closed as completed and owner pull requests merged inside the week. prs: `gh pr list --json` objects with
// `mergedAt`. Pull requests of bots and other repositories are left out.
export function doneThisWeek({ model, prs, window }) {
  return {
    issues: model.issues.filter((node) => node.state === 'closed' && node.stateReason === 'completed' && inWindow(node.closedAt, window)).map(reference),
    prs: prs
      .filter((pr) => isOwnerPr(pr, model.owner) && inWindow(pr.mergedAt, window))
      .map((pr) => ({ number: pr.number, title: pr.title }))
      .sort((a, b) => a.number - b.number),
  };
}

// Closures by a workflow. ADR-0018 leaves the login of the Actions token open, so a closure counts only when the
// closer is not the owner AND a comment that starts with the marker, written by someone other than the owner, came
// within the 10 minutes before it. That also leaves out a closure by the Project's auto-close, which posts no marker.
// Closed issues count: the gate is owner authorship only (the model), not open state.
//   closures: issue number -> { actor, at } of its closed event; comments: issue number -> [{ author, at, body }];
//   housekeepingActions: the `actions` of the housekeeping artifact (or null); only `action`, `kind` and `issue` are
//   read. resolved: numbers from resolvedBlockers; mergedPrs: merged pull requests; duplicateOf: issue -> number of
//   the canonical issue, from live data.
export function closedByWorkflows({ model, window, closures, comments = {}, housekeepingActions, resolved, mergedPrs, duplicateOf = {} }) {
  const actions = (housekeepingActions ?? []).filter((entry) => entry?.action === 'closed' && Number.isInteger(entry.issue));
  const kinds = new Map(actions.filter((entry) => entry.kind === 'duplicate' || entry.kind === 'completed').map((entry) => [entry.issue, entry.kind]));
  const byWorkflow = (node) => {
    const closure = closures[node.number];
    if (!closure || !inWindow(closure.at, window) || sameLogin(closure.actor, model.owner)) return false;
    const closedAt = Date.parse(closure.at);
    return (comments[node.number] ?? []).some((comment) => {
      const before = closedAt - Date.parse(comment.at);
      return !sameLogin(comment.author, model.owner) && firstLine(comment.body) === MARKER && before >= 0 && before <= 10 * MINUTE;
    });
  };
  const classOf = (node) => {
    if (resolved.includes(node.number)) return 'external blocker resolved';
    const kind = kinds.get(node.number);
    if (kind === 'duplicate') return Number.isInteger(duplicateOf[node.number]) ? `duplicate of #${duplicateOf[node.number]}` : 'duplicate';
    if (kind === 'completed') {
      const pr = mergedPrs.find((candidate) => isOwnerPr(candidate, model.owner) && prReferencesIssue(candidate, node.number));
      return pr ? `completed: merged PR #${pr.number}` : 'completed';
    }
    return node.stateReason ?? 'closed';
  };
  return {
    items: model.issues
      .filter((node) => node.state === 'closed' && byWorkflow(node))
      .map((node) => ({ number: node.number, title: node.title, class: classOf(node) })),
    reportedClosedButOpen: [...new Set(actions.map((entry) => entry.issue))]
      .filter((number) => model.byNumber.get(number)?.state === 'open')
      .sort(byNumber),
  };
}

// Blockers the workflows resolved in the week: a non-owner removed `blocked:external` (events: { issue, label,
// actor, at }), or the external-blockers artifact lists the issue (numbers only). Owner authorship gates it.
export function resolvedBlockers({ model, events, window, resolved }) {
  const numbers = new Set([
    ...events
      .filter((event) => event.label === 'blocked:external' && !sameLogin(event.actor, model.owner) && inWindow(event.at, window))
      .map((event) => event.issue),
    ...(resolved ?? []).map((entry) => entry?.issue),
  ]);
  return [...numbers]
    .filter((number) => Number.isInteger(number) && model.byNumber.has(number))
    .sort(byNumber)
    .map((number) => reference(model.byNumber.get(number)));
}

// What the Project's built-in automations should have set: closed is Done, an open issue with an open owner pull
// request that references it (or the status:in-progress label) is In Progress, anything else is Todo.
export function expectedStatus(node, prs, owner) {
  if (node.state === 'closed') return 'Done';
  const referenced = prs.some((pr) => pr.state === 'OPEN' && isOwnerPr(pr, owner) && prReferencesIssue(pr, node.number));
  return referenced || node.labels.includes('status:in-progress') ? 'In Progress' : 'Todo';
}

// project: issue number -> { Status, Wave } read from the Project. Wave is fill-only, so a Wave that is set and
// differs from the milestone is stale; an empty one is left to the sync.
export function statusDrift({ model, prs, project }) {
  const status = [];
  const wave = [];
  for (const node of model.issues) {
    const values = project[node.number];
    if (!values) continue;
    const expected = expectedStatus(node, prs, model.owner);
    const actual = values.Status || null;
    if (actual !== expected) status.push({ issue: node.number, expected, actual });
    if (node.wave !== null && values.Wave && values.Wave !== node.wave) wave.push({ issue: node.number, milestone: node.wave, actual: values.Wave });
  }
  return { status, wave };
}

// Open epics with no sub-issue, or none closed within EPIC_STALE_WEEKS.
export function epicsWithoutProgress({ model, now }) {
  const cutoff = new Date(now).getTime() - EPIC_STALE_WEEKS * 7 * DAY;
  return model.open
    .filter((node) => node.isEpic)
    .flatMap((epic) => {
      if (epic.subIssues.length === 0) return [{ issue: epic.number, reason: 'no sub-issues' }];
      const closed = epic.subIssues.filter((sub) => sub.state === 'closed').map((sub) => Date.parse(sub.closedAt));
      return closed.some((time) => time >= cutoff) ? [] : [{ issue: epic.number, reason: `no sub-issue closed in ${EPIC_STALE_WEEKS} weeks` }];
    });
}

// The one upstream lookup per workflow: the newest run created inside the reported week.
export function pickRun(runs, window) {
  return runs
    .filter((run) => inWindow(run.created_at, window))
    .reduce((best, run) => (!best || Date.parse(run.created_at) > Date.parse(best.created_at) ? run : best), null);
}

const CONCLUSIONS = Object.freeze(['success', 'failure', 'cancelled', 'skipped', 'timed_out', 'action_required', 'neutral', 'stale', 'startup_failure']);

// A run that is missing reads "not run this week", never "none". The conclusion is one of the GitHub values or "other".
// With no run to read, dryRuns and unreadable (counts of the week's runs that were skipped) say why: only dry runs
// existed, which is not the same as "not run".
export function upstreamStatus(run, { dryRun = false, dryRuns = 0, unreadable = 0 } = {}) {
  if (!run && dryRuns > 0) return { found: false, line: unreadable > 0 ? 'only dry or unreadable runs this week' : 'only dry runs this week' };
  if (!run && unreadable > 0) return { found: false, line: 'only unreadable runs this week' };
  if (!run) return { found: false, line: 'not run this week' };
  const conclusion = run.conclusion == null ? 'in progress' : CONCLUSIONS.includes(run.conclusion) ? run.conclusion : 'other';
  // A picked run is not the whole week when a run next to it could not be classified: say so.
  const notRead = unreadable > 0 ? `, ${unreadable} ${unreadable === 1 ? 'run' : 'runs'} not read (artifact list unreadable)` : '';
  return { found: true, conclusion, dryRun: dryRun === true, line: `${dryRun === true ? `${conclusion}, dry run` : conclusion}${notRead}` };
}

// The watch artifact exists only when the external-blockers `agent` job ran. jobs: the run's jobs (name, conclusion).
// When the agent ran but the watch artifact is missing, `watch_match` was skipped: nothing it could use was accepted. That
// reads "no watch match reported", except in two cases that stay "not available" (#485, owner decision):
//   - the detection job did not conclude success: `watch_match` is then skipped by its own gate, whatever the agent reported;
//   - the rejected report is present but has no readable count: the agent output could not be read, so nothing was validated.
// A missing report (the watch_rejected job was skipped) is not a reason: the line is then given without a count.
// rejectedReport: the parsed external-blockers-rejected artifact, or null.
export function watchState({ jobs, watchAvailable, rejectedReport = null }) {
  const job = (name) => (jobs ?? []).find((entry) => entry.name === name);
  const agent = job('agent');
  if (!agent) return 'not available';
  if (agent.conclusion === 'skipped') return 'no watch matches to check this week';
  if (watchAvailable) return 'available';
  const reportReadable = rejectedReport == null || (rejectedReport.readable === true && isCount(rejectedReport.rejected));
  return job('watch_match')?.conclusion === 'skipped' && job('detection')?.conclusion === 'success' && reportReadable ? 'no watch match reported' : 'not available';
}

const isCount = (value) => Number.isInteger(value) && value >= 0;

export const cap = (items, max = MAX_PER_CATEGORY) => ({ items: items.slice(0, max), more: Math.max(0, items.length - max) });
export const oneLine = (text) => String(text ?? '').replace(/[\r\n\t]+/g, ' ');
const safe = (text) => oneLine(sanitizeText(text, 200));

// Artifact reasons are free text from code or a model. Only these exact literals map to a label; anything else is
// "other", and the interpolated detection message is matched by its prefix.
const HOUSEKEEPING_REASONS = Object.freeze({
  'agent-ready together with needs-human-decision': 'agent-ready with needs-human-decision',
  'status:in-progress together with status:blocked': 'in progress with blocked',
  'status:blocked, but no open issue is named under Depends on': 'blocked without an open dependency',
});
// Keyed by the reason texts external-blockers.mjs writes (REASON), so a text cannot drift from its label.
const EXTERNAL_REASONS = Object.freeze({
  [REASON.upstreamUnreadable]: 'upstream item closed without completion or unreadable',
  [REASON.noReleaseLink]: 'no valid release link',
  [REASON.releaseNotCollected]: 'release not collected in this run',
  [REASON.releaseUnreadable]: 'release unreadable',
  [REASON.possibleMatch]: 'possible match, not verified',
  [REASON.foreignBlocker]: 'blocker in another repository not completed',
  [REASON.closureLimit]: 'closure limit reached',
  [REASON.heldByHand]: 'label changed by hand',
  [REASON.invalidIssueNumber]: 'invalid issue number',
  [REASON.duplicateMatch]: 'duplicate match',
  [REASON.notEligible]: 'not eligible',
});
const DETECTION_PREFIX = DETECTION_REASON_PREFIX;
const labelFor = (map, reason) => (Object.hasOwn(map, String(reason)) ? map[String(reason)] : 'other');
export const externalReason = (reason) => (String(reason ?? '').startsWith(DETECTION_PREFIX) ? 'detection not clean' : labelFor(EXTERNAL_REASONS, reason));

// The two counts of the watch line (#485). Rejected comes from one source: the rejected report when it holds a readable
// count, else the watch artifact; the two are never added. Skipped entries are only counted, by the label of the script's
// own reason (unknown text: other). Their issue numbers never pass through issueEntry, so `dropped` does not change.
export function watchCounts({ watch, rejectedReport }) {
  const fromReport = rejectedReport?.readable === true && isCount(rejectedReport.rejected) ? rejectedReport.rejected : null;
  const rejected = fromReport ?? (isCount(watch?.rejected) ? watch.rejected : null);
  const byLabel = {};
  const entries = Array.isArray(watch?.skipped) ? watch.skipped : [];
  for (const entry of entries) {
    const label = labelFor(EXTERNAL_REASONS, entry?.reason);
    byLabel[label] = (byLabel[label] ?? 0) + 1;
  }
  return { rejected, skipped: { total: entries.length, byLabel } };
}

// The watch line of the upstream section: the state, plus the counts when they are above 0. Both counts at 0 leave the
// line exactly as the state. Only integers and fixed labels are printed, so the suffix is one safe line.
export function watchLine({ jobs, watch, rejectedReport }) {
  const state = watchState({ jobs, watchAvailable: watch != null, rejectedReport });
  if (state !== 'available' && state !== 'no watch match reported') return state;
  const { rejected, skipped } = watchCounts({ watch, rejectedReport });
  const parts = Object.entries(skipped.byLabel)
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([label, count]) => `${label} ${count}`);
  return `${state}${rejected > 0 ? `, rejected by validation: ${rejected}` : ''}${skipped.total > 0 ? `, skipped: ${skipped.total} (${parts.join('; ')})` : ''}`;
}

// Findings of the week's housekeeping and external-blockers runs. From an artifact only issue numbers and fixed
// reasons are read (plus branch names, sanitised). Every number must be an open issue of the owner (gate 1) in the
// live model, and titles come from it; any other entry is dropped and counted. A null artifact is "not available".
export function upstreamFindings({ model, livePrs, housekeepingReport, upstream, watch }) {
  const open = new Set(model.open.map((node) => node.number));
  const list = (value) => (Array.isArray(value) ? value : []);
  let dropped = 0;
  const issueEntry = (number, extra = {}) => {
    if (!Number.isInteger(number) || !open.has(number)) {
      dropped += 1;
      return null;
    }
    return { number, title: model.byNumber.get(number).title, ...extra };
  };
  const prEntry = (number) => {
    const pr = livePrs.find((candidate) => candidate.number === number && candidate.state === 'OPEN' && isOwnerPr(candidate, model.owner));
    if (!pr) {
      dropped += 1;
      return null;
    }
    return { number, title: pr.title };
  };
  const category = (name, entries) => {
    const items = entries.filter(Boolean);
    return items.length ? { category: name, ...cap(items) } : null;
  };
  const housekeeping = housekeepingReport ?? {};
  const external = (name, extra) => [upstream, watch].flatMap((artifact) => list(artifact?.[name]).map((entry) => issueEntry(entry?.issue, extra(entry))));
  const needsOwner = [
    category('stale claim', list(housekeeping.staleClaims).map((entry) => issueEntry(entry?.number))),
    category('claim time unknown', list(housekeeping.claimTimeUnknown).map((number) => issueEntry(number))),
    category(
      'contradictory labels',
      list(housekeeping.contradictoryLabels).map((entry) => issueEntry(entry?.number, { reasons: list(entry?.reasons).map((reason) => labelFor(HOUSEKEEPING_REASONS, reason)) })),
    ),
    category('stale draft pull request', list(housekeeping.staleDraftPrs).map((entry) => prEntry(entry?.number))),
    category('please check', external('check', (entry) => ({ reason: externalReason(entry?.reason) }))),
    category('held', external('held', (entry) => ({ reason: externalReason(entry?.reason) }))),
    category('failed', external('failed', () => ({ reason: 'failed' }))),
  ].filter(Boolean);
  const risks = [
    category('inactive issue', list(housekeeping.inactiveIssues).map((entry) => issueEntry(entry?.number))),
    category(
      'stale branch',
      list(housekeeping.staleBranches).map((entry) => ({ branch: safe(entry?.name) })),
    ),
  ].filter(Boolean);
  return {
    needsOwner,
    risks,
    dropped,
    available: { housekeeping: housekeepingReport != null, upstream: upstream != null, watch: watch != null },
  };
}

// ---- the status update ----

const refText = (ref) => (/^#\d+$/.test(String(ref)) ? ref : 'an issue in another repository');
const ref = (item) => `#${item.number} ${safe(item.title)}`.trim();
const bullets = (label, items, format) => {
  const { items: shown, more } = cap(items);
  const prefix = label ? `- ${label}: ` : '- ';
  return [...shown.map((item) => `${prefix}${format(item)}`), ...(more ? [`${prefix}and ${more} more`] : [])];
};
const findingLines = (entry) => [
  ...entry.items.map((item) => {
    if (item.branch !== undefined) return `- ${entry.category}: ${item.branch}`;
    const reasons = item.reasons?.length ? ` (${item.reasons.join('; ')})` : item.reason ? ` (${item.reason})` : '';
    return `- ${entry.category}: ${ref(item)}${reasons}`;
  }),
  ...(entry.more ? [`- ${entry.category}: and ${entry.more} more`] : []),
];

const WRITES_HEADING = '### Project writes';

// Cuts the body to `max` characters at a line break and ends it with "and N more". Lines 1 and 2 always stay.
function fit(lines, max) {
  if (lines.join('\n').length <= max) return lines.join('\n');
  const reserve = `and ${lines.length} more`.length;
  const kept = [];
  let used = 0;
  for (const [index, line] of lines.entries()) {
    if (index >= 2 && used + line.length + 1 + reserve > max) {
      kept.push(`and ${lines.length - index} more`);
      break;
    }
    kept.push(line);
    used += line.length + 1;
  }
  return kept.join('\n');
}

// facts: { done, closed, resolved, needs, findings, next, proposals, chains, epics, drift, upstream }, built from
// the functions above. writes: { sync, lines } of the sync (see syncLine; lines are its per-item lines). Line 1 is the marker; every quoted string passes safe().
// previous: the runs of the stored update this body replaces (parseProjectWrites), merged into Project writes. The
// body stays within max by cutting the sections above Project writes; when Project writes alone does not fit, it throws.
export function renderStatusUpdate(model, facts, writes, { week, max = MAX_BODY_CHARS, dryRun = false, previous = [], hideEarlier = false }) {
  const lines = [MARKER, `Week of ${week.startDate}`, ''];
  const section = (heading, body) => lines.push(`### ${heading}`, ...(body.length ? body : ['none']), '');
  const titleOf = (number) => model.byNumber.get(number)?.title ?? '';
  const { needs, findings, upstream } = facts;

  section('Done this week', [...bullets(null, facts.done.issues, ref), ...bullets('pull request', facts.done.prs, ref)]);
  section('Closed by the workflows', [
    ...bullets(null, facts.closed.items, (item) => `${ref(item)}: ${safe(item.class)}`),
    ...bullets('reported closed, but open', facts.closed.reportedClosedButOpen, (number) => ref({ number, title: titleOf(number) })),
  ]);
  // Without a live run to read, the list holds only what the events found, empty or not: the note says so. The plain
  // line is no bullet, so it counts as no item.
  const resolvedNote = upstream.externalBlockers.found === false && upstream.externalBlockers.line.startsWith('only ') ? [`no run read: ${upstream.externalBlockers.line}, see Upstream runs`] : [];
  section('Resolved external blockers', [...bullets(null, facts.resolved, ref), ...resolvedNote]);
  section('Needs the owner', [
    ...bullets('needs-human-decision', needs.needsHumanDecision, ref),
    ...bullets('agent-ready candidate', needs.agentReadyCandidates, ref),
    ...bullets('pull request waiting to be marked ready', needs.pullRequestsWaiting, ref),
    ...bullets('body needs a rewrite', needs.bodiesToRewrite, (item) => `${ref(item)} (missing ${item.missing.join(', ')})`),
    ...bullets('blocker closed but not completed', needs.closedBlockers, (item) => `#${item.issue} is blocked by ${refText(item.blocker)}`),
    ...findings.needsOwner.flatMap(findingLines),
  ]);
  section('Proposed next items per wave', [
    ...facts.next.flatMap((entry) =>
      bullets(entry.wave, entry.items, (item) => `${ref(item)} (${[item.priority ?? 'no priority', item.effort].filter(Boolean).join(', ')})`),
    ),
    ...bullets('proposal', facts.proposals.waves, (item) => `put #${item.issue} in ${item.wave} (${item.reason})`),
    ...bullets(
      'proposal',
      facts.proposals.priorityRaises,
      (item) => `raise #${item.issue} from ${item.from ? `priority:${item.from}` : 'no priority'} to priority:${item.to} (it blocks #${item.because})`,
    ),
  ]);
  section('Risks', [
    ...bullets(null, facts.chains.chains, (chain) => `longest blocking chain in ${chain.wave ?? 'no wave'}: ${chain.path.map((number) => `#${number}`).join(', ')} (${chain.length} issues)`),
    ...bullets('cycle', facts.chains.cycles, (cycle) => cycle.map((number) => `#${number}`).join(', ')),
    ...bullets('inversion', facts.chains.inversions, (item) => `#${item.issue} (${item.wave}) is blocked by #${item.blocker} (${item.blockerWave ?? 'no wave'})`),
    ...bullets(null, facts.chains.foreignBlockers, (item) => `#${item.issue} is blocked by an open issue in another repository`),
    ...bullets(null, facts.chains.closedNotCompleted, (item) => `#${item.issue} blocked by ${refText(item.blocker)}, closed but not completed`),
    ...bullets('blocked label without a native blocker', facts.chains.blockedWithoutBlocker ?? [], ref),
    ...bullets(null, facts.epics, (item) => `epic #${item.issue}: ${item.reason}`),
    ...findings.risks.flatMap(findingLines),
    ...(writes.sync?.deferred > 0 ? [`- Project sync deferred ${deferredText(writes.sync)} (budget of ${MAX_PROJECT_WRITES} reached)`] : []),
  ]);
  section('Status drift', [
    ...bullets(null, facts.drift.status, (item) => `#${item.issue} expected ${safe(item.expected)}, is ${item.actual ? safe(item.actual) : 'empty'}`),
    ...bullets('Wave differs from milestone', facts.drift.wave, (item) => `#${item.issue}`),
  ]);
  const missingReport = (run, available) => (run.found && !available ? ', report not available' : '');
  section('Upstream runs', [
    `- housekeeping: ${upstream.housekeeping.line}${missingReport(upstream.housekeeping, findings.available.housekeeping)}`,
    `- external blockers: ${upstream.externalBlockers.line}${missingReport(upstream.externalBlockers, findings.available.upstream)}`,
    `- external blockers watch: ${upstream.watch}`,
    ...(findings.dropped > 0 ? [`- dropped upstream entries: ${findings.dropped}`] : []),
  ]);
  // The rollback record comes last and is reserved first, so the cap only ever cuts the sections above it.
  const { tail, room } = projectWritesRoom({ week, writes, previous, hideEarlier, dryRun, max });
  const head = fit(lines, room).replace(/\n*$/, '\n');
  return `${head}\n${tail}`;
}

// The Project writes section of a body and the room left above it. Throws 'too-large' when the section alone, with the
// marker, the week line and a minimum of the sections above, does not fit in max. The sync also calls it, before its
// first write, with the largest list the run can add (see worstCaseWrites).
function projectWritesRoom({ week, writes, previous, hideEarlier = false, dryRun = false, dedupe = true, max = MAX_BODY_CHARS }) {
  const tail = [WRITES_HEADING, ...projectWritesLines(writes, previous, hideEarlier, dryRun, dedupe), ''].join('\n');
  const room = max - tail.length - 2;
  if (room < MARKER.length + `Week of ${week.startDate}`.length + 16) throw new PlanningError('the Project writes list does not fit in the status update', 'too-large');
  return { tail, room };
}

// The Project writes list of a stored body, as runs of bullet text without the "- ". A first run's list has no run
// heading and reads as run 1; a merged list has `#### Run N` headings, numbered 1, 2, ... in order. A body without
// the exact heading throws, as does anything else in or after the section, an unlabelled run followed by labelled
// runs, and a run that does not start with its `sync:` line: a list that cannot be read is never replaced by a new one, so the step stops with the stored body
// untouched. The caller passes only an update that matched this week's, which always has the section.
export function parseProjectWrites(body) {
  const fail = () => new PlanningError('the Project writes list of the stored status update could not be parsed', 'parse-failed');
  const lines = String(body ?? '').split(/\r?\n/);
  const start = lines.indexOf(WRITES_HEADING);
  if (start < 0) throw fail();
  const runs = [];
  let labelled = null;
  for (const line of lines.slice(start + 1)) {
    if (line === '') continue;
    const heading = /^#### Run (\d+)$/.exec(line);
    if (heading) {
      if (labelled === false || Number(heading[1]) !== runs.length + 1) throw fail();
      labelled = true;
      runs.push([]);
    } else if (line.startsWith('- ')) {
      if (labelled === null) {
        labelled = false;
        runs.push([]);
      }
      runs.at(-1).push(line.slice(2));
    } else throw fail();
  }
  if (runs.some((run) => !run[0]?.startsWith('sync: '))) throw fail();
  return runs;
}

// The lines under `### Project writes`: this run's list, merged into the runs before it. The first run keeps the
// unlabelled form; with earlier runs every run gets a `#### Run N` heading. A line an earlier run already holds is
// not listed again, unless `dedupe` is false: the size bound lists every planned line, because the real run's lines
// can differ from the bound's and so can be listed where the bound's equal line was not. hideEarlier keeps only the
// sync line of an earlier run (dry-run display).
function projectWritesLines(writes, previous, hideEarlier, dryRun, dedupe = true) {
  const current = [syncLine(writes.sync, { dryRun }), ...writes.lines.map(safe)];
  if (previous.length === 0) return current.map((line) => `- ${line}`);
  const seen = new Set(dedupe ? previous.flat() : []);
  const fresh = [current[0], ...current.slice(1).filter((line) => !seen.has(line))];
  const writesOfRun = (run) => run.slice(1).filter((line) => !NOT_A_WRITE.test(line)).length;
  const shown = previous.map((run) => (hideEarlier ? [run[0], ...(writesOfRun(run) > 0 ? [`earlier run: and ${writesOfRun(run)} more`] : [])] : run));
  return [...shown, fresh].flatMap((run, index) => [`#### Run ${index + 1}`, ...run.map((line) => `- ${line}`)]);
}

// The deferred counters in both units: the writes the budget held back, and the issues those writes belong to. An
// issue that owes an add and two fills is three writes and one issue.
const deferredText = (sync) => `${sync.deferred} writes for ${sync.deferredIssues} issues`;

// sync: null (no result), or { state: 'complete' | 'incomplete' | 'not available', added, filled, deferred,
// deferredIssues, failed, unmatched }. A missing or incomplete sync never reads as zero counts. A stored list may still
// hold the earlier wording `deferred N`; it is only ever read back as text.
// A dry run (`dryRun === true`) adds and fills nothing, so it says "would add" and "would fill".
export function syncLine(sync, { dryRun = false } = {}) {
  if (!sync || sync.state === 'not available') return 'sync: not available';
  const [added, filled] = dryRun === true ? ['would add', 'would fill'] : ['added', 'filled'];
  const counts = `${added} ${sync.added}, ${filled} ${sync.filled}, deferred ${deferredText(sync)}, failed ${sync.failed}${sync.unmatched > 0 ? `, unmatched ${sync.unmatched}` : ''}`;
  return sync.state === 'incomplete' ? `sync: incomplete, ${counts}` : `sync: ${counts}`;
}

// Items per section of a rendered body; "none" counts as 0. A bullet is one item, "and N more" is N items, and the
// `sync:` line of the Project writes is a summary, not an item, and neither is its `deferred issues:` line (or the
// earlier `deferred:` line) or a dry run's archived line: the Project writes count is the writes made. A bullet label
// never starts with `#` or holds a colon (a new label must keep to this), so a title that ends in "and N more" is not
// mistaken for the cap line.
const NOT_A_WRITE = /^(?:(?:deferred issues|deferred): |#[0-9]+ archived in the Project, left alone$)/;
const MORE_LINE = /^- (?:[^#:][^:]*: )?and ([0-9]+) more$/;
export function sectionCounts(body) {
  const counts = {};
  let current = null;
  for (const line of body.split('\n')) {
    const heading = /^### (.+)$/.exec(line);
    if (heading) {
      current = heading[1];
      counts[current] = 0;
    } else if (current && line.startsWith('- ') && !line.startsWith('- sync: ') && !(current === 'Project writes' && NOT_A_WRITE.test(line.slice(2)))) {
      const more = MORE_LINE.exec(line);
      counts[current] += more ? Number(more[1]) : 1;
    }
  }
  return counts;
}

// What a run writes to its step summary and artifact (Q10, O-4). Only a run that is a dry run for certain
// (`dryRun === true`) shows per-item values and the body. Every other run, scheduled or manual, live or frozen, shows
// counts only. The caller takes `dryRun` from resolveDryRun, never from the event name.
export function runReport({ dryRun, body, sync, outcome, writes, statusPlan: plan = null, check = null }) {
  const sections = sectionCounts(body);
  const counts = sync ?? { state: 'not available' };
  const head = [
    `sections: ${Object.entries(sections).map(([heading, count]) => `${heading} ${count}`).join(', ')}`,
    syncLine(counts, { dryRun }),
    ...(check ? [checkLine(check)] : []),
    `status update: ${outcome}`,
  ];
  if (dryRun === true) {
    // What a live run would do with the status update, and the match behind it: per-item data, dry run only.
    if (plan) head.push(`status update plan: ${plan.decision} (${plan.match})`);
    return { summary: [...head, '', body].join('\n'), report: [...head, '', body].join('\n'), writesJson: { dryRun: true, sections, sync: counts, outcome, writes, ...(plan ? { statusPlan: plan } : {}) } };
  }
  const summary = head.join('\n');
  return { summary, report: summary, writesJson: { dryRun: false, sections, sync: counts, outcome } };
}

// ---- GitHub access (step 5 and 5b) ----
//
// Every call goes through one injectable runner. A failed call becomes a PlanningError with a fixed message and a
// fixed class: the text of the underlying error (it can hold a body, a title or an argument) is never kept or logged.

export class PlanningError extends Error {
  constructor(message, errorClass = 'error') {
    super(message);
    this.name = 'PlanningError';
    this.errorClass = errorClass;
  }
}
// Failures of one call. A sync counts them and goes on; every other PlanningError stops the run.
const COUNTED_FAILURES = new Set(['gh-failed', 'api-errors', 'unreadable', 'read-failed']);

export const UPSTREAM_WORKFLOWS = Object.freeze(['issue-housekeeping.lock.yml', 'issue-external-blockers.lock.yml']);
const UPSTREAM_BRANCH = 'main';
const UPSTREAM_EVENTS = Object.freeze(['schedule', 'workflow_dispatch']);
// The only files the `project` job uploads, as the artifact `issue-planning-report`. `sync-items.json` is not among
// them. `collect` uploads model.json separately, as the 1-day artifact `issue-planning-collected`; it holds public
// issue and pull request text and no Project values.
export const UPLOAD_PATHS = Object.freeze(['report.md', 'writes.json']);

function defaultRunner(args, { input, token } = {}) {
  const env = token ? { ...process.env, GH_TOKEN: token } : process.env;
  return execFileSync('gh', args, { encoding: 'utf8', input, maxBuffer: 1 << 26, stdio: ['pipe', 'pipe', 'pipe'], env });
}
let runner = defaultRunner;
// Tests replace the `gh` runner to see which calls a command makes; nothing else uses this.
export function setPlanningRunner(replacement) {
  runner = replacement ?? defaultRunner;
}

function ghJson(args, options = {}) {
  let text;
  try {
    text = runner(args, options);
  } catch (error) {
    throw error instanceof PlanningError ? error : new PlanningError('a gh call failed', 'gh-failed');
  }
  let parsed;
  try {
    parsed = JSON.parse(text);
  } catch {
    throw new PlanningError('gh returned output that is not JSON', 'unreadable');
  }
  if (parsed?.errors) throw new PlanningError('the API returned errors', 'api-errors');
  return parsed;
}

// The owner does not start with a dot and the name is not `.` or `..`, so the value cannot climb out of `repos/`.
const GITHUB_REPOSITORY = /^[A-Za-z0-9_-][A-Za-z0-9_.-]*\/(?!\.{1,2}$)[A-Za-z0-9_.-]+$/;

// env: the workflow's environment. EVENT_NAME must be one of the two events that start the run; anything else
// throws before a single call, so resolveDryRun is never reached with a missing event name.
export function readPlanningEnv(env, { project = true } = {}) {
  const eventName = env.EVENT_NAME;
  if (eventName !== 'schedule' && eventName !== 'workflow_dispatch') throw new PlanningError('EVENT_NAME must be schedule or workflow_dispatch', 'env');
  const need = (name) => {
    if (!env[name]) throw new PlanningError(`${name} is required`, 'env');
    return env[name];
  };
  const repository = need('GITHUB_REPOSITORY');
  if (!GITHUB_REPOSITORY.test(repository)) throw new PlanningError('GITHUB_REPOSITORY is not owner/name', 'env');
  return {
    eventName,
    dryRun: resolveDryRun({ eventName, inputDryRun: env.INPUT_DRY_RUN, varDryRun: env.VAR_DRY_RUN }),
    repository,
    owner: need('REPO_OWNER'),
    // `collect` has no Project token and never reads one.
    ...(project ? { projectNumber: need('PROJECT_NUMBER'), token: need('GH_PROJECT_TOKEN') } : {}),
  };
}

// ---- the backlog Project ----

const PROJECT_QUERY =
  'query($login:String!,$number:Int!,$cursor:String){user(login:$login){projectV2(number:$number){id url ' +
  'fields(first:50){nodes{... on ProjectV2SingleSelectField{id name options{id name}}}} ' +
  'items(first:100,after:$cursor){pageInfo{hasNextPage endCursor} nodes{id isArchived content{... on Issue{number repository{nameWithOwner}}} ' +
  'fieldValues(first:20){nodes{... on ProjectV2ItemFieldSingleSelectValue{name field{... on ProjectV2SingleSelectField{name}}}}}}}}}}';
// Dry run only: the Project items an issue has, archived ones included, whatever `ProjectV2.items` leaves out.
const ISSUE_PROJECT_ITEMS_QUERY =
  'query($id:ID!){node(id:$id){... on Issue{projectItems(first:20,includeArchived:true){pageInfo{hasNextPage} nodes{isArchived project{id}}}}}}';
const ITEM_VALUES_QUERY =
  'query($id:ID!){node(id:$id){... on ProjectV2Item{fieldValues(first:20){nodes{... on ProjectV2ItemFieldSingleSelectValue{name field{... on ProjectV2SingleSelectField{name}}}}}}}}';
const STATUS_UPDATES_QUERY =
  'query($id:ID!,$cursor:String){node(id:$id){... on ProjectV2{statusUpdates(first:20,after:$cursor,orderBy:{field:CREATED_AT,direction:DESC}){pageInfo{hasNextPage endCursor} nodes{id body startDate createdAt}}}}}';
const ADD_ITEM = 'mutation($projectId:ID!,$contentId:ID!){addProjectV2ItemById(input:{projectId:$projectId,contentId:$contentId}){item{id}}}';
const SET_FIELD =
  'mutation($projectId:ID!,$itemId:ID!,$fieldId:ID!,$optionId:String!){updateProjectV2ItemFieldValue(input:{projectId:$projectId,itemId:$itemId,fieldId:$fieldId,value:{singleSelectOptionId:$optionId}}){projectV2Item{id}}}';
const CREATE_STATUS_UPDATE = 'mutation($input:CreateProjectV2StatusUpdateInput!){createProjectV2StatusUpdate(input:$input){statusUpdate{id}}}';
const UPDATE_STATUS_UPDATE = 'mutation($input:UpdateProjectV2StatusUpdateInput!){updateProjectV2StatusUpdate(input:$input){statusUpdate{id}}}';
// The allowlist: no other mutation string exists in this file. Status is never written to an item, and a status
// update carries no `status` value.
export const MUTATIONS = Object.freeze([ADD_ITEM, SET_FIELD, CREATE_STATUS_UPDATE, UPDATE_STATUS_UPDATE]);

const valuesOf = (nodes) => Object.fromEntries((nodes ?? []).filter((node) => node?.field?.name).map((node) => [node.field.name, node.name]));

// Gate 5 runs on the first page, before anything else is read or written. Returns { id, url, fields, items }:
// fields is name -> { id, options: name -> id }; items is issue number -> { id, archived, values } for this repository.
export function readBacklogProject({ token, owner, number, repository }) {
  let expectedUrl;
  try {
    expectedUrl = backlogProjectUrl(owner, number);
  } catch {
    throw new PlanningError('the owner or the Project number is not valid', 'env');
  }
  let cursor = '';
  let project = null;
  const items = new Map();
  for (;;) {
    const args = ['api', 'graphql', '-f', `query=${PROJECT_QUERY}`, '-f', `login=${owner}`, '-F', `number=${Number(number)}`];
    if (cursor) args.push('-f', `cursor=${cursor}`);
    const page = ghJson(args, { token })?.data?.user?.projectV2;
    if (!page?.items?.nodes || !page.fields?.nodes) throw new PlanningError('the Project could not be read', 'read-failed');
    if (project === null) {
      if (page.url !== expectedUrl) throw new PlanningError('the Project is not the backlog Project', 'wrong-project');
      project = { id: page.id, url: page.url, fieldNodes: page.fields.nodes };
    }
    for (const node of page.items.nodes) {
      const content = node.content;
      if (content?.number && String(content.repository?.nameWithOwner ?? '').toLowerCase() === repository.toLowerCase()) {
        items.set(content.number, { id: node.id, archived: node.isArchived === true, values: valuesOf(node.fieldValues?.nodes) });
      }
    }
    if (!page.items.pageInfo?.hasNextPage) break;
    cursor = page.items.pageInfo.endCursor;
  }
  const fields = Object.fromEntries(
    project.fieldNodes
      .filter((field) => field?.name && field.options)
      .map((field) => [field.name, { id: field.id, options: Object.fromEntries(field.options.map((option) => [option.name, option.id])) }]),
  );
  return { id: project.id, url: project.url, fields, items };
}

// Maps a raw REST issue to the shape triage's helpers read (`author`, `labels` as names, `isPullRequest`).
export function normaliseIssue(raw) {
  return {
    number: raw.number,
    title: raw.title ?? '',
    body: raw.body ?? '',
    labels: (raw.labels ?? []).map((label) => (typeof label === 'string' ? label : label.name)),
    author: raw.user?.login ?? null,
    state: raw.state,
    stateReason: raw.state_reason ?? null,
    closedAt: raw.closed_at ?? null,
    updatedAt: raw.updated_at ?? null,
    subIssuesTotal: Number.isInteger(raw.sub_issues_summary?.total) ? raw.sub_issues_summary.total : 0,
    milestone: raw.milestone?.title ?? null,
    nodeId: raw.node_id,
    isPullRequest: Boolean(raw.pull_request),
  };
}

const MILESTONE_WAVE = /^Wave [0-9]+$/;

// Plans the writes of the sync from live issues and the Project. Gate 1 (eligibleForProject) decides which issues
// count; an archived item is left alone. Status is never planned: it is not passed to the planner, and a Status write
// the planner returns anyway is dropped. Wave is filled from an exact milestone, only when empty.
//   adds: issues without an item; fills: Priority, Effort and Wave of an empty field; unmatched: milestones named
//   "Wave N" that are not an option of the Project's Wave field.
export function planSync({ issues, project, owner, planner = planProjectFields }) {
  const fields = Object.fromEntries(Object.entries(project.fields).filter(([name]) => name !== 'Status'));
  const waveOptions = fields.Wave?.options ?? {};
  const adds = [];
  const fills = [];
  const archived = [];
  let unmatched = 0;
  const eligible = issues.filter((issue) => eligibleForProject(issue, owner)).sort((a, b) => a.number - b.number);
  for (const issue of eligible) {
    const item = project.items.get(issue.number);
    if (item?.archived) {
      archived.push(issue.number);
      continue;
    }
    if (!item) adds.push({ issue: issue.number, nodeId: issue.nodeId });
    const current = item?.values ?? {};
    const writes = planner({ current, labels: issue.labels, fields }).filter((write) => write.field !== 'Status');
    if (MILESTONE_WAVE.test(String(issue.milestone ?? '')) && !current.Wave) {
      const wave = waveOf(issue.milestone, Object.keys(waveOptions));
      if (wave) writes.push({ field: 'Wave', option: wave, fieldId: fields.Wave.id, optionId: waveOptions[wave] });
      else unmatched += 1;
    }
    for (const write of writes) fills.push({ issue: issue.number, ...write });
  }
  return { adds, fills, archived, unmatched };
}

// Dry run only: does this issue already have an archived item in this Project? A live add of it might restore that
// item. A partial read (more than one page of items) throws, so it never reads as "no".
function hasArchivedItem({ token, project, nodeId }) {
  const items = ghJson(['api', 'graphql', '-f', `query=${ISSUE_PROJECT_ITEMS_QUERY}`, '-f', `id=${nodeId}`], { token })?.data?.node?.projectItems;
  if (!Array.isArray(items?.nodes) || typeof items.pageInfo?.hasNextPage !== 'boolean' || items.pageInfo.hasNextPage) {
    throw new PlanningError('the project items of an issue could not be read', 'read-failed');
  }
  return items.nodes.some((item) => item?.isArchived === true && item.project?.id === project.id);
}

// The line that lists the issues behind the deferred writes, each once, ascending.
const deferredIssuesLine = (issues) => `deferred issues: ${[...new Set(issues)].sort(byNumber).map((number) => `#${number}`).join(', ')}`;

// One budget of MAX_PROJECT_WRITES attempts for adds and fills together, adds first, then fills in issue order. A
// failed attempt counts. A fill is read live first, and skipped when the field has a value by now. In a dry run
// nothing is sent and the same plan gives the same counts. `result` is filled in place, so a run that stops half way
// still has its counts.
function applySync({ plan, project, token, dryRun, result }) {
  let attempts = 0;
  const deferred = [];
  const itemIds = new Map([...project.items].map(([number, item]) => [number, item.id]));
  const failure = (error) => {
    if (error instanceof PlanningError && !COUNTED_FAILURES.has(error.errorClass)) throw error;
    result.failed += 1;
    result.errorClass ??= error instanceof PlanningError ? error.errorClass : 'gh-failed';
  };
  result.unmatched = plan.unmatched;
  if (dryRun) result.archivedCheck = { checked: 0, wouldAddMatches: [], leftAlone: [] };

  for (const add of plan.adds) {
    if (attempts >= MAX_PROJECT_WRITES) {
      deferred.push(add.issue);
      continue;
    }
    attempts += 1;
    if (dryRun) {
      result.added += 1;
      const check = result.archivedCheck;
      check.checked += 1;
      let mark = '';
      try {
        if (hasArchivedItem({ token, project, nodeId: add.nodeId })) {
          check.wouldAddMatches.push(add.issue);
          mark = ', but an archived item of it exists in the Project (a live add may restore it)';
        }
      } catch (error) {
        failure(error);
        (check.failed ??= []).push(add.issue);
        mark = ', but the archived check failed';
      }
      result.lines.push(`#${add.issue} would add${mark}`);
      continue;
    }
    try {
      const id = ghJson(['api', 'graphql', '-f', `query=${ADD_ITEM}`, '-f', `projectId=${project.id}`, '-f', `contentId=${add.nodeId}`], { token })?.data?.addProjectV2ItemById?.item?.id;
      if (!id) throw new PlanningError('the item could not be added', 'api-errors');
      itemIds.set(add.issue, id);
      result.added += 1;
      result.addedNumbers.push(add.issue);
      result.lines.push(`#${add.issue} added`);
    } catch (error) {
      failure(error);
    }
  }

  for (const fill of plan.fills) {
    if (attempts >= MAX_PROJECT_WRITES) {
      deferred.push(fill.issue);
      continue;
    }
    if (dryRun) {
      attempts += 1;
      result.filled += 1;
      result.lines.push(`#${fill.issue} would fill ${fill.field}=${fill.option}`);
      continue;
    }
    const itemId = itemIds.get(fill.issue);
    // No item: its add failed, and that failure is already counted.
    if (!itemId) continue;
    try {
      const live = ghJson(['api', 'graphql', '-f', `query=${ITEM_VALUES_QUERY}`, '-f', `id=${itemId}`], { token })?.data?.node?.fieldValues?.nodes;
      if (!live) throw new PlanningError('the item could not be read', 'read-failed');
      if (valuesOf(live)[fill.field]) continue;
    } catch (error) {
      attempts += 1;
      failure(error);
      continue;
    }
    attempts += 1;
    try {
      ghJson(
        ['api', 'graphql', '-f', `query=${SET_FIELD}`, '-f', `projectId=${project.id}`, '-f', `itemId=${itemId}`, '-f', `fieldId=${fill.fieldId}`, '-f', `optionId=${fill.optionId}`],
        { token },
      );
      result.filled += 1;
      result.lines.push(`#${fill.issue} ${fill.field}=${fill.option}`);
    } catch (error) {
      failure(error);
    }
  }
  if (dryRun) {
    for (const number of plan.archived) {
      result.archivedCheck.leftAlone.push(number);
      result.lines.push(`#${number} archived in the Project, left alone`);
    }
  }
  result.deferred = deferred.length;
  result.deferredIssues = new Set(deferred).size;
  if (deferred.length > 0) result.lines.push(deferredIssuesLine(deferred));
}

// The most the Project writes list of a run can hold, as lines, from its plan. A live run makes at most
// MAX_PROJECT_WRITES attempts and each line comes from one planned add or fill, so the list holds at most that many
// item lines: the bound takes the MAX_PROJECT_WRITES longest planned lines, longest by the length the renderer
// measures (after safe()). The `deferred issues:` line exists only when more than MAX_PROJECT_WRITES writes are planned and
// names at most every issue of the plan. The sync line gets the largest counts. The bound is rendered without
// the merge's de-duplication (projectWritesRoom with `dedupe: false`), so every one of these lines is counted in full
// even when an earlier run holds the same text, and it is an upper bound of what the renderer sees: it errs towards stopping. A dry run's own lines are longer, but a dry run is never stored, so the bound is the live one.
function worstCaseWrites(plan) {
  const planned = [...plan.adds.map((add) => ({ issue: add.issue, line: `#${add.issue} added` })), ...plan.fills.map((fill) => ({ issue: fill.issue, line: `#${fill.issue} ${fill.field}=${fill.option}` }))];
  // The lines stay raw, because projectWritesLines applies safe() to them (it is not idempotent): only the ranking uses safe().
  const lines = planned.map((entry) => entry.line).sort((a, b) => safe(b).length - safe(a).length).slice(0, MAX_PROJECT_WRITES);
  if (planned.length > MAX_PROJECT_WRITES) lines.push(deferredIssuesLine(planned.map((entry) => entry.issue)));
  const sync = { state: 'incomplete', added: Math.min(plan.adds.length, MAX_PROJECT_WRITES), filled: Math.min(plan.fills.length, MAX_PROJECT_WRITES), deferred: planned.length, deferredIssues: new Set(planned.map((entry) => entry.issue)).size, failed: MAX_PROJECT_WRITES, unmatched: plan.unmatched };
  return { sync, lines };
}

// Before the first Project write: read this week's stored status update and prove that the status step will be able
// to replace it. A stored list that cannot be parsed, or one that cannot hold the largest list this run can add
// within MAX_BODY_CHARS, throws (parse-failed, too-large, or the class of a failed read), and nothing has been written yet.
// Only an update this run would replace is parsed; a create, a frozen update and a run outside the posting period
// leave the stored body alone. The time only moves on, so an update that is none is still none when the status step
// runs. `check` is filled in place, so a throw still leaves the decision.
function checkStoredStatusUpdate({ token, projectId, window, now, plan, check }) {
  const existing = findThisWeeksUpdate(readStatusUpdates({ token, projectId, window }), window);
  check.decision = postingDecision({ now, window, existing });
  const previous = check.decision === 'update' ? parseProjectWrites(existing.body) : [];
  projectWritesRoom({ week: window, writes: worstCaseWrites(plan), previous, dedupe: false });
  check.runs = previous.length;
  check.state = 'passed';
}

// The check as one report line: a class and a count, never a line of a stored list.
const checkLine = (check) =>
  check.state === 'passed'
    ? `stored status update check: passed (${check.decision}${check.runs > 0 ? `, ${check.runs} earlier run${check.runs === 1 ? '' : 's'}` : ''})`
    : `stored status update check: failed (${check.errorClass}), the sync made no Project write`;

// The `sync` command. Re-lists the issues live and reads the Project live: nothing comes from model.json. The stored
// status update is checked before the first write (checkStoredStatusUpdate); the week is the one that ended most
// recently before `now`, as in `collect`. Results are written in `finally`, with `complete: false` unless the run got to its end. The per-item
// lines go to sync-items.json, which is never uploaded; writes.json carries counts only (and the lines in a dry run).
export function runSync({ env, outDir, now = new Date() }) {
  const config = readPlanningEnv(env);
  mkdirSync(outDir, { recursive: true });
  const result = { added: 0, filled: 0, deferred: 0, deferredIssues: 0, failed: 0, unmatched: 0, errorClass: null, lines: [], addedNumbers: [] };
  let complete = false;
  let check = null;
  try {
    const project = readBacklogProject({ token: config.token, owner: config.owner, number: config.projectNumber, repository: config.repository });
    const issues = listOwnerIssues({ repository: config.repository, owner: config.owner });
    const plan = planSync({ issues, project, owner: config.owner });
    check = { state: 'failed' };
    checkStoredStatusUpdate({ token: config.token, projectId: project.id, window: weekWindow(now), now, plan, check });
    applySync({ plan, project, token: config.token, dryRun: config.dryRun, result });
    complete = true;
  } catch (error) {
    result.errorClass ??= error instanceof PlanningError ? error.errorClass : 'error';
    if (check?.state === 'failed') check.errorClass = result.errorClass;
    throw error;
  } finally {
    const { added, filled, deferred, deferredIssues, failed, unmatched, errorClass } = result;
    const sync = { complete, state: complete ? 'complete' : 'incomplete', added, filled, deferred, deferredIssues, failed, unmatched, errorClass };
    writeFileSync(join(outDir, 'writes.json'), JSON.stringify({ sync, ...(check ? { validation: check } : {}), ...(config.dryRun ? { writes: result.lines, archivedCheck: result.archivedCheck } : {}) }, null, 2));
    writeFileSync(join(outDir, 'sync-items.json'), JSON.stringify({ lines: result.lines, added: result.addedNumbers }));
  }
  // The per-item lines are returned only for a dry run, where they may be printed.
  return { state: 'complete', dryRun: config.dryRun, check, added: result.added, filled: result.filled, deferred: result.deferred, deferredIssues: result.deferredIssues, failed: result.failed, unmatched: result.unmatched, lines: config.dryRun ? result.lines : [], ...(config.dryRun ? { archivedCheck: result.archivedCheck } : {}) };
}

// ---- the status update ----

// window: the collected week { weekStart, weekEnd, startDate }. Posting period: [weekEnd, weekEnd + 7 days). A
// matching update is changed only during the first 24 hours of it; later it is frozen. A deleted update is created
// again inside the period.
export function postingDecision({ now, window, existing }) {
  const since = new Date(now).getTime() - window.weekEnd.getTime();
  if (since < 0 || since >= 7 * DAY) return 'outside posting period';
  if (!existing) return 'create';
  return since < DAY ? 'update' : 'frozen';
}

// An update is this week's only when it carries the marker on line 1, `Week of <startDate>` on line 2 and the same
// startDate. A stored body may use CRLF.
export function findThisWeeksUpdate(updates, window) {
  return updates.find((update) => {
    const lines = String(update?.body ?? '').split(/\r?\n/);
    return lines[0] === MARKER && lines[1] === `Week of ${window.startDate}` && String(update.startDate ?? '').slice(0, 10) === window.startDate;
  });
}

const PLAN_NAMES = Object.freeze({ create: 'would-create', update: 'would-update', frozen: 'frozen' });

// What a dry run reports for the status update: the decision a live run would take, and the match behind it. Only
// the time, the startDate and counts are named; the body and the id of a stored update never are.
export function statusPlan({ decision, existing, read, window, now }) {
  const hours = Math.round(((new Date(now).getTime() - window.weekEnd.getTime()) / (3600 * 1000)) * 10) / 10;
  const decisionName = PLAN_NAMES[decision] ?? decision;
  let match;
  if (decision === 'outside posting period') {
    match = `now is outside the posting period, which runs from the end of the week to 7 days after it (${hours} hours after the week ended)`;
  } else if (!existing) {
    match = `no update among the ${read} read has the marker, "Week of ${window.startDate}" and startDate ${window.startDate}`;
  } else {
    const found = `matched the update created ${existing.createdAt} with startDate ${String(existing.startDate).slice(0, 10)} (marker, week line and startDate all equal)`;
    match = decision === 'update' ? `${found}; ${hours} hours after the week ended, inside the first 24 hours` : `${found}; ${hours} hours after the week ended, past the first 24 hours`;
  }
  return { decision: decisionName, match };
}

// Newest first. Reading stops after the first page that reaches an update older than the week. A failed or partial
// read throws, so nothing is created or updated on a guess.
function readStatusUpdates({ token, projectId, window }) {
  const updates = [];
  let cursor = '';
  for (;;) {
    const args = ['api', 'graphql', '-f', `query=${STATUS_UPDATES_QUERY}`, '-f', `id=${projectId}`];
    if (cursor) args.push('-f', `cursor=${cursor}`);
    const page = ghJson(args, { token })?.data?.node?.statusUpdates;
    if (!Array.isArray(page?.nodes) || typeof page.pageInfo?.hasNextPage !== 'boolean') throw new PlanningError('the status updates could not be read', 'read-failed');
    updates.push(...page.nodes);
    const reachedOlder = page.nodes.some((node) => Date.parse(node.createdAt) < window.weekStart.getTime());
    if (!page.pageInfo.hasNextPage || reachedOlder) return updates;
    if (!page.pageInfo.endCursor) throw new PlanningError('a status updates page has no cursor', 'read-failed');
    cursor = page.pageInfo.endCursor;
  }
}

// The body goes in on stdin as JSON, never in argv. One attempt, no value for `status`, no retry.
function sendStatusUpdate({ token, query, input }) {
  try {
    ghJson(['api', 'graphql', '--input', '-'], { token, input: JSON.stringify({ query, variables: { input } }) });
  } catch {
    throw new PlanningError('the status update could not be written', 'gh-failed');
  }
}

const COLLECTED_VERSION = 1;

// What `collect` leaves in model.json. The status step reads it back with loadCollected.
export function serializeCollected({ window, model, prs, facts }) {
  return {
    version: COLLECTED_VERSION,
    owner: model.owner,
    window: { weekStart: window.weekStart.toISOString(), weekEnd: window.weekEnd.toISOString(), startDate: window.startDate },
    nodes: model.issues,
    prs,
    facts,
  };
}

function loadCollected(path, owner) {
  let data;
  try {
    data = JSON.parse(readFileSync(path, 'utf8'));
  } catch {
    throw new PlanningError('model.json could not be read', 'input');
  }
  const weekStart = new Date(data?.window?.weekStart);
  const weekEnd = new Date(data?.window?.weekEnd);
  const valid =
    data?.version === COLLECTED_VERSION &&
    sameLogin(data.owner, owner) &&
    Array.isArray(data.nodes) &&
    Array.isArray(data.prs) &&
    typeof data.facts === 'object' &&
    data.facts !== null &&
    typeof data.window.startDate === 'string' &&
    !Number.isNaN(weekStart.getTime()) &&
    !Number.isNaN(weekEnd.getTime());
  if (!valid) throw new PlanningError('model.json is not valid for this run', 'input');
  const nodes = data.nodes;
  return {
    model: { owner: data.owner, issues: nodes, open: nodes.filter((node) => node.state === 'open'), byNumber: new Map(nodes.map((node) => [node.number, node])) },
    prs: data.prs,
    facts: data.facts,
    window: { weekStart, weekEnd, startDate: data.window.startDate },
  };
}

const readJsonOrNull = (path) => {
  try {
    return JSON.parse(readFileSync(path, 'utf8'));
  } catch {
    return null;
  }
};

// The sync's counts as writes.json holds them, or { state: 'not available' } for a missing or unreadable result.
function syncFromWrites(prior) {
  const sync = prior?.sync;
  const counts = ['added', 'filled', 'deferred', 'deferredIssues', 'failed', 'unmatched'];
  if (!sync || !counts.every((key) => Number.isInteger(sync[key]))) return { state: 'not available' };
  return { state: sync.complete === true ? 'complete' : 'incomplete', ...Object.fromEntries(counts.map((key) => [key, sync[key]])) };
}

// The `status-update` command: gate 5, drift from the live Project, the body, and at most one create or update.
// A dry run writes nothing to GitHub. A failed run still leaves report.md and writes.json, with the sync's own
// result untouched.
export function runStatusUpdate({ env, outDir, now = new Date() }) {
  const config = readPlanningEnv(env);
  mkdirSync(outDir, { recursive: true });
  const prior = readJsonOrNull(join(outDir, 'writes.json')) ?? {};
  const sync = syncFromWrites(prior);
  let report = null;
  let outcome = 'failed';
  let plan = null;
  const check = prior.validation?.state === 'failed' || prior.validation?.state === 'passed' ? prior.validation : null;
  try {
    // The sync stopped at its check of the stored update and wrote nothing: this step stops the same way, before any
    // call, so the stored update stays as it is.
    if (check?.state === 'failed') throw new PlanningError('the stored status update did not pass the check before the sync, so nothing is sent', typeof check.errorClass === 'string' ? check.errorClass : 'error');
    const collected = loadCollected(join(outDir, 'model.json'), config.owner);
    const project = readBacklogProject({ token: config.token, owner: config.owner, number: config.projectNumber, repository: config.repository });
    const synced = readJsonOrNull(join(outDir, 'sync-items.json')) ?? {};
    const lines = Array.isArray(synced.lines) ? synced.lines.filter((line) => typeof line === 'string') : [];
    // An item the sync added in this run still has its built-in Status to come: not drift.
    const addedNow = new Set(Array.isArray(synced.added) ? synced.added : []);
    const values = Object.fromEntries(
      [...project.items].filter(([number, item]) => !item.archived && !addedNow.has(number)).map(([number, item]) => [number, { Status: item.values.Status, Wave: item.values.Wave }]),
    );
    const facts = { ...collected.facts, drift: statusDrift({ model: collected.model, prs: collected.prs, project: values }) };
    // A dry run does the same read and takes the same decision as a live run, and then stops: nothing is sent.
    const read = readStatusUpdates({ token: config.token, projectId: project.id, window: collected.window });
    const existing = findThisWeeksUpdate(read, collected.window);
    const decision = postingDecision({ now, window: collected.window, existing });
    // An update replaces the stored body, so its Project writes list (the rollback record) is merged into the new one.
    // A list that cannot be read stops the step here, before anything is sent.
    const previous = decision === 'update' ? parseProjectWrites(existing.body) : [];
    const body = renderStatusUpdate(collected.model, facts, { sync, lines }, { week: collected.window, dryRun: config.dryRun, previous });
    // What a dry run shows (step summary, artifact) leaves out the item lines of earlier runs: those came from a live run.
    const shown = previous.length > 0 && config.dryRun ? renderStatusUpdate(collected.model, facts, { sync, lines }, { week: collected.window, dryRun: config.dryRun, previous, hideEarlier: true }) : body;
    if (config.dryRun) {
      outcome = 'dry run, nothing written';
      plan = statusPlan({ decision, existing, read: read.length, window: collected.window, now });
    } else {
      if (decision === 'update') {
        sendStatusUpdate({ token: config.token, query: UPDATE_STATUS_UPDATE, input: { statusUpdateId: existing.id, body } });
        outcome = 'updated';
      } else if (decision === 'create') {
        sendStatusUpdate({ token: config.token, query: CREATE_STATUS_UPDATE, input: { projectId: project.id, body, startDate: collected.window.startDate } });
        outcome = 'created';
      } else {
        outcome = decision === 'frozen' ? 'update frozen' : decision;
      }
    }
    report = runReport({ dryRun: config.dryRun, body: shown, sync, outcome, writes: lines, statusPlan: plan, check });
    return { outcome, summary: report.summary, ...(plan ? { statusPlan: plan } : {}) };
  } finally {
    writeFileSync(join(outDir, 'report.md'), report?.report ?? [syncLine(sync, { dryRun: config.dryRun }), ...(check ? [checkLine(check)] : []), `status update: ${outcome}`].join('\n'));
    const base = report?.writesJson ?? { dryRun: config.dryRun };
    writeFileSync(join(outDir, 'writes.json'), JSON.stringify({ ...prior, ...base, sync: sync.state === 'not available' ? sync : prior.sync, status: outcome }, null, 2));
  }
}

// ---- collect: the REST access layer (step 5b) ----

const zulu = (date) => date.toISOString().replace(/\.\d{3}Z$/, 'Z');
const restPages = (path) => ghJson(['api', '--paginate', '--slurp', path]).flat();
const restOne = (path) => ghJson(['api', path]);

// Open issues of the owner, and with a window also the issues closed inside it. Pull requests stay in, flagged.
export function listOwnerIssues({ repository, owner, window }) {
  const creator = encodeURIComponent(owner);
  const open = restPages(`repos/${repository}/issues?state=open&creator=${creator}&per_page=100`).map(normaliseIssue);
  if (!window) return open;
  const closed = restPages(`repos/${repository}/issues?state=closed&creator=${creator}&since=${zulu(window.weekStart)}&per_page=100`)
    .map(normaliseIssue)
    .filter((issue) => inWindow(issue.closedAt, window));
  return [...open, ...closed];
}

// Native blockers, as `toBlocker` of the dependencies helper returns them. `api` is injectable for tests.
export async function listBlockedBy({ repository, number, api = dependenciesApi(repository) }) {
  return api.blockedBy(number);
}

export function listSubIssues({ repository, number }) {
  return restPages(`repos/${repository}/issues/${number}/sub_issues?per_page=100`).map((sub) => ({ number: sub.number, state: sub.state, closedAt: sub.closed_at ?? null }));
}

// `closed` and `unlabeled` events inside the window.
export function listEventsInWindow({ repository, number, window }) {
  return restPages(`repos/${repository}/issues/${number}/events?per_page=100`)
    .filter((event) => (event.event === 'closed' || event.event === 'unlabeled') && inWindow(event.created_at, window))
    .map((event) => ({ event: event.event, label: event.label?.name, actor: event.actor?.login, at: event.created_at }));
}

// Only the author, the time and the first line: a comment body is free text and stays out of the model.
export function listClosingComments({ repository, number }) {
  return restPages(`repos/${repository}/issues/${number}/comments?per_page=100`).map((comment) => ({ author: comment.user?.login, at: comment.created_at, body: firstLine(comment.body) }));
}

// The `gh pr list --json` shape. A pull request is cross-repository unless its head and base are plainly the same
// repository.
function normalisePull(raw) {
  const head = raw.head?.repo?.full_name;
  const base = raw.base?.repo?.full_name;
  return {
    number: raw.number,
    title: raw.title ?? '',
    state: raw.merged_at ? 'MERGED' : raw.state === 'closed' ? 'CLOSED' : 'OPEN',
    author: { login: raw.user?.login },
    isDraft: raw.draft === true,
    isCrossRepository: !(head && base && head.toLowerCase() === base.toLowerCase()),
    body: raw.body ?? '',
    headRefName: raw.head?.ref,
    mergedAt: raw.merged_at ?? null,
  };
}

// Open pull requests, and closed ones newest-updated first until a page reaches one older than the week.
export function listOwnerPrs({ repository, window }) {
  const prs = restPages(`repos/${repository}/pulls?state=open&per_page=100`).map(normalisePull);
  for (let page = 1; ; page += 1) {
    const raw = restOne(`repos/${repository}/pulls?state=closed&sort=updated&direction=desc&per_page=100&page=${page}`);
    prs.push(...raw.map(normalisePull));
    if (raw.length === 0 || raw.some((pull) => Date.parse(pull.updated_at) < window.weekStart.getTime())) return prs;
  }
}

// The newest run of one upstream workflow created inside the week, or null.
export function findUpstreamRun({ repository, workflowFile, window }) {
  return pickRun(weekRuns({ repository, workflowFile, window }), window);
}

function weekRuns({ repository, workflowFile, window }) {
  if (!UPSTREAM_WORKFLOWS.includes(workflowFile)) throw new PlanningError('not an upstream workflow', 'input');
  const created = `${zulu(window.weekStart)}..${zulu(window.weekEnd)}`;
  const response = restOne(`repos/${repository}/actions/workflows/${workflowFile}/runs?created=${created}&per_page=100`);
  // Only a run of `main` that a schedule or a manual dispatch started is the week's run: a run of another branch or
  // another event inside the week is not. A run without these fields is left out.
  return (response.workflow_runs ?? []).filter((run) => run.head_branch === UPSTREAM_BRANCH && UPSTREAM_EVENTS.includes(run.event));
}

// The marker artifact is what external-blockers uploads in a dry run (see DRY_RUN_ARTIFACT there). The name filter
// narrows the list on the server, and the name is checked here as well. A listing that cannot be read throws.
function hasDryRunMarker({ repository, runId }) {
  if (!/^\d+$/.test(String(runId))) throw new PlanningError('the run id is not a number', 'input');
  const found = restOne(`repos/${repository}/actions/runs/${runId}/artifacts?name=${encodeURIComponent(DRY_RUN_ARTIFACT)}&per_page=100`);
  return (found.artifacts ?? []).some((artifact) => artifact.name === DRY_RUN_ARTIFACT);
}

// The newest external-blockers run of the week that is not a dry run. A dry run changed nothing and resolved nothing, so
// its empty result must not stand for the week. A run whose artifact list cannot be read is neither: it is not picked and
// is counted, so the report can say so, also when a run is picked. Both counts are of the runs skipped. An expired marker
// leaves the list, so a dry run that old would look live (ADR-0018, amendments of #308 and #328). The marker keeps
// `vars.GH_AW_DEFAULT_ARTIFACT_RETENTION_DAYS || '90'` days, so a run of the reported week is never that old only while
// that variable is unset or at least 14 days: a later run inside the posting period (up to 7 days after the week ends)
// can create the update, and the oldest run of the week is then up to 14 days old.
export function findExternalBlockersRun({ repository, window }) {
  let dryRuns = 0;
  let unreadable = 0;
  const live = weekRuns({ repository, workflowFile: UPSTREAM_WORKFLOWS[1], window }).filter((run) => {
    if (!inWindow(run.created_at, window)) return false;
    try {
      if (!hasDryRunMarker({ repository, runId: run.id })) return true;
      dryRuns += 1;
    } catch {
      unreadable += 1;
    }
    return false;
  });
  return { run: pickRun(live, window), dryRuns, unreadable };
}

export function listRunJobs({ repository, runId }) {
  if (!/^\d+$/.test(String(runId))) throw new PlanningError('the run id is not a number', 'input');
  return (restOne(`repos/${repository}/actions/runs/${runId}/jobs?per_page=100`).jobs ?? []).map((job) => ({ name: job.name, conclusion: job.conclusion }));
}

// A missing artifact, a failed download and an unreadable file all read as null ("not available"), never as an
// empty report.
export function downloadArtifact({ repository, runId, name, file, dir }) {
  try {
    runner(['run', 'download', String(runId), '-R', repository, '-n', name, '-D', dir], {});
    return JSON.parse(readFileSync(join(dir, file), 'utf8'));
  } catch {
    return null;
  }
}

// ---- collect and the command line (step 6) ----

// The `collect` command: reads live GitHub data with the Actions token only (no Project token) and writes
// model.json, the facts the status step renders. The week is computed here, once. Every number that came from an
// artifact is re-checked against the live model inside upstreamFindings and closedByWorkflows.
// `api` replaces the native-blocker reader in tests.
export async function collect({ env, outDir, now = new Date(), api }) {
  const { repository, owner } = readPlanningEnv(env, { project: false });
  mkdirSync(outDir, { recursive: true });
  const window = weekWindow(now);
  const issues = listOwnerIssues({ repository, owner, window });
  const owned = issues.filter((issue) => !issue.isPullRequest && sameLogin(issue.author, owner));
  // The Project is not read here; the sync checks each "Wave N" milestone against the Wave field itself.
  const waveOptions = [...new Set(owned.map((issue) => issue.milestone).filter((title) => /^Wave [0-9]+$/.test(String(title ?? ''))))];

  const blockers = {};
  const subIssues = {};
  for (const issue of owned.filter((entry) => entry.state === 'open')) {
    blockers[issue.number] = await listBlockedBy({ repository, number: issue.number, api });
    if (issue.labels.includes('type:epic') || issue.subIssuesTotal > 0) subIssues[issue.number] = listSubIssues({ repository, number: issue.number });
  }
  const model = buildModel({ issues, blockers, subIssues, owner, waveOptions });

  const closures = {};
  const comments = {};
  const unlabeled = [];
  for (const issue of owned.filter((entry) => Date.parse(entry.updatedAt) >= window.weekStart.getTime())) {
    for (const event of listEventsInWindow({ repository, number: issue.number, window })) {
      if (event.event === 'closed' && issue.state === 'closed') closures[issue.number] = { actor: event.actor, at: event.at };
      if (event.event === 'unlabeled') unlabeled.push({ issue: issue.number, label: event.label, actor: event.actor, at: event.at });
    }
    if (closures[issue.number]) comments[issue.number] = listClosingComments({ repository, number: issue.number });
  }

  const prs = listOwnerPrs({ repository, window });
  const scratch = join(outDir, 'artifacts');
  const housekeepingRun = findUpstreamRun({ repository, workflowFile: UPSTREAM_WORKFLOWS[0], window });
  const { run: externalRun, dryRuns: externalDryRuns, unreadable: externalUnreadable } = findExternalBlockersRun({ repository, window });
  const artifact = (run, name, file) => (run ? downloadArtifact({ repository, runId: run.id, name, file, dir: join(scratch, name) }) : null);
  const housekeepingReport = artifact(housekeepingRun, 'issue-housekeeping-report', 'report.json');
  const housekeepingActions = artifact(housekeepingRun, 'issue-housekeeping-actions', 'actions.json');
  const upstream = artifact(externalRun, 'external-blockers-upstream', 'external-blockers-upstream.json');
  const watch = artifact(externalRun, 'external-blockers-watch', 'external-blockers-watch.json');
  const rejectedReport = artifact(externalRun, 'external-blockers-rejected', 'external-blockers-rejected.json');
  // A failed jobs call reads like a missing artifact: the watch line says "not available", the run goes on.
  let jobs = null;
  if (externalRun) {
    try {
      jobs = listRunJobs({ repository, runId: externalRun.id });
    } catch {
      jobs = null;
    }
  }

  const resolved = resolvedBlockers({ model, events: unlabeled, window, resolved: [...(upstream?.resolved ?? []), ...(watch?.resolved ?? [])] });
  const facts = {
    done: doneThisWeek({ model, prs, window }),
    closed: closedByWorkflows({
      model,
      window,
      closures,
      comments,
      housekeepingActions: housekeepingActions?.actions ?? null,
      resolved: resolved.map((item) => item.number),
      mergedPrs: prs.filter((pr) => pr.state === 'MERGED'),
    }),
    resolved,
    needs: needsOwner({ model, prs }),
    findings: upstreamFindings({ model, livePrs: prs, housekeepingReport, upstream, watch }),
    next: nextPerWave(model),
    proposals: proposals(model, prs),
    chains: blockingChains(model),
    epics: epicsWithoutProgress({ model, now }),
    upstream: {
      housekeeping: upstreamStatus(housekeepingRun, { dryRun: housekeepingReport?.dryRun === true }),
      externalBlockers: upstreamStatus(externalRun, { dryRun: upstream?.dryRun === true, dryRuns: externalDryRuns, unreadable: externalUnreadable }),
      watch: externalRun ? watchLine({ jobs, watch, rejectedReport }) : 'not available',
    },
  };
  writeFileSync(join(outDir, 'model.json'), JSON.stringify(serializeCollected({ window, model, prs, facts })));
  return { week: window.startDate, issues: model.issues.length };
}

// The step summary of a sync that stopped at its check of the stored status update, from the validation that runSync
// left in writes.json; null when the sync did not stop there. A class only, never a line of a stored list.
export function failedCheckSummary(outDir) {
  const check = readJsonOrNull(join(outDir, 'writes.json'))?.validation;
  return check?.state === 'failed' && typeof check.errorClass === 'string' ? `## Weekly planning: Project sync\n${checkLine(check)}` : null;
}

function summarise(text) {
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  console.log(text);
}

async function main(command, outDir) {
  if (!outDir) throw new PlanningError('--out is required', 'env');
  if (command === 'collect') {
    const result = await collect({ env: process.env, outDir });
    summarise(`## Weekly planning: collect\nweek of ${result.week}, ${result.issues} owner issues`);
  } else if (command === 'sync') {
    let result;
    try {
      result = runSync({ env: process.env, outDir });
    } catch (error) {
      // A throw writes no summary below, so the failed check is put in the step summary here.
      const failed = failedCheckSummary(outDir);
      if (failed) summarise(failed);
      throw error;
    }
    // Per-item lines exist only for a dry run.
    const { archivedCheck } = result;
    const listed = (numbers) => (numbers.length ? numbers.map((number) => `#${number}`).join(', ') : 'none');
    // The owner compares these two lists before setting WEEKLY_PLANNING_DRY_RUN to false.
    const archived = archivedCheck
      ? [
          `archived check: ${archivedCheck.checked} would-add checked, would add but archived in the Project: ${listed(archivedCheck.wouldAddMatches)}, archived and left alone: ${listed(archivedCheck.leftAlone)}${archivedCheck.failed?.length ? `, check failed for: ${listed(archivedCheck.failed)}` : ''}`,
        ]
      : [];
    summarise(['## Weekly planning: Project sync', checkLine(result.check), syncLine(result, { dryRun: result.dryRun }), ...archived, ...result.lines.map((line) => `- ${line}`)].join('\n'));
  } else if (command === 'status-update') {
    summarise(`## Weekly planning: status update\n${runStatusUpdate({ env: process.env, outDir }).summary}`);
  } else {
    throw new PlanningError('usage: issue-planning.mjs collect|sync|status-update --out <dir>', 'env');
  }
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const [command, flag, outDir] = process.argv.slice(2);
  main(command, flag === '--out' ? outDir : undefined).catch((error) => {
    // Only the fixed class and message of a PlanningError: never the text of any other error.
    console.error(error instanceof PlanningError ? `planning failed (${error.errorClass}): ${error.message}` : 'planning failed: unexpected error');
    process.exitCode = 1;
  });
}
