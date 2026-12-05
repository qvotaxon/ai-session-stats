// Shared logic for native issue dependencies ("blocked by"), used by the unblock workflow
// (scripts/unblock-issues.mjs) and the one-off migration (scripts/migrate-issue-dependencies.mjs).
//
// Everything that decides something is a pure function over plain data, so the tests drive it with sample
// data and a fake API. Only ghApi() touches the network, through the GitHub CLI, with no shell involved.
// Issue bodies and comments are untrusted: they are parsed for issue references only, and no part of them
// is ever printed or passed on.
//
// REST endpoints used (GitHub docs, "REST API endpoints for issue dependencies"):
//   GET    /repos/{o}/{r}/issues/{n}/dependencies/blocked_by   issues that block {n}
//   GET    /repos/{o}/{r}/issues/{n}/dependencies/blocking     issues that {n} blocks
//   POST   /repos/{o}/{r}/issues/{n}/dependencies/blocked_by   body { issue_id } = the blocker's `id`, not its number

import { execFileSync } from 'node:child_process';

// ADR-0018: the first line of every comment a workflow writes.
export const MARKER = 'Filed by issue-management workflow';

// AGENTS.md: every agent-written issue body starts with this line; CONTRIBUTING.md "After a merge" skips those.
export const AGENT_MARKER = 'Filed by local agent';

export const LABELS = Object.freeze({
  blocked: 'status:blocked',
  ready: 'agent-ready',
  needsDecision: 'needs-human-decision',
  crossRepo: 'cross-repo',
});

const REF = /(?<![\w/])(?:([\w.-]+\/[\w.-]+))?#(\d+)\b/g;
const URL_REF = /github\.com\/([\w.-]+\/[\w.-]+)\/issues\/(\d+)\b/g;
const HEADER_LINE = /^[-*\s]*(?:\*\*)?Depends on:?(?:\*\*)?:?(.*)$/i;
const HEADING = /^#{1,6}\s/;
const DEPENDS_HEADING = /^#{1,6}\s*Depends on\s*:?\s*$/i;
const FENCE = /^ {0,3}(`{3,}|~{3,})/;

// The text of the "Depends on" header line or "### Depends on" section, outside code fences and quotes.
function dependsOnText(body) {
  const lines = String(body ?? '').replace(/\r\n|\r/g, '\n').split('\n');
  const picked = [];
  let inFence = false;
  let inSection = false;
  for (const line of lines) {
    if (FENCE.test(line)) {
      inFence = !inFence;
      continue;
    }
    if (inFence || line.trimStart().startsWith('>')) continue;
    if (DEPENDS_HEADING.test(line)) {
      inSection = true;
      continue;
    }
    if (inSection && HEADING.test(line)) inSection = false;
    if (inSection) {
      picked.push(line);
      continue;
    }
    const header = HEADER_LINE.exec(line);
    if (header) picked.push(header[1]);
  }
  return picked.join('\n');
}

// Returns { same: number[], other: string[] }: references to this repository (sorted, unique) and
// "owner/repo#n" references to another one.
export function parseDependsOn(body, repository) {
  const text = dependsOnText(body);
  const here = repository.toLowerCase();
  const same = new Set();
  const other = new Set();
  const add = (repo, n) => {
    if (!repo || repo.toLowerCase() === here) same.add(Number(n));
    else other.add(`${repo}#${n}`);
  };
  for (const m of text.matchAll(URL_REF)) add(m[1], m[2]);
  for (const m of text.replace(URL_REF, ' ').matchAll(REF)) add(m[1], m[2]);
  return { same: [...same].sort((a, b) => a - b), other: [...other].sort() };
}

const labelNames = (issue) => (issue.labels ?? []).map((l) => (typeof l === 'string' ? l : l.name));

// ADR-0018 "Respecting owner changes": workflow writes have the Actions identity as actor, so an event whose
// actor is the owner's account is a change by hand (local agents act as the owner, and count too).
// events: the issue's label events, oldest first: [{ event: 'labeled'|'unlabeled', label, actor }].
//   removedByHand: the owner removed the label at some point; the workflow never adds it again.
//   setByHand: a workflow event on the label (any actor other than the owner's account) came first, and the
//     owner's account added the label after it. A label the owner set at filing, before any workflow wrote
//     it, stays managed (owner decision, 2026-12-05).
export function handChanges(events, owner) {
  const removedByHand = new Set();
  const last = new Map();
  const workflowActed = new Set();
  for (const e of events) {
    if (e.event !== 'labeled' && e.event !== 'unlabeled') continue;
    last.set(e.label, e);
    if (e.actor !== owner) workflowActed.add(e.label);
    if (e.event === 'unlabeled' && e.actor === owner) removedByHand.add(e.label);
  }
  const setByHand = new Set(
    [...last]
      .filter(([label, e]) => e.event === 'labeled' && e.actor === owner && workflowActed.has(label))
      .map(([label]) => label),
  );
  return { removedByHand, setByHand };
}

