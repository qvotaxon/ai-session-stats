// Deterministic part of the weekly external-blocker workflow (.github/workflows/issue-external-blockers.md, ADR-0018).
//
// Modes (first argument):
//   collect         Runs in the write job after apply-upstream and only reads. Writes the Watch-for lines and the releases
//                   published since the last run to a file that the agent job downloads.
//   skip-if-empty   Runs in the agent job, offline. Skips the agent when the collected file holds nothing to match.
//   apply-upstream  Runs in its own write job before the agent. Resolves, without AI, the blockers whose linked upstream
//                   issue or pull request is closed as completed or merged.
//   apply-watch     Runs as a custom safe-output job after the agent. Re-checks every match the agent reports and only then
//                   acts on it. The agent never writes.
//
// Gates (ADR-0018): the target issue is open, authored by the repository owner and labelled blocked:external; at most one
// issue is closed per mode and run; only a pure tracker is closed, always as completed, always after the evidence comment.
// Issue bodies, release notes and the agent's output are untrusted: they are parsed or compared, never executed, and only
// values this script validated reach a command.
//
// The collected data and the results are plain JSON so the weekly planning run can read them.

import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';

export const MARKER = 'Filed by issue-management workflow';
export const LABEL_EXTERNAL = 'blocked:external';
export const LABEL_BLOCKED = 'status:blocked';
export const RELEASE_REPOS = Object.freeze(['anthropics/claude-code', 'github/copilot-cli']);
const MAX_RELEASE_BODY = 4000;
const DEFAULT_LOOKBACK_DAYS = 14;

const FENCE = /^ {0,3}(`{3,}|~{3,})/;
const WATCH_LINE = /^[-*\s]*(?:\*\*)?Watch for:?(?:\*\*)?:?\s*(.+)$/i;
const PURE_TRACKER_LINE = /^[-*\s]*(?:\*\*)?Pure tracker:?(?:\*\*)?:?\s*yes\s*$/im;
const UPSTREAM_URL = /github\.com\/([\w.-]+\/[\w.-]+)\/(issues|pull)\/(\d+)\b/g;
const UPSTREAM_REF = /(?<![\w/])([\w.-]+\/[\w.-]+)#(\d+)\b/g;
const LOCAL_DEPENDS = /^[-*\s]*(?:\*\*)?Depends on:?(?:\*\*)?:?(.*)$/i;
const LOCAL_REF = /(?<![\w/])#(\d+)\b/g;
const RELEASE_URL = /^https:\/\/github\.com\/([\w.-]+\/[\w.-]+)\/releases\/tag\/([^\s/?#]+)$/;

// Body lines outside code fences and block quotes: text quoted from someone else is data.
function ownLines(body) {
  const lines = String(body ?? '').replace(/\r\n|\r/g, '\n').split('\n');
  const kept = [];
  let inFence = false;
  for (const line of lines) {
    if (FENCE.test(line)) {
      inFence = !inFence;
      continue;
    }
    if (inFence || line.trimStart().startsWith('>')) continue;
    kept.push(line);
  }
  return kept;
}

// { upstream: [{ repo, number }], watch: string[] } from an issue body. Links to this repository are not external.
export function parseBlockers(body, thisRepo) {
  const upstream = new Map();
  const watch = [];
  for (const line of ownLines(body)) {
    const w = WATCH_LINE.exec(line);
    if (w) {
      watch.push(w[1].trim());
      continue;
    }
    for (const m of line.matchAll(UPSTREAM_URL)) upstream.set(`${m[1]}#${m[3]}`.toLowerCase(), { repo: m[1], number: Number(m[3]) });
    for (const m of line.matchAll(UPSTREAM_REF)) upstream.set(`${m[1]}#${m[2]}`.toLowerCase(), { repo: m[1], number: Number(m[2]) });
  }
  const here = String(thisRepo).toLowerCase();
  return { upstream: [...upstream.values()].filter((u) => u.repo.toLowerCase() !== here), watch };
}

export function isPureTracker(body) {
  return ownLines(body).some((line) => PURE_TRACKER_LINE.test(line));
}

