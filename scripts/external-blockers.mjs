// Deterministic part of the weekly external-blocker workflow (.github/workflows/issue-external-blockers.md, ADR-0018).
//
// Modes (first argument):
//   apply-upstream  Runs in its own write job before the agent. Resolves, without AI, the blockers whose linked upstream
//                   issue or pull request is closed as completed or merged.
//   collect         Runs in the same job after apply-upstream and only reads. Writes the Watch-for lines and the releases
//                   published since the last run to a file that the agent job downloads, and sets the job output
//                   `matchable`, which the agent job's `if` reads: no Watch-for line or no new release, no agent run.
//   apply-watch     Runs as a custom safe-output job after the agent. Re-checks every match the agent reports and only then
//                   acts on it. The agent never writes.
//   report-rejected Runs as the read-only job `watch_rejected` after the agent, whether or not the watch-match job runs. Counts
//                   the reported items the safe-output validation rejected and writes the number to the step summary, a
//                   warning and a small result file. It never fails the run and never writes to an issue (#485).
//
// Dry run (resolveDryRun): both apply modes run every check but make none of the four writes (remove blocked:external,
// remove status:blocked, comment, close); the result JSON and the step summary list what each would do. A manual run
// follows its `dry_run` input (default true); a scheduled run is live only if EXTERNAL_BLOCKERS_DRY_RUN is exactly "false".
//
// Gates (ADR-0018): the target issue is open, authored by the repository owner and labelled blocked:external; a label the
// owner changed by hand after a workflow acted is left alone (no label change, no comment, no closure); at most ONE issue is
// closed per run across apply-upstream and apply-watch, and only an issue marked "Close when unblocked: yes", always as completed, after the evidence
// comment. Issue bodies, release notes and the agent's output are untrusted: they are parsed or compared, never executed,
// and only values this script validated reach a command.
//
// The collected data and the results are plain JSON so the weekly planning run can read them.