// What to do for one open issue, given the current state of its native blockers.
// issue: { number, state, author, labels }; blockers: [{ ref, number, state, stateReason }]; labelEvents: see
// handChanges. Returns { skip: reason } or { actions, held } (both possibly empty): held names the changes
// withheld because the owner made the opposite change by hand. Mirrors CONTRIBUTING.md "After a merge",
// plus the re-block and decision cases.
export function planUnblock({ issue, blockers, owner, labelEvents = [], reopened = false }) {
  const plan = planFromState({ issue, blockers, owner, reopened });
  if (plan.skip) return plan;
  const { removedByHand, setByHand } = handChanges(labelEvents, owner);
  const withheld = (a) =>
    (a.type === 'add-label' && removedByHand.has(a.label)) || (a.type === 'remove-label' && setByHand.has(a.label));
  // The decision comment goes with its label: if the owner removed needs-human-decision, no comment either.
  const decisionHeld = plan.actions.some((a) => a.type === 'add-label' && a.label === LABELS.needsDecision && withheld(a));
  const actions = [];
  const held = [];
  for (const action of plan.actions) {
    if (withheld(action) || (action.type === 'comment' && decisionHeld)) held.push(action);
    else actions.push(action);
  }
  return { actions, held };
}

function planFromState({ issue, blockers, owner, reopened }) {
  const labels = labelNames(issue);
  if (issue.state !== 'open') return { skip: 'not open' };
  if (issue.author !== owner) return { skip: 'not authored by the owner' };
  if (labels.includes(LABELS.crossRepo)) return { skip: 'labelled cross-repo' };
  if (String(issue.body ?? '').startsWith(AGENT_MARKER)) return { skip: 'body starts with the local-agent marker' };
  if (labels.includes(LABELS.needsDecision)) return { skip: 'labelled needs-human-decision' };
  if (!labels.includes(LABELS.ready)) return { skip: 'not labelled agent-ready' };
  if (blockers.length === 0) return { skip: 'no native blockers' };

  const blocked = labels.includes(LABELS.blocked);
  if (blockers.some((b) => b.state !== 'closed')) {
    // Only a reopened blocker re-blocks; a closed or manual run never adds the label merely because one is open.
    return { actions: reopened && !blocked ? [{ type: 'add-label', label: LABELS.blocked }] : [] };
  }
  const notCompleted = blockers.filter((b) => b.stateReason !== 'completed').sort((a, b) => a.number - b.number);
  if (notCompleted.length > 0) {
    return {
      // Label first: a failure between the two writes then never repeats the comment, because an issue
      // labelled needs-human-decision is skipped on the next run.
      actions: [
        { type: 'add-label', label: LABELS.needsDecision },
        {
          type: 'comment',
          body: `${MARKER}\ndependency ${notCompleted[0].ref} was closed but not completed; this needs an owner decision.`,
        },
      ],
    };
  }
  return { actions: blocked ? [{ type: 'remove-label', label: LABELS.blocked }] : [] };
}

// Evaluates the issues affected by a change and applies (or, with dryRun, only reports) the plans.
// issueNumber set: the issues the changed issue blocks. Unset (manual run): every open agent-ready issue.
export async function unblock({ api, repository, owner, issueNumber, reopened = false, dryRun, log }) {
  const targets = issueNumber ? await api.blocking(issueNumber) : await api.listReadyIssues(owner);
  const results = [];
  for (const number of [...new Set(targets)].sort((a, b) => a - b)) {
    const issue = await api.getIssue(number);
    if (!issue) {
      log(`#${number}: skipped (not found)`);
      continue;
    }
    const blockers = await api.blockedBy(number);
    // The label events are read before any label is changed (ADR-0018, gate 3), and only when a change is possible.
    const first = planUnblock({ issue, blockers, owner, reopened });
    if (first.skip) {
      log(`#${number}: skipped (${first.skip})`);
      continue;
    }
    const plan = first.actions.length === 0 ? first : planUnblock({ issue, blockers, owner, reopened, labelEvents: await api.labelEvents(number) });
    for (const action of plan.held) {
      log(`#${number}: left alone, the owner changed it by hand (${action.type === 'comment' ? 'comment' : `${action.type} ${action.label}`})`);
    }
    if (plan.actions.length === 0 && plan.held.length === 0) log(`#${number}: no change`);
    for (const action of plan.actions) {
      const what = action.type === 'comment' ? 'comment' : `${action.type} ${action.label}`;
      log(`#${number}: ${dryRun ? 'would ' : ''}${what}`);
      if (!dryRun) await api.apply(number, action);
    }
    results.push({ number, actions: plan.actions });
  }
  return results;
}