// Same-repository issue numbers named on a "Depends on" line.
export function localDependsOn(body) {
  const numbers = new Set();
  for (const line of ownLines(body)) {
    const d = LOCAL_DEPENDS.exec(line);
    if (d) for (const m of d[1].matchAll(LOCAL_REF)) numbers.add(Number(m[1]));
  }
  return [...numbers];
}

// 'resolved' (closed as completed, or merged), 'open', or 'check' (closed another way: a human decides).
export function classifyUpstream(item) {
  if (item.state === 'open') return 'open';
  if (item.pull_request) return item.pull_request.merged_at ? 'resolved' : 'check';
  return item.state_reason === 'completed' ? 'resolved' : 'check';
}

// The gates every write target passes, re-checked by every mode.
export function isEligible(issue, owner) {
  return (
    issue.state === 'open' &&
    !issue.pull_request &&
    String(issue.user?.login ?? '').toLowerCase() === String(owner).toLowerCase() &&
    (issue.labels ?? []).some((l) => (typeof l === 'string' ? l : l.name) === LABEL_EXTERNAL)
  );
}

export function hasLabel(issue, name) {
  return (issue.labels ?? []).some((l) => (typeof l === 'string' ? l : l.name) === name);
}

// The release the agent names must be a release page of a watched repository; returns { repo, tag } or null.
export function parseReleaseUrl(url) {
  const m = RELEASE_URL.exec(String(url ?? ''));
  if (!m || !RELEASE_REPOS.includes(m[1])) return null;
  let tag;
  try {
    tag = decodeURIComponent(m[2]);
  } catch {
    return null;
  }
  return { repo: m[1], tag };
}

export function commentBody(evidence, runUrl) {
  const lines = [MARKER, '', ...evidence];
  if (runUrl) lines.push('', `Run: ${runUrl}`);
  return lines.join('\n');
}

// --- GitHub access (the only code that touches the network) ---

export function ghApi(path, { method = 'GET', fields = {}, input } = {}) {
  const args = ['api', '--method', method, path];
  for (const [k, v] of Object.entries(fields)) args.push('-f', `${k}=${v}`);
  if (input !== undefined) args.push('--input', '-');
  const out = execFileSync('gh', args, { encoding: 'utf8', input: input === undefined ? undefined : JSON.stringify(input), stdio: ['pipe', 'pipe', 'pipe'] });
  return out.trim() ? JSON.parse(out) : null;
}

function listOwnerBlockers(api, repo, owner) {
  const issues = api(`repos/${repo}/issues?state=open&labels=${encodeURIComponent(LABEL_EXTERNAL)}&creator=${encodeURIComponent(owner)}&per_page=100`);
  return (issues ?? []).filter((i) => isEligible(i, owner));
}

function upstreamStates(api, upstream) {
  return upstream.map((u) => {
    try {
      return { ...u, status: classifyUpstream(api(`repos/${u.repo}/issues/${u.number}`)) };
    } catch {
      return { ...u, status: 'check' };
    }
  });
}

// True when something other than the external blocker still blocks the issue. Errors count as blocking: keep the label.
export function otherBlockers(api, repo, issue) {
  try {
    const native = api(`repos/${repo}/issues/${issue.number}/dependencies/blocked_by?per_page=100`) ?? [];
    if (native.some((d) => d.state === 'open')) return true;
    return localDependsOn(issue.body).some((n) => api(`repos/${repo}/issues/${n}`).state === 'open');
  } catch {
    return true;
  }
}

