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

import { prReferencesIssue } from './issue-housekeeping.mjs';
import { MARKER, agentReadyCandidate, missingSections, sanitizeText } from './issue-triage.mjs';

// Q7 thresholds. The status update and its tests read them from here.
export const EPIC_STALE_WEEKS = 4;
export const NEXT_PER_WAVE = 3;
export const MAX_BODY_CHARS = 20000;
export const MAX_PER_CATEGORY = 10;
export const MAX_PROJECT_WRITES = 50;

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
        isEpic: labels.includes('type:epic'),
        subIssues: subIssues[item.number] ?? [],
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

  return {
    chains,
    cycles: [...cycles.values()].sort((a, b) => a[0] - b[0]),
    inversions,
    foreignBlockers,
    closedNotCompleted,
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
    pullRequestsWaiting: prs.filter((pr) => isWaitingPr(pr, model.owner)).map((pr) => ({ number: pr.number, title: pr.title })),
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
export function proposals(model) {
  const openWaves = model.open.map((node) => node.wave).filter((wave) => wave !== null);
  const lowestOpen = openWaves.length ? openWaves.reduce((a, b) => (waveRank(b) < waveRank(a) ? b : a)) : null;
  const waves = [];
  for (const node of model.open) {
    if (node.wave !== null) continue;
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
    prs: prs.filter((pr) => isOwnerPr(pr, model.owner) && inWindow(pr.mergedAt, window)).map((pr) => ({ number: pr.number, title: pr.title })),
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
export function upstreamStatus(run, { dryRun = false } = {}) {
  if (!run) return { found: false, line: 'not run this week' };
  const conclusion = run.conclusion == null ? 'in progress' : CONCLUSIONS.includes(run.conclusion) ? run.conclusion : 'other';
  return { found: true, conclusion, dryRun: dryRun === true, line: dryRun === true ? `${conclusion}, dry run` : conclusion };
}

// The watch artifact exists only when the external-blockers `agent` job ran. jobs: the run's jobs (name, conclusion).
export function watchState({ jobs, watchAvailable }) {
  const agent = (jobs ?? []).find((job) => job.name === 'agent');
  if (!agent) return 'not available';
  if (agent.conclusion === 'skipped') return 'no watch matches to check this week';
  return watchAvailable ? 'available' : 'not available';
}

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
const EXTERNAL_REASONS = Object.freeze({
  'an upstream item was closed without being completed or merged, or could not be read': 'upstream item closed without completion or unreadable',
  'no valid release link': 'no valid release link',
  'the release is not one of the releases collected in this run': 'release not collected in this run',
  'the release could not be read': 'release unreadable',
  'possible match, not verified as certain': 'possible match, not verified',
  'a native blocker in another repository is not completed': 'blocker in another repository not completed',
  'closure limit reached': 'closure limit reached',
  '`blocked:external` was changed by hand after the workflow acted': 'label changed by hand',
});
const DETECTION_PREFIX = 'threat detection concluded';
const labelFor = (map, reason) => (Object.hasOwn(map, String(reason)) ? map[String(reason)] : 'other');
const externalReason = (reason) => (String(reason ?? '').startsWith(DETECTION_PREFIX) ? 'detection not clean' : labelFor(EXTERNAL_REASONS, reason));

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
// the functions above. writes: { deferred } of the sync. Line 1 is the marker; every quoted string passes safe().
export function renderStatusUpdate(model, facts, writes, { week, max = MAX_BODY_CHARS }) {
  const lines = [MARKER, `Week of ${week.startDate}`, ''];
  const section = (heading, body) => lines.push(`### ${heading}`, ...(body.length ? body : ['none']), '');
  const titleOf = (number) => model.byNumber.get(number)?.title ?? '';
  const { needs, findings, upstream } = facts;

  section('Done this week', [...bullets(null, facts.done.issues, ref), ...bullets('pull request', facts.done.prs, ref)]);
  section('Closed by the workflows', [
    ...bullets(null, facts.closed.items, (item) => `${ref(item)}: ${safe(item.class)}`),
    ...bullets('reported closed, but open', facts.closed.reportedClosedButOpen, (number) => ref({ number, title: titleOf(number) })),
  ]);
  section('Resolved external blockers', bullets(null, facts.resolved, ref));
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
    ...bullets(null, facts.epics, (item) => `epic #${item.issue}: ${item.reason}`),
    ...findings.risks.flatMap(findingLines),
    ...(writes.deferred > 0 ? [`- Project sync deferred ${writes.deferred} writes (budget of ${MAX_PROJECT_WRITES} reached)`] : []),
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
  return fit(lines, max);
}

// Bullet lines per section of a rendered body; "none" counts as 0.
export function sectionCounts(body) {
  const counts = {};
  let current = null;
  for (const line of body.split('\n')) {
    const heading = /^### (.+)$/.exec(line);
    if (heading) {
      current = heading[1];
      counts[current] = 0;
    } else if (current && line.startsWith('- ')) counts[current] += 1;
  }
  return counts;
}

// What a run writes to its step summary and artifact (Q10, O-4). Only a run that is a dry run for certain
// (`dryRun === true`) shows per-item values and the body. Every other run, scheduled or manual, live or frozen, shows
// counts only. The caller takes `dryRun` from resolveDryRun, never from the event name.
export function runReport({ dryRun, body, sync, outcome, writes }) {
  const sections = sectionCounts(body);
  const counts = { added: Number(sync.added) || 0, filled: Number(sync.filled) || 0, deferred: Number(sync.deferred) || 0 };
  const head = [
    `sections: ${Object.entries(sections).map(([heading, count]) => `${heading} ${count}`).join(', ')}`,
    `sync: added ${counts.added}, filled ${counts.filled}, deferred ${counts.deferred}`,
    `status update: ${outcome}`,
  ];
  if (dryRun === true) {
    return { summary: [...head, '', body].join('\n'), report: [...head, '', body].join('\n'), writesJson: { dryRun: true, sections, sync: counts, outcome, writes } };
  }
  const summary = head.join('\n');
  return { summary, report: summary, writesJson: { dryRun: false, sections, sync: counts, outcome } };
}
