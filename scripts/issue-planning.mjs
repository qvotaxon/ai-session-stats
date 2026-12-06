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

import { agentReadyCandidate, missingSections } from './issue-triage.mjs';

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
const isWaitingPr = (pr, owner) =>
  pr.isDraft === true &&
  pr.isCrossRepository === false &&
  sameLogin(pr.author?.login, owner) &&
  /^Fixes #\d+/.test(String(pr.body ?? '').split(/\r?\n/)[0]);

export function needsOwner({ model, prs }) {
  return {
    needsHumanDecision: model.open.filter((node) => node.labels.includes('needs-human-decision')).map(reference),
    agentReadyCandidates: agentReadyCandidates(model).map(reference),
    pullRequestsWaiting: prs.filter((pr) => isWaitingPr(pr, model.owner)).map((pr) => ({ number: pr.number, title: pr.title })),
    bodiesToRewrite: model.open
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