import { execFileSync } from 'node:child_process';
import { appendFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';

export const MARKER = 'Filed by issue-management workflow';
export const WORKFLOW_ID = 'issue-external-blockers';
export const LABEL_EXTERNAL = 'blocked:external';
export const LABEL_BLOCKED = 'status:blocked';
export const RELEASE_REPOS = Object.freeze(['anthropics/claude-code', 'github/copilot-cli']);
export const MAX_CLOSURES_PER_RUN = 1;
// Every reason text the result files carry. The weekly planning run maps these texts to labels (issue-planning.mjs imports
// this object), so a reason is written here once and a text that differs can no longer fall through to "other".
export const REASON = Object.freeze({
  heldByHand: `${LABEL_EXTERNAL} was changed by hand after the workflow acted`,
  foreignBlocker: 'a native blocker in another repository is not completed',
  closureLimit: 'closure limit reached',
  upstreamUnreadable: 'an upstream item was closed without being completed or merged, or could not be read',
  noReleaseLink: 'no valid release link',
  releaseNotCollected: 'the release is not one of the releases collected in this run',
  releaseUnreadable: 'the release could not be read',
  possibleMatch: 'possible match, not verified as certain',
  invalidIssueNumber: 'the issue number is not a positive whole number',
  duplicateMatch: 'another match for this issue was already handled in this run',
  notEligible: `not an open issue of the owner labelled ${LABEL_EXTERNAL}`,
});
export const DETECTION_REASON_PREFIX = 'threat detection concluded';
// The most blockers the listing returns (one page, no paging). The agent reports at most one match per blocker, so the
// safe-output job `watch-match` accepts that many items: `max` in .github/workflows/issue-external-blockers.md must equal
// this number (a test compares both and the compiled lock). Writes are NOT limited by it: every `certain` match that
// passes the checks resolves its issue (removes blocked:external, and status:blocked when no other blocker remains, and
// posts a comment), with no per-run cap, so one run can make one write set per watched blocker, at most this many.
// Only the closure of a "Close when unblocked: yes" tracker is capped, by MAX_CLOSURES_PER_RUN.
export const BLOCKER_LIST_LIMIT = 100;
export const MAX_WATCH_MATCHES = BLOCKER_LIST_LIMIT;
const MAX_RELEASE_BODY = 4000;
// The fields collectReleases reads, with the body cut at the same length it applies again below.
const RELEASE_FIELDS_JQ = `[.[] | {tag_name, html_url, published_at, draft, body: ((.body // "") | .[0:${MAX_RELEASE_BODY}])}]`;
const DEFAULT_LOOKBACK_DAYS = 14;

const FENCE = /^ {0,3}(`{3,}|~{3,})/;
const WATCH_LINE = /^[-*\s]*(?:\*\*)?Watch for:?(?:\*\*)?:?\s*(.+)$/i;
const CLOSE_WHEN_UNBLOCKED_LINE = /^[-*\s]*(?:\*\*)?Close when unblocked:?(?:\*\*)?:?\s*yes\s*$/im;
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

export function closeWhenUnblocked(body) {
  return ownLines(body).some((line) => CLOSE_WHEN_UNBLOCKED_LINE.test(line));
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

const labelName = (l) => (typeof l === 'string' ? l : l.name);

export function hasLabel(issue, name) {
  return (issue.labels ?? []).some((l) => labelName(l) === name);
}

// The gates every write target passes, re-checked by every mode.
export function isEligible(issue, owner) {
  return (
    issue.state === 'open' &&
    !issue.pull_request &&
    String(issue.user?.login ?? '').toLowerCase() === String(owner).toLowerCase() &&
    hasLabel(issue, LABEL_EXTERNAL)
  );
}

// ADR-0018 "Respecting owner changes". Workflow writes have the Actions identity as actor, so an event whose actor is the
// owner's account is a change by hand (local agents act as the owner and count too). A label is held when the owner's
// account changed it after somebody else (the workflow) did: the workflow then leaves it alone. A label the owner set
// and nothing else touched (for example when filing the issue) is not held.
// events: the issue's events, oldest first: [{ event, label: { name }, actor: { login } }].
export function heldLabels(events, owner) {
  const me = String(owner).toLowerCase();
  const workflowActed = new Set();
  const held = new Set();
  for (const e of events ?? []) {
    if (e.event !== 'labeled' && e.event !== 'unlabeled') continue;
    const label = e.label?.name;
    if (!label) continue;
    if (String(e.actor?.login ?? '').toLowerCase() === me) {
      if (workflowActed.has(label)) held.add(label);
    } else {
      workflowActed.add(label);
    }
  }
  return held;
}

const EVENT_PAGE = 100;
const MAX_EVENT_PAGES = 10;

// Every event of the issue, oldest first, so the newest hand change is never dropped. If the issue has more events than
// the pages allow, fail closed: both labels count as held.
function readHeld(api, repo, issue, owner) {
  const events = [];
  for (let page = 1; page <= MAX_EVENT_PAGES; page += 1) {
    const batch = api(`repos/${repo}/issues/${issue.number}/events?per_page=${EVENT_PAGE}&page=${page}`) ?? [];
    events.push(...batch);
    if (batch.length < EVENT_PAGE) return heldLabels(events, owner);
  }
  return new Set([LABEL_EXTERNAL, LABEL_BLOCKED]);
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

// The first line is the marker. The workflow line and the hidden id are the second sign: custom jobs do not get
// gh-aw's generated footer, so they write their own.
export function commentBody(evidence, runUrl) {
  const lines = [MARKER, '', ...evidence, '', `Generated by the ${WORKFLOW_ID} workflow${runUrl ? `: ${runUrl}` : ''}`, `<!-- gh-aw-workflow-id: ${WORKFLOW_ID} -->`];
  return lines.join('\n');
}

// --- GitHub access (the only code that touches the network) ---

// `jq` trims the response inside gh, before it reaches the buffer. maxBuffer is 64 MiB, as in the other scripts.
export function ghApi(path, { method = 'GET', fields = {}, jq } = {}) {
  const args = ['api', '--method', method, path];
  if (jq) args.push('--jq', jq);
  for (const [k, v] of Object.entries(fields)) args.push('-f', `${k}=${v}`);
  const out = execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'pipe'] });
  return out.trim() ? JSON.parse(out) : null;
}

function listOwnerBlockers(api, repo, owner) {
  const issues = api(`repos/${repo}/issues?state=open&labels=${encodeURIComponent(LABEL_EXTERNAL)}&creator=${encodeURIComponent(owner)}&per_page=${BLOCKER_LIST_LIMIT}`);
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

// True unless every other blocker is closed as COMPLETED (CONTRIBUTING.md "After a merge"): an open one, one closed as
// not planned, or an error all keep status:blocked.
const done = (d) => d.state === 'closed' && d.state_reason === 'completed';

function nativeBlockers(api, repo, issue) {
  return api(`repos/${repo}/issues/${issue.number}/dependencies/blocked_by?per_page=100`) ?? [];
}

// A native blocker that lives in another repository and is not completed: the docs do not say whether such dependencies
// exist, so the workflow never resolves an issue that has one.
export function openForeignBlocker(native, repo) {
  const here = `/repos/${String(repo).toLowerCase()}`;
  return native.some((d) => {
    const url = String(d.repository_url ?? '').toLowerCase();
    return url !== '' && !url.endsWith(here) && !done(d);
  });
}

export function otherBlockers(api, repo, issue) {
  try {
    const native = nativeBlockers(api, repo, issue);
    if (!native.every(done)) return true;
    return !localDependsOn(issue.body).every((n) => done(api(`repos/${repo}/issues/${n}`)));
  } catch {
    return true;
  }
}

// Manual runs choose through the `dry_run` input (default true); scheduled runs are dry until the repository variable
// EXTERNAL_BLOCKERS_DRY_RUN is the exact string "false". Anything else is dry. Same rule as issue-housekeeping.mjs.
export function resolveDryRun({ eventName, inputDryRun, varDryRun }) {
  if (eventName === 'workflow_dispatch') return inputDryRun !== 'false';
  return varDryRun !== 'false';
}

// Label first, then comment, then close: a failure part-way never repeats the comment on the next run, because the
// issue no longer carries blocked:external. `budget.closures` is the number of closures left in this run.
// Returns { done: false, ... } without writing when the issue must be left alone. When `dryRun` is true, every check and
// the closure budget behave as in a live run, but none of the four writes happens: the writes it would make come back in
// `would`. This is the one gate for apply-upstream and apply-watch.
export function resolveIssue(api, repo, issue, owner, evidence, runUrl, budget, dryRun = true) {
  const held = readHeld(api, repo, issue, owner);
  if (held.has(LABEL_EXTERNAL)) return { done: false, held: true, reason: REASON.heldByHand };
  if (openForeignBlocker(nativeBlockers(api, repo, issue), repo)) {
    return { done: false, reason: REASON.foreignBlocker };
  }
  const tracker = closeWhenUnblocked(issue.body);
  if (tracker && budget.closures < 1) return { done: false, reason: REASON.closureLimit };
  const would = [`remove ${LABEL_EXTERNAL}`];
  const write = (path, options) => {
    if (!dryRun) api(path, options);
  };
  write(`repos/${repo}/issues/${issue.number}/labels/${encodeURIComponent(LABEL_EXTERNAL)}`, { method: 'DELETE' });
  if (hasLabel(issue, LABEL_BLOCKED) && !held.has(LABEL_BLOCKED) && !otherBlockers(api, repo, issue)) {
    would.push(`remove ${LABEL_BLOCKED}`);
    write(`repos/${repo}/issues/${issue.number}/labels/${encodeURIComponent(LABEL_BLOCKED)}`, { method: 'DELETE' });
  }
  would.push('comment');
  write(`repos/${repo}/issues/${issue.number}/comments`, { method: 'POST', fields: { body: commentBody(evidence, runUrl) } });
  if (tracker) {
    would.push('close');
    write(`repos/${repo}/issues/${issue.number}`, { method: 'PATCH', fields: { state: 'closed', state_reason: 'completed' } });
    budget.closures -= 1;
  }
  return dryRun ? { done: true, would } : { done: true, closed: tracker };
}

const message = (err) => String(err?.message ?? err).split('\n')[0].slice(0, 300);

export function applyUpstream({ api, repo, owner, runUrl, closures = MAX_CLOSURES_PER_RUN, dryRun = true }) {
  const budget = { closures };
  // A dry run resolves nothing: its would-entries go under `wouldResolve`, so nothing that reads `resolved` (the weekly
  // planning report) mistakes them for a blocker that was resolved.
  const result = { dryRun, resolved: [], ...(dryRun && { wouldResolve: [] }), check: [], waiting: [], held: [], failed: [] };
  for (const issue of listOwnerBlockers(api, repo, owner)) {
    try {
      const { upstream, watch } = parseBlockers(issue.body, repo);
      if (upstream.length === 0) continue;
      const states = upstreamStates(api, upstream);
      const link = (u) => `https://github.com/${u.repo}/issues/${u.number}`;
      const odd = states.filter((s) => s.status === 'check');
      if (odd.length > 0) {
        result.check.push({ issue: issue.number, reason: REASON.upstreamUnreadable, items: odd.map(link) });
        continue;
      }
      if (states.some((s) => s.status === 'open') || watch.length > 0) {
        result.waiting.push({ issue: issue.number });
        continue;
      }
      const evidence = ['Every upstream item this issue waits for is resolved (closed as completed, or merged):', ...states.map((s) => `- ${link(s)}`)];
      const r = resolveIssue(api, repo, issue, owner, evidence, runUrl, budget, dryRun);
      if (r.done && dryRun) result.wouldResolve.push({ issue: issue.number, evidence: states.map(link), would: r.would });
      else if (r.done) result.resolved.push({ issue: issue.number, closed: r.closed, evidence: states.map(link) });
      else if (r.held) result.held.push({ issue: issue.number, reason: r.reason });
      else result.waiting.push({ issue: issue.number, reason: r.reason });
    } catch (err) {
      result.failed.push({ issue: issue.number, error: message(err) });
    }
  }
  result.closuresUsed = closures - budget.closures;
  return result;
}