// Comment, unlabel, close. `budget.closures` is the number of closures left in this run.
export function resolveIssue(api, repo, issue, evidence, runUrl, budget) {
  const tracker = isPureTracker(issue.body);
  if (tracker && budget.closures < 1) return { done: false, reason: 'closure limit reached' };
  api(`repos/${repo}/issues/${issue.number}/comments`, { method: 'POST', fields: { body: commentBody(evidence, runUrl) } });
  api(`repos/${repo}/issues/${issue.number}/labels/${encodeURIComponent(LABEL_EXTERNAL)}`, { method: 'DELETE' });
  if (hasLabel(issue, LABEL_BLOCKED) && !otherBlockers(api, repo, issue)) {
    api(`repos/${repo}/issues/${issue.number}/labels/${encodeURIComponent(LABEL_BLOCKED)}`, { method: 'DELETE' });
  }
  if (tracker) {
    api(`repos/${repo}/issues/${issue.number}`, { method: 'PATCH', fields: { state: 'closed', state_reason: 'completed' } });
    budget.closures -= 1;
  }
  return { done: true, closed: tracker };
}

export function applyUpstream({ api, repo, owner, runUrl }) {
  const budget = { closures: 1 };
  const result = { resolved: [], check: [], waiting: [] };
  for (const issue of listOwnerBlockers(api, repo, owner)) {
    const { upstream, watch } = parseBlockers(issue.body, repo);
    if (upstream.length === 0) continue;
    const states = upstreamStates(api, upstream);
    const link = (u) => `https://github.com/${u.repo}/issues/${u.number}`;
    const odd = states.filter((s) => s.status === 'check');
    if (odd.length > 0) {
      result.check.push({ issue: issue.number, reason: 'an upstream item was closed without being completed or merged, or could not be read', items: odd.map(link) });
      continue;
    }
    if (states.some((s) => s.status === 'open') || watch.length > 0) {
      result.waiting.push({ issue: issue.number });
      continue;
    }
    const evidence = ['Every upstream item this issue waits for is resolved (closed as completed, or merged):', ...states.map((s) => `- ${link(s)}`)];
    const r = resolveIssue(api, repo, issue, evidence, runUrl, budget);
    if (r.done) result.resolved.push({ issue: issue.number, closed: r.closed, evidence: states.map(link) });
    else result.waiting.push({ issue: issue.number, reason: r.reason });
  }
  return result;
}

// Releases of the watched tools published since `since` (an ISO date). Release notes are untrusted data.
export function collectReleases(api, since) {
  const releases = [];
  for (const repo of RELEASE_REPOS) {
    for (const r of api(`repos/${repo}/releases?per_page=30`) ?? []) {
      if (r.draft || !r.published_at || r.published_at <= since) continue;
      releases.push({ repo, tag: r.tag_name, url: r.html_url, published_at: r.published_at, body: String(r.body ?? '').slice(0, MAX_RELEASE_BODY) });
    }
  }
  return releases;
}

export function collect({ api, repo, owner, since }) {
  const watching = [];
  for (const issue of listOwnerBlockers(api, repo, owner)) {
    const { watch } = parseBlockers(issue.body, repo);
    if (watch.length > 0) watching.push({ issue: issue.number, title: issue.title, watch });
  }
  const releases = watching.length > 0 ? collectReleases(api, since) : [];
  return { since, watching, releases };
}

export function isMatchable(data) {
  return (data?.watching?.length ?? 0) > 0 && (data?.releases?.length ?? 0) > 0;
}

// A match is certain only when the agent says so, the release exists in a watched repository, the quote is verbatim in its
// notes, and the issue has exactly one Watch-for line and no unresolved upstream item. Anything else is a "please check".
export function applyWatch({ api, repo, owner, runUrl, items }) {
  const budget = { closures: 1 };
  const result = { resolved: [], check: [] };
  const handled = new Set();
  for (const item of items) {
    const number = Number(item.issue_number);
    if (!Number.isInteger(number) || number < 1 || handled.has(number)) continue;
    handled.add(number);
    let issue;
    try {
      issue = api(`repos/${repo}/issues/${number}`);
    } catch {
      continue;
    }
    if (!isEligible(issue, owner)) continue;
    const release = parseReleaseUrl(item.release_url);
    const quote = String(item.quote ?? '').trim();
    const why = String(item.explanation ?? '').trim().slice(0, 500);
    const checkEntry = (reason) => ({ issue: number, release_url: release ? item.release_url : null, reason, agent_explanation: why });
    if (!release) {
      result.check.push(checkEntry('no valid release link'));
      continue;
    }
    let notes;
    try {
      notes = api(`repos/${release.repo}/releases/tags/${encodeURIComponent(release.tag)}`);
    } catch {
      result.check.push(checkEntry('the release could not be read'));
      continue;
    }
    const { upstream, watch } = parseBlockers(issue.body, repo);
    const certain =
      item.certainty === 'certain' &&
      quote.length > 0 &&
      String(notes?.body ?? '').includes(quote) &&
      watch.length === 1 &&
      upstreamStates(api, upstream).every((u) => u.status === 'resolved');
    if (!certain) {
      result.check.push(checkEntry('possible match, not verified as certain'));
      continue;
    }
    const evidence = [`Watched capability: ${watch[0]}`, `Release: ${item.release_url}`, 'Quoted from the release notes:', ...quote.split('\n').map((l) => `> ${l}`)];
    const r = resolveIssue(api, repo, issue, evidence, runUrl, budget);
    if (r.done) result.resolved.push({ issue: number, closed: r.closed, release_url: item.release_url });
    else result.check.push(checkEntry(r.reason));
  }
  return result;
}