// Migration: one planned native relation per "Depends on" reference that has none yet.
// issues: [{ number, body }]. Returns one entry per issue with something to say.
export async function planMigration({ api, repository, issues }) {
  const report = [];
  for (const issue of [...issues].sort((a, b) => a.number - b.number)) {
    const refs = parseDependsOn(issue.body, repository);
    if (refs.same.length === 0 && refs.other.length === 0) continue;
    const existing = new Set((await api.blockedBy(issue.number)).map((b) => b.number));
    const entry = { number: issue.number, add: [], present: [], skipped: [] };
    for (const n of refs.same) {
      if (n === issue.number) entry.skipped.push({ ref: `#${n}`, reason: 'refers to itself' });
      else if (existing.has(n)) entry.present.push(`#${n}`);
      else {
        const blocker = await api.getIssue(n);
        if (blocker) entry.add.push({ ref: `#${n}`, id: blocker.id });
        else entry.skipped.push({ ref: `#${n}`, reason: 'issue not found' });
      }
    }
    for (const ref of refs.other) {
      entry.skipped.push({ ref, reason: 'other repository; cross-repository dependencies are not verified' });
    }
    report.push(entry);
  }
  return report;
}

// Reports a migration plan and, with apply, creates the relations. A failed write is recorded and the run
// continues; the totals say how many relations were added, already present, skipped or failed.
export async function runMigration({ api, report, apply, log }) {
  const totals = { added: 0, present: 0, skipped: 0, failed: 0 };
  for (const entry of report) {
    for (const ref of entry.present) {
      log(`#${entry.number}: ${ref} already a native blocker`);
      totals.present += 1;
    }
    for (const skipped of entry.skipped) {
      log(`#${entry.number}: ${skipped.ref} skipped (${skipped.reason})`);
      totals.skipped += 1;
    }
    for (const add of entry.add) {
      if (!apply) {
        log(`#${entry.number}: would add blocked by ${add.ref}`);
        totals.added += 1;
        continue;
      }
      try {
        await api.addBlockedBy(entry.number, add.id);
        log(`#${entry.number}: blocked by ${add.ref}`);
        totals.added += 1;
      } catch {
        log(`#${entry.number}: FAILED to add blocked by ${add.ref}`);
        totals.failed += 1;
      }
    }
  }
  log(
    `${apply ? 'added' : 'dry run, would add'} ${totals.added}, already present ${totals.present}, skipped ${totals.skipped}, failed ${totals.failed}`,
  );
  return totals;
}

// GitHub CLI backed API. `gh` reads GH_TOKEN from the environment. No shell, fixed argument lists.
export function ghApi(repository) {
  const gh = (args, input) =>
    execFileSync('gh', args, { encoding: 'utf8', input, stdio: ['pipe', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
  const list = (path) => JSON.parse(gh(['api', '--paginate', '--slurp', path])).flat();
  const base = `repos/${repository}/issues`;
  const toBlocker = (i) => {
    const repo = String(i.repository_url ?? '').replace(/^.*\/repos\//, '') || repository;
    return {
      id: i.id,
      number: i.number,
      state: i.state,
      stateReason: i.state_reason ?? null,
      ref: repo.toLowerCase() === repository.toLowerCase() ? `#${i.number}` : `${repo}#${i.number}`,
    };
  };
  return {
    async getIssue(n) {
      try {
        const i = JSON.parse(gh(['api', `${base}/${n}`]));
        return { id: i.id, number: i.number, state: i.state, author: i.user?.login, labels: i.labels, body: i.body };
      } catch (error) {
        if (String(error.stderr).includes('404')) return null;
        throw error;
      }
    },
    async blockedBy(n) {
      return list(`${base}/${n}/dependencies/blocked_by`).map(toBlocker);
    },
    async blocking(n) {
      return list(`${base}/${n}/dependencies/blocking`)
        .filter((i) => i.state === 'open')
        .map((i) => i.number);
    },
    async labelEvents(n) {
      return list(`${base}/${n}/events`)
        .filter((e) => e.event === 'labeled' || e.event === 'unlabeled')
        .map((e) => ({ event: e.event, label: e.label?.name, actor: e.actor?.login }));
    },
    async listReadyIssues(creator) {
      return list(`${base}?state=open&labels=${LABELS.ready}&creator=${creator}&per_page=100`)
        .filter((i) => !i.pull_request)
        .map((i) => i.number);
    },
    async addBlockedBy(n, blockerId) {
      gh(['api', '--method', 'POST', `${base}/${n}/dependencies/blocked_by`, '-F', `issue_id=${blockerId}`]);
    },
    async listOpenIssues(author) {
      return list(`${base}?state=open&creator=${author}&per_page=100`)
        .filter((i) => !i.pull_request)
        .map((i) => ({ number: i.number, body: i.body }));
    },
    async apply(n, action) {
      const target = ['--repo', repository];
      if (action.type === 'comment') gh(['issue', 'comment', String(n), ...target, '--body-file', '-'], action.body);
      else if (action.type === 'add-label') gh(['issue', 'edit', String(n), ...target, '--add-label', action.label]);
      else if (action.type === 'remove-label') gh(['issue', 'edit', String(n), ...target, '--remove-label', action.label]);
      else throw new Error(`unknown action ${action.type}`);
    },
  };
}