// Releases of the watched tools published since `since` (an ISO date). Release notes are untrusted data.
export function collectReleases(api, since) {
  const releases = [];
  for (const repo of RELEASE_REPOS) {
    for (const r of api(`repos/${repo}/releases?per_page=30`, { jq: RELEASE_FIELDS_JQ }) ?? []) {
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

const normalizeLine = (line) => line.trim().replace(/^(?:[-*+]|\d+[.)])\s+/, '').trim();
const splitLines = (text) => String(text ?? '').replace(/\r\n|\r/g, '\n').split('\n').map(normalizeLine).filter(Boolean);

// The quote must be made of whole lines (or bullets) of the release notes, not a fragment, and must say something:
// at least 20 characters or 4 words. This is a mechanical check that the agent quoted the notes; it does not check
// that the quote shows the watched capability, which stays the agent's judgment.
export function isWholeLineQuote(quote, notesBody) {
  const quoted = splitLines(quote);
  if (quoted.length === 0) return false;
  const joined = quoted.join(' ');
  if (joined.length < 20 && joined.split(/\s+/).length < 4) return false;
  const lines = new Set(splitLines(notesBody));
  return quoted.every((line) => lines.has(line));
}

// Text that reaches a public comment: no mentions, no HTML, no auto-closing keywords, no control characters. Same approach
// as the housekeeping workflow's sanitizeText; kept here so the two workflows do not depend on each other.
export function sanitizeQuote(text, max = 500) {
  return String(text ?? '')
    .replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, '')
    .replace(/@/g, '@​')
    .replace(/</g, '&lt;')
    .replace(/\b(close[sd]?|fix(?:es|ed)?|resolve[sd]?)\s+(#\d+)/gi, '$1 `$2`')
    .slice(0, max)
    .trim();
}

// The releases that collect found in this run, read from its artifact. Missing or unreadable means an empty window,
// so no match can be acted on.
export function collectedWindow(collectedPath) {
  try {
    if (!collectedPath || !existsSync(collectedPath)) return [];
    const data = JSON.parse(readFileSync(collectedPath, 'utf8'));
    return (data.releases ?? []).map((r) => ({ repo: String(r.repo), tag: String(r.tag) }));
  } catch {
    return [];
  }
}

// What is checked before an agent-reported match is acted on, all mechanically: the issue gates; the release link is a
// release page of a watched repository AND one of the releases collected in this run (the window); the quote is whole
// lines of that release's notes and not trivially short; the agent says `certain`; the issue has exactly one Watch-for
// line and no unresolved upstream item. Whether the quote really shows the capability is the agent's judgment and is not
// checked. Anything that fails a check is a "please check" entry. An item that never reaches the checks (an issue number that
// is not a positive whole number, a second match for an issue already handled, an issue that fails the gates) is listed in
// `skipped` with the script's reason, so no match disappears unseen (#485).
export function applyWatch({ api, repo, owner, runUrl, items, window = [], closures = MAX_CLOSURES_PER_RUN, dryRun = true }) {
  const budget = { closures };
  const result = { dryRun, resolved: [], ...(dryRun && { wouldResolve: [] }), check: [], held: [], failed: [], skipped: [] };
  const handled = new Set();
  for (const item of items) {
    const number = Number(item.issue_number);
    // A skipped entry holds the script's own reason and an issue number, never agent text: the number is null when the
    // agent's value was not a positive whole number, so that value is not repeated.
    if (!Number.isInteger(number) || number < 1) {
      result.skipped.push({ issue: null, reason: REASON.invalidIssueNumber });
      continue;
    }
    if (handled.has(number)) {
      result.skipped.push({ issue: number, reason: REASON.duplicateMatch });
      continue;
    }
    handled.add(number);
    try {
      const issue = api(`repos/${repo}/issues/${number}`);
      if (!isEligible(issue, owner)) {
        result.skipped.push({ issue: number, reason: REASON.notEligible });
        continue;
      }
      const release = parseReleaseUrl(item.release_url);
      const quote = String(item.quote ?? '').trim();
      const why = String(item.explanation ?? '').trim().slice(0, 500);
      const checkEntry = (reason) => ({ issue: number, release_url: release ? item.release_url : null, reason, agent_explanation: why });
      if (!release) {
        result.check.push(checkEntry(REASON.noReleaseLink));
        continue;
      }
      if (!window.some((w) => w.repo === release.repo && w.tag === release.tag)) {
        result.check.push(checkEntry(REASON.releaseNotCollected));
        continue;
      }
      let notes;
      try {
        notes = api(`repos/${release.repo}/releases/tags/${encodeURIComponent(release.tag)}`);
      } catch {
        result.check.push(checkEntry(REASON.releaseUnreadable));
        continue;
      }
      const { upstream, watch } = parseBlockers(issue.body, repo);
      const certain =
        item.certainty === 'certain' &&
        isWholeLineQuote(quote, notes?.body) &&
        watch.length === 1 &&
        upstreamStates(api, upstream).every((u) => u.status === 'resolved');
      if (!certain) {
        result.check.push(checkEntry(REASON.possibleMatch));
        continue;
      }
      const evidence = [`Watched capability: ${sanitizeQuote(watch[0])}`, `Release: ${item.release_url}`, 'Quoted from the release notes:', ...splitLines(quote).map((l) => `> ${sanitizeQuote(l)}`)];
      const r = resolveIssue(api, repo, issue, owner, evidence, runUrl, budget, dryRun);
      if (r.done && dryRun) result.wouldResolve.push({ issue: number, release_url: item.release_url, would: r.would });
      else if (r.done) result.resolved.push({ issue: number, closed: r.closed, release_url: item.release_url });
      else if (r.held) result.held.push({ issue: number, reason: r.reason });
      else result.check.push(checkEntry(r.reason));
    } catch (err) {
      result.failed.push({ issue: number, error: message(err) });
    }
  }
  return result;
}

// A dry run changed nothing, so the next run must still look at the releases it covered. The apply-upstream job uploads an
// artifact with this name only when this script itself decided the run is dry (output `dry_run`), so resolveDryRun is the
// only place that decides. GitHub expressions compare strings case-insensitively and would disagree with it on "False".
// An expired artifact leaves the list (measured 2026-12-07), so an expired dry run is no longer recognised.
export const DRY_RUN_ARTIFACT = 'external-blockers-dry-run';
const RUNS_LOOKED_AT = 30;

// The name filter narrows the list on the server, but the name is checked here too, so a listing that ignores the filter
// (or returns other artifacts of the run) never makes a live run look dry.
function isDryRun(api, repo, run) {
  const found = api(`repos/${repo}/actions/runs/${run.id}/artifacts?name=${encodeURIComponent(DRY_RUN_ARTIFACT)}&per_page=100`);
  return (found?.artifacts ?? []).some((a) => a.name === DRY_RUN_ARTIFACT);
}

// Date of the newest of the last 30 successful runs of this workflow that is not a dry run. A run that cannot be classified
// counts as a dry run. When none of the listed runs is live, the date of the oldest listed run: the window then covers
// everything since that run. Once an expired dry-run marker drops out of the listing, a dry run older than 90 days counts as
// live, so releases can be missed after about 90 days without a live run (roughly 13 weekly runs), well under 30.
// The fixed 14 day look-back applies only when no run is listed or the list cannot be read.
export function sinceDate(api, repo, workflowFile, now = new Date()) {
  try {
    const runs = (api(`repos/${repo}/actions/workflows/${encodeURIComponent(workflowFile)}/runs?status=success&per_page=${RUNS_LOOKED_AT}`)?.workflow_runs ?? []).filter((r) => r.created_at);
    for (const run of runs) {
      let dry = true;
      try {
        dry = isDryRun(api, repo, run);
      } catch {
        // unreadable: treated as dry
      }
      if (!dry) return run.created_at;
    }
    if (runs.length > 0) return runs.at(-1).created_at;
  } catch {
    // fall through to the look-back
  }
  return new Date(now.getTime() - DEFAULT_LOOKBACK_DAYS * 86400000).toISOString();
}

// Closures the upstream job used, read from its result file. A missing or unreadable file means the budget is unknown, so
// nothing may be closed.
export function closuresLeft(upstreamResultPath) {
  try {
    if (!upstreamResultPath || !existsSync(upstreamResultPath)) return 0;
    const used = Number(JSON.parse(readFileSync(upstreamResultPath, 'utf8')).closuresUsed);
    return Number.isInteger(used) && used >= 0 ? Math.max(0, MAX_CLOSURES_PER_RUN - used) : 0;
  } catch {
    return 0;
  }
}

function writeJson(path, data) {
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(path, `${JSON.stringify(data, null, 2)}\n`);
}

function setOutput(env, name, value) {
  if (env.GITHUB_OUTPUT) appendFileSync(env.GITHUB_OUTPUT, `${name}=${value}\n`);
}

// applyUpstream records a waiting issue without a reason when an upstream item is still open or a Watch-for line applies.
const WAITING_REASON = 'an upstream item is still open, or the issue has a Watch-for line';

// Step summary: what the run did, or in a dry run what it would do. Numbers and the words "would ..." only.
export function writeSummary(env, heading, dryRun, result) {
  if (!env.GITHUB_STEP_SUMMARY) return;
  const lines = [`## ${heading}${dryRun ? ' (dry run: nothing was written)' : ''}`];
  for (const r of result.wouldResolve ?? []) lines.push(`- #${r.issue}: would ${r.would.join(', ')}`);
  for (const r of result.resolved) lines.push(`- #${r.issue}: resolved${r.closed ? ' and closed' : ''}`);
  if (result.resolved.length + (result.wouldResolve?.length ?? 0) === 0) lines.push('- nothing to resolve');
  // The entries that need a human look: issue number and the script's own reason, never text the agent wrote.
  const reason = (r) => (r.reason ? ` (${sanitizeQuote(r.reason, 200)})` : '');
  for (const r of result.check ?? []) lines.push(`- #${r.issue}: please check${reason(r)}`);
  for (const r of result.waiting ?? []) lines.push(`- #${r.issue}: waiting (${sanitizeQuote(r.reason ?? WAITING_REASON, 200)})`);
  for (const r of result.held ?? []) lines.push(`- #${r.issue}: held${reason(r)}`);
  for (const r of result.failed ?? []) lines.push(`- #${r.issue}: failed (${sanitizeQuote(r.error, 200)})`);
  for (const r of result.skipped ?? []) lines.push(`- ${r.issue === null ? '' : `#${r.issue}: `}skipped${reason(r)}`);
  if (result.rejected > 0) lines.push(`- ${result.rejected} reported item(s) were rejected by the safe-output validation before this job; see agent_output.json in the agent artifact`);
  appendFileSync(env.GITHUB_STEP_SUMMARY, `${lines.join('\n')}\n`);
}

// The safe-output layer drops an item that fails its validation (for example one over the `max` of the job) before this
// script sees it, and records one entry in `errors` of the agent output. Only the number is kept: the text can quote what
// the agent wrote.
export function rejectedCount(agentOutput) {
  return Array.isArray(agentOutput?.errors) ? agentOutput.errors.length : 0;
}

// The stricter count of the report-rejected mode (#485). It runs in every week the agent ran and the detection verdict was
// clean, also when ingestion produced nothing, so only an `errors` array counts as a count: a missing file, invalid JSON, a
// missing `errors` key (the placeholder written when ingestion failed) or a non-array gives null, never 0. rejectedCount
// stays as it is: apply-watch runs only when an accepted watch_match exists, so ingestion ran.
export function rejectedReport(agentOutputPath) {
  try {
    const errors = JSON.parse(readFileSync(agentOutputPath, 'utf8'))?.errors;
    return Array.isArray(errors) ? { rejected: errors.length, readable: true } : { rejected: null, readable: false };
  } catch {
    return { rejected: null, readable: false };
  }
}

// Read-only job `watch_rejected`: shows, in the step summary and as one warning, how many reported items the safe-output
// validation rejected, also when none passed and the watch-match job did not run. Exits 0 for every count (the run stays
// green, #467). Only the number is used: the error texts can quote what the agent wrote and never leave agent_output.json.
function reportRejected(env, out) {
  const report = rejectedReport(env.GH_AW_AGENT_OUTPUT);
  writeJson(out, report);
  const heading = '## External blockers: items rejected by the safe-output validation';
  if (!report.readable) {
    const text = 'the agent output could not be read, so the number of rejected items is unknown';
    console.log(`::warning title=External blockers::${text}`);
    if (env.GITHUB_STEP_SUMMARY) appendFileSync(env.GITHUB_STEP_SUMMARY, `${heading}\n- ${text}\n`);
    return 0;
  }
  const text = `${report.rejected} reported item(s) were rejected by the safe-output validation; see agent_output.json in the agent artifact`;
  if (report.rejected > 0) console.log(`::warning title=External blockers::${text}`);
  if (env.GITHUB_STEP_SUMMARY) appendFileSync(env.GITHUB_STEP_SUMMARY, `${heading}\n- ${text}\n`);
  return 0;
}

// Returns the process exit code. `env` and `api` are injectable so a test drives every mode without the network.
export function main(mode, env = process.env, api = ghApi) {
  const repo = env.GITHUB_REPOSITORY;
  const owner = env.GITHUB_REPOSITORY_OWNER;
  if (!repo || !owner) throw new Error('GITHUB_REPOSITORY and GITHUB_REPOSITORY_OWNER are required');
  const runUrl = env.GITHUB_SERVER_URL && env.GITHUB_RUN_ID ? `${env.GITHUB_SERVER_URL}/${repo}/actions/runs/${env.GITHUB_RUN_ID}` : '';
  const out = env.BLOCKERS_OUT;
  if (!out) throw new Error('BLOCKERS_OUT is required');
  if (mode === 'collect') {
    const data = collect({ api, repo, owner, since: sinceDate(api, repo, env.BLOCKERS_WORKFLOW_FILE ?? `${WORKFLOW_ID}.lock.yml`) });
    writeJson(out, data);
    setOutput(env, 'matchable', isMatchable(data) ? 'true' : 'false');
    return 0;
  }
  if (mode === 'report-rejected') return reportRejected(env, out);
  const dryRun = resolveDryRun({ eventName: env.EVENT_NAME, inputDryRun: env.INPUT_DRY_RUN, varDryRun: env.VAR_DRY_RUN });
  if (mode === 'apply-upstream') {
    const result = applyUpstream({ api, repo, owner, runUrl, dryRun });
    writeJson(out, result);
    writeSummary(env, 'External blockers: linked upstream items', dryRun, result);
    setOutput(env, 'failed', result.failed.length > 0 ? 'true' : 'false');
    setOutput(env, 'dry_run', String(dryRun));
    return 0;
  }
  if (mode === 'apply-watch') {
    const raw = JSON.parse(readFileSync(env.GH_AW_AGENT_OUTPUT, 'utf8'));
    const items = (raw.items ?? []).filter((i) => i.type === 'watch_match');
    // Threat detection runs in warn mode, so this job starts even when detection flagged or failed. Only the exact
    // verdict `success` is clean; anything else (warning, failure, skipped, empty, unset) writes nothing.
    const verdict = String(env.GH_AW_DETECTION_CONCLUSION ?? '').trim();
    if (verdict !== 'success') {
      const refused = { dryRun, resolved: [], check: items.map((i) => ({ issue: Number(i.issue_number) || null, reason: `${DETECTION_REASON_PREFIX} "${verdict}", not "success": nothing was written` })), held: [], failed: [], skipped: [], rejected: rejectedCount(raw) };
      writeJson(out, refused);
      writeSummary(env, 'External blockers: Watch-for matches', dryRun, refused);
      return 1;
    }
    const result = applyWatch({ api, repo, owner, runUrl, items, window: collectedWindow(env.BLOCKERS_COLLECTED), closures: closuresLeft(env.BLOCKERS_UPSTREAM_RESULT), dryRun });
    result.rejected = rejectedCount(raw);
    writeJson(out, result);
    writeSummary(env, 'External blockers: Watch-for matches', dryRun, result);
    return result.failed.length > 0 ? 1 : 0;
  }
  throw new Error(`unknown mode: ${mode}`);
}

if (process.argv[1]?.endsWith('external-blockers.mjs')) {
  try {
    process.exitCode = main(process.argv[2]);
  } catch (err) {
    console.error(`external-blockers: ${err.message}`);
    process.exitCode = 1;
  }
}