// Date of the last successful run of this workflow, else a fixed look-back.
export function sinceDate(api, repo, workflowFile, now = new Date()) {
  try {
    const runs = api(`repos/${repo}/actions/workflows/${encodeURIComponent(workflowFile)}/runs?status=success&per_page=1`);
    const last = runs?.workflow_runs?.[0]?.created_at;
    if (last) return last;
  } catch {
    // fall through to the look-back
  }
  return new Date(now.getTime() - DEFAULT_LOOKBACK_DAYS * 86400000).toISOString();
}

function writeJson(path, data) {
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(path, `${JSON.stringify(data, null, 2)}\n`);
}

function main(mode) {
  const repo = process.env.GITHUB_REPOSITORY;
  const owner = process.env.GITHUB_REPOSITORY_OWNER;
  if (!repo || !owner) throw new Error('GITHUB_REPOSITORY and GITHUB_REPOSITORY_OWNER are required');
  const runUrl = process.env.GITHUB_SERVER_URL && process.env.GITHUB_RUN_ID ? `${process.env.GITHUB_SERVER_URL}/${repo}/actions/runs/${process.env.GITHUB_RUN_ID}` : '';
  const out = process.env.BLOCKERS_OUT;
  if (!out) throw new Error('BLOCKERS_OUT is required');
  if (mode === 'collect') {
    const data = collect({ api: ghApi, repo, owner, since: sinceDate(ghApi, repo, process.env.BLOCKERS_WORKFLOW_FILE ?? 'issue-external-blockers.lock.yml') });
    writeJson(out, data);
    return;
  }
  if (mode === 'skip-if-empty') {
    // Agent job, no network: skip the agent (no AI credits) when the collected data holds nothing to match.
    const data = JSON.parse(readFileSync(out, 'utf8'));
    if (!isMatchable(data) && process.env.GH_AW_SAFE_OUTPUTS) {
      appendFileSync(process.env.GH_AW_SAFE_OUTPUTS, `${JSON.stringify({ type: 'noop', message: 'No Watch for line or no new release since the last run: nothing for the agent to match.' })}\n`);
    }
    return;
  }
  if (mode === 'apply-upstream') {
    writeJson(out, applyUpstream({ api: ghApi, repo, owner, runUrl }));
    return;
  }
  if (mode === 'apply-watch') {
    const raw = JSON.parse(readFileSync(process.env.GH_AW_AGENT_OUTPUT, 'utf8'));
    const items = (raw.items ?? []).filter((i) => i.type === 'watch_match');
    writeJson(out, applyWatch({ api: ghApi, repo, owner, runUrl, items }));
    return;
  }
  throw new Error(`unknown mode: ${mode}`);
}

if (import.meta.url === `file://${process.argv[1].replace(/\\/g, '/')}` || process.argv[1]?.endsWith('external-blockers.mjs')) {
  try {
    main(process.argv[2]);
  } catch (err) {
    console.error(`external-blockers: ${err.message}`);
    process.exit(1);
  }
}
