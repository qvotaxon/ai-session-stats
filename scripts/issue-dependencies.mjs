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

// What to do for one open issue, given the current state of its native blockers.
// issue: { number, state, author, labels }; blockers: [{ ref, number, state, stateReason }].
// Returns { skip: reason } or { actions: [...] } (possibly empty). Mirrors CONTRIBUTING.md "After a merge".
export function planUnblock({ issue, blockers, owner }) {
  const labels = labelNames(issue);
  if (issue.state !== 'open') return { skip: 'not open' };
  if (issue.author !== owner) return { skip: 'not authored by the owner' };
  if (labels.includes(LABELS.crossRepo)) return { skip: 'labelled cross-repo' };
  if (labels.includes(LABELS.needsDecision)) return { skip: 'labelled needs-human-decision' };
  if (!labels.includes(LABELS.ready)) return { skip: 'not labelled agent-ready' };
  if (blockers.length === 0) return { skip: 'no native blockers' };

  const blocked = labels.includes(LABELS.blocked);
  if (blockers.some((b) => b.state !== 'closed')) {
    return { actions: blocked ? [] : [{ type: 'add-label', label: LABELS.blocked }] };
  }
  const notCompleted = blockers.filter((b) => b.stateReason !== 'completed').sort((a, b) => a.number - b.number);
  if (notCompleted.length > 0) {
    return {
      actions: [
        {
          type: 'comment',
          body: `${MARKER}\ndependency ${notCompleted[0].ref} was closed but not completed; this needs an owner decision.`,
        },
        { type: 'add-label', label: LABELS.needsDecision },
      ],
    };
  }
  return { actions: blocked ? [{ type: 'remove-label', label: LABELS.blocked }] : [] };
}

// Evaluates the issues affected by a change and applies (or, with dryRun, only reports) the plans.
// issueNumber set: the issues the changed issue blocks. Unset (manual run): every open agent-ready issue.
export async function unblock({ api, repository, owner, issueNumber, dryRun, log }) {
  const targets = issueNumber ? await api.blocking(issueNumber) : await api.listReadyIssues();
  const results = [];
  for (const number of [...new Set(targets)].sort((a, b) => a - b)) {
    const issue = await api.getIssue(number);
    if (!issue) {
      log(`#${number}: skipped (not found)`);
      continue;
    }
    const plan = planUnblock({ issue, blockers: await api.blockedBy(number), owner });
    if (plan.skip) {
      log(`#${number}: skipped (${plan.skip})`);
      continue;
    }
    if (plan.actions.length === 0) log(`#${number}: no change`);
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
        return { id: i.id, number: i.number, state: i.state, author: i.user?.login, labels: i.labels };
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
    async listReadyIssues() {
      return list(`${base}?state=open&labels=${LABELS.ready}&per_page=100`)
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
