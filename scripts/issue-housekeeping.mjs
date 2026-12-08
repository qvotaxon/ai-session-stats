// Deterministic half of the weekly issue housekeeping workflow (ADR-0018, issue #243).
//
// The workflow `.github/workflows/issue-housekeeping.md` runs two commands from this file:
//
//   collect  Before the agent. Lists the owner's open issues, open and merged pull requests and branches, builds
//            the report (claims, contradictory labels, inactivity, stale drafts and branches), and builds the
//            candidate list that the agent may judge. The agent sees nothing else. Writes report.json,
//            candidates.json and the step summary.
//   apply    After the agent. Re-collects from scratch, re-checks every closure the agent asked for against the
//            gates below, and closes at most one issue per class. In dry-run mode it closes nothing and writes
//            nothing but the actions file.
//
// Gates (ADR-0018, "Enforcement"): the issue is open and authored by the repository owner; a duplicate names a
// canonical issue that is older, is an issue (not a pull request) and is authored by the owner; a done issue has
// a merged pull request by the owner that references it and at least one acceptance criterion, and the agent
// has an evidence line for every criterion that is not ticked, each citing a merged pull request that this
// script collected (the citation proves the pull request exists, not that it meets the criterion); at most one closure per class per run.
// The agent's text is evidence only: the state reason, the comment skeleton, the marker line and the links come
// from this file.
//
// Everything the agent output and the issue data contain is untrusted text. Nothing here is passed to a shell:
// `gh` is started with an argument array.

import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const MARKER = 'Filed by issue-management workflow';
export const CLOSE_TYPE = 'housekeeping_close_issue';

const HOUR = 3600e3;
const DAY = 24 * HOUR;
const WEEK = 7 * DAY;
const CLAIM_LABEL = 'status:in-progress';
const DEFAULT_WEEKS = 8;
// A pull request body in the candidate list. The template body is about 3,000 characters and a long plan can
// double that, so 12,000 keeps nearly every body whole; a cut is always marked (see cutBody).
export const PR_BODY_LIMIT = 12_000;
const MAX_CANDIDATES = 15;
const MAX_ISSUES_FOR_DUPLICATES = 150;
// The candidate list reaches the agent job as ONE step environment variable (GH_AW_DEFERRED_<hash>: ${{
// needs.prepare.outputs.candidates }} in the compiled lock file). Linux refuses to start a process when a single
// environment string is over MAX_ARG_STRLEN, 131,072 bytes (32 pages), name and "=" included, and the step then
// fails before the agent runs. So the budget is measured in UTF-8 bytes of the JSON, not in characters.
// Arithmetic: 131,072 - 32 (the name GH_AW_DEFERRED_ plus 16 hex digits, "=", the NUL) = 131,040 bytes of value;
// 120,000 leaves 11,040 bytes (8%) for anything gh-aw adds to the value and for a different compiler version.
export const MAX_CANDIDATE_BYTES = 120_000;
// Diff evidence per merged pull request, collected by the prepare step so the agent needs no pull request tools
// (ADR-0018: its GitHub toolset is `issues`). At most PATCH_LIMIT characters of patch and MAX_FILES file names per
// pull request, and everything together at most MAX_CANDIDATE_BYTES. When that is too much, things give way in
// this order: the patches (they take only what is left), then the pull request bodies (BODY_STEPS), then the file
// lists (FILE_STEPS), then the last candidates (named in `omittedDone`). Only when the duplicate list alone is too
// large does the guard trip (see guardNote).
export const PATCH_LIMIT = 8000;
export const MAX_FILES = 50;
const BODY_STEPS = [PR_BODY_LIMIT, 6000, 3000, 1500, 800];
const FILE_STEPS = [MAX_FILES, 10];
const MAX_FILE_NAME = 200;
const SIZE_MARGIN = 500;

const byteSize = (value) => Buffer.byteLength(JSON.stringify(value));
const cutText = (text, limit) => {
  if (text.length <= limit) return { text, truncated: false };
  let head = text.slice(0, limit);
  if (/[\ud800-\udbff]$/.test(head)) head = head.slice(0, -1);
  return { text: `${head}\n[truncated, ${text.length - head.length} characters omitted]`, truncated: true };
};

// Cuts an already cut pull request body down to `limit` characters (never above PR_BODY_LIMIT, where the first
// cut was made). bodyChars is the length of the original body.
function recutBody(pr, limit) {
  const head = pr.bodyTruncated ? pr.body.slice(0, pr.body.indexOf('\n[truncated, ')) : pr.body;
  if (head.length <= limit) return { body: pr.body, bodyTruncated: pr.bodyTruncated };
  let kept = head.slice(0, limit);
  if (/[\ud800-\udbff]$/.test(kept)) kept = kept.slice(0, -1);
  return { body: `${kept}\n[truncated, ${pr.bodyChars - kept.length} characters omitted]`, bodyTruncated: true };
}

// diffs maps a pull request number to its changed files [{ filename, patch? }], or to null when they could not
// be read. Returns a copy of the candidates whose merged pull requests carry files, patch, filesOmitted,
// patchTruncated and diffAvailable, whose JSON is at most maxBytes where that is possible, and whose
// `omittedDone` lists the done issues that did not fit.
export function attachDiffs(candidates, diffs, maxBytes = MAX_CANDIDATE_BYTES) {
  const build = (count, fileLimit, bodyLimit) => ({
    ...candidates,
    done: candidates.done.slice(0, count).map((candidate) => ({
      ...candidate,
      mergedPrs: candidate.mergedPrs.map((pr) => {
        const files = diffs[pr.number];
        const base = { ...pr, ...recutBody(pr, bodyLimit) };
        if (!Array.isArray(files)) return { ...base, files: [], filesOmitted: 0, patch: '', patchTruncated: false, diffAvailable: false };
        return {
          ...base,
          files: files.slice(0, fileLimit).map((file) => String(file.filename).slice(0, MAX_FILE_NAME)),
          filesOmitted: Math.max(0, files.length - fileLimit),
          patch: '',
          patchTruncated: false,
          diffAvailable: true,
        };
      }),
    })),
    omittedDone: candidates.done.slice(count).map((candidate) => candidate.number),
  });

  let result = null;
  for (let count = candidates.done.length; count >= 0 && !result; count -= 1) {
    for (const fileLimit of FILE_STEPS) {
      for (const bodyLimit of BODY_STEPS) {
        const attempt = build(count, fileLimit, bodyLimit);
        if (byteSize(attempt) + SIZE_MARGIN <= maxBytes) {
          result = attempt;
          break;
        }
      }
      if (result) break;
    }
  }
  // Nothing fits, not even the duplicate list without any candidate: the guard note reports it.
  result ??= build(0, FILE_STEPS.at(-1), BODY_STEPS.at(-1));

  // The patches take what is left. The patch sits in JSON, where quotes, newlines and multi-byte characters cost
  // more than one byte: shrink until it fits.
  const cost = (text) => Buffer.byteLength(JSON.stringify(text)) - 2;
  let remaining = Math.max(0, maxBytes - byteSize(result) - SIZE_MARGIN);
  for (const candidate of result.done) {
    for (const pr of candidate.mergedPrs.filter((entry) => entry.diffAvailable)) {
      const raw = diffs[pr.number].map((file) => `### ${file.filename}\n${file.patch ?? '[no patch: binary or too large]'}`).join('\n');
      let limit = Math.min(PATCH_LIMIT, raw.length);
      let cut = cutText(raw, limit);
      while (cost(cut.text) > remaining && limit > 0) {
        limit = Math.floor(limit * 0.8);
        cut = cutText(raw, limit);
      }
      pr.patch = cut.text;
      pr.patchTruncated = cut.truncated;
      remaining -= cost(cut.text);
    }
  }
  return result;
}

// The reason line for the step summary when the agent is not run because the candidate list is over the budget.
export function guardNote(judge, size) {
  if (!judge || size <= MAX_CANDIDATE_BYTES) return '';
  return `The agent was not run: the candidate list is ${size} bytes, over the ${MAX_CANDIDATE_BYTES} byte budget (the list reaches the agent job as one environment variable, which Linux limits to 131,072 bytes), so nothing was judged this week. Patches, bodies, file lists and candidates were already cut as far as they go; the duplicate list alone does not fit. Shorten the issue bodies or reduce the number of open issues.`;
}

export function labelNames(issue) {
  return (issue.labels ?? []).map((label) => (typeof label === 'string' ? label : label.name));
}

// Manual runs choose through the `dry-run` input (default true); scheduled runs are dry until the repository
// variable ISSUE_HOUSEKEEPING_DRY_RUN is the exact string "false". Anything else is dry.
export function resolveDryRun({ eventName, inputDryRun, varDryRun }) {
  if (eventName === 'workflow_dispatch') return inputDryRun !== 'false';
  return varDryRun !== 'false';
}

export function parseWeeks(value, fallback = DEFAULT_WEEKS) {
  const weeks = Number(value);
  return Number.isInteger(weeks) && weeks >= 1 && weeks <= 104 ? weeks : fallback;
}

// The checkbox lines under an "Acceptance criteria" heading (Markdown heading or bold line).
export function acceptanceCriteria(body) {
  const lines = (body ?? '').split(/\r?\n/);
  const start = lines.findIndex((line) => /^\s*(?:#{1,6}\s*|\*\*)acceptance criteria\b/i.test(line));
  if (start < 0) return [];
  const criteria = [];
  for (const line of lines.slice(start + 1)) {
    if (/^\s*(?:#{1,6}\s|\*\*[^*]+\*\*\s*:?\s*$)/.test(line)) break;
    const match = /^\s*[-*]\s+\[([ xX])\]\s+(.*)$/.exec(line);
    if (match) criteria.push({ ticked: match[1] !== ' ', text: match[2].trim() });
  }
  return criteria;
}

// Issue numbers named in a "Depends on" line or under a "Depends on" heading (CONTRIBUTING.md).
export function dependsOn(body) {
  const found = new Set();
  let inSection = false;
  for (const line of (body ?? '').split(/\r?\n/)) {
    if (/^#{1,6}\s/.test(line)) inSection = /depends on/i.test(line);
    else if (inSection || /depends on/i.test(line)) {
      for (const match of line.matchAll(/#(\d+)/g)) found.add(Number(match[1]));
    }
  }
  return [...found];
}

export function isOwnerPr(pr, owner) {
  return pr.author?.login === owner && pr.isCrossRepository === false;
}

// A pull request is an issue's own when its first body line starts with a closing or "Refs" keyword for it,
// or when it comes from the branch `<type>/<n>-...` (CONTRIBUTING.md, pick-up step 3). A mere mention is not.
export function prReferencesIssue(pr, number) {
  const first = (pr.body ?? '').split(/\r?\n/).find((line) => line.trim() !== '') ?? '';
  const keyword = new RegExp(`^\\s*(?:refs?|fix(?:es|ed)?|close[sd]?|resolve[sd]?)\\s+#${number}\\b`, 'i');
  const branch = new RegExp(`^[a-z]+/${number}-`);
  return keyword.test(first) || branch.test(pr.headRefName ?? '');
}

export function contradictions(issue, openNumbers) {
  const labels = new Set(labelNames(issue));
  const reasons = [];
  if (labels.has('agent-ready') && labels.has('needs-human-decision')) {
    reasons.push('agent-ready together with needs-human-decision');
  }
  if (labels.has(CLAIM_LABEL) && labels.has('status:blocked')) {
    reasons.push('status:in-progress together with status:blocked');
  }
  if (labels.has('status:blocked') && !labels.has('blocked:external')) {
    if (!dependsOn(issue.body).some((number) => openNumbers.has(number))) {
      reasons.push('status:blocked, but no open issue is named under Depends on');
    }
  }
  return reasons;
}

const age = (iso, now) => now - Date.parse(iso);

// Cuts a body at PR_BODY_LIMIT and says so inside the text the agent reads, so a cut is never silent.
export function cutBody(body, limit = PR_BODY_LIMIT) {
  const text = body ?? '';
  if (text.length <= limit) return { body: text, bodyTruncated: false, bodyChars: text.length };
  return { body: `${text.slice(0, limit)}\n[truncated, ${text.length - limit} characters omitted]`, bodyTruncated: true, bodyChars: text.length };
}

// ctx: { owner, now, issues (open, owner), closedIssues, prs (all states), claimTimes, reopened (issue numbers
// with any reopened event), branches, defaultBranch }
export function analyse(ctx, weeks = DEFAULT_WEEKS) {
  const { owner, now } = ctx;
  const issues = ctx.issues.filter((issue) => issue.author?.login === owner);
  const openNumbers = new Set(issues.map((issue) => issue.number));
  const ours = ctx.prs.filter((pr) => isOwnerPr(pr, owner));
  const brief = (issue) => ({ number: issue.number, title: issue.title });

  const staleClaims = [];
  const claimTimeUnknown = [];
  for (const issue of issues.filter((i) => labelNames(i).includes(CLAIM_LABEL))) {
    const claimedAt = ctx.claimTimes[issue.number];
    if (!claimedAt) {
      claimTimeUnknown.push(issue.number);
      continue;
    }
    const hasPr = ours.some(
      (pr) => (pr.state === 'OPEN' || pr.state === 'MERGED') && prReferencesIssue(pr, issue.number),
    );
    if (age(claimedAt, now) > DAY && !hasPr) {
      staleClaims.push({ ...brief(issue), claimedAt, hours: Math.floor(age(claimedAt, now) / HOUR) });
    }
  }

  const contradictoryLabels = issues
    .map((issue) => ({ ...brief(issue), reasons: contradictions(issue, openNumbers) }))
    .filter((entry) => entry.reasons.length > 0);

  const inactiveIssues = issues
    .filter((issue) => age(issue.updatedAt, now) > weeks * WEEK)
    .map((issue) => ({ ...brief(issue), updatedAt: issue.updatedAt, weeks: Math.floor(age(issue.updatedAt, now) / WEEK) }));

  const openPrs = ours.filter((pr) => pr.state === 'OPEN');
  const staleDraftPrs = openPrs
    .filter((pr) => pr.isDraft && age(pr.updatedAt, now) > weeks * WEEK)
    .map((pr) => ({ number: pr.number, title: pr.title, updatedAt: pr.updatedAt }));
  const prBranches = new Set(openPrs.map((pr) => pr.headRefName));
  const staleBranches = ctx.branches
    .filter((branch) => branch.name !== ctx.defaultBranch && !prBranches.has(branch.name))
    .filter((branch) => age(branch.committedDate, now) > weeks * WEEK)
    .map((branch) => ({ name: branch.name, lastCommit: branch.committedDate }));

  // Only these may be closed, in either class: not an epic, not waiting for the owner, and never reopened
  // (a reopening is the owner's remedy for a wrong closure, ADR-0018).
  const reopened = new Set(ctx.reopened ?? []);
  const closable = issues.filter((issue) => {
    const labels = labelNames(issue);
    return !labels.includes('type:epic') && !labels.includes('needs-human-decision') && !reopened.has(issue.number);
  });

  const doneCandidates = [];
  for (const issue of closable) {
    const criteria = acceptanceCriteria(issue.body);
    const merged = ours.filter((pr) => pr.state === 'MERGED' && prReferencesIssue(pr, issue.number));
    if (criteria.length === 0 || merged.length === 0) continue;
    doneCandidates.push({
      number: issue.number,
      title: issue.title,
      unticked: criteria.filter((c) => !c.ticked).map((c) => c.text),
      mergedPrs: merged.map((pr) => ({ number: pr.number, title: pr.title, ...cutBody(pr.body) })),
    });
  }

  const duplicatePool = [
    ...closable.map((issue) => ({ number: issue.number, title: issue.title, state: 'open', body: (issue.body ?? '').slice(0, 400) })),
    ...ctx.closedIssues
      .filter((issue) => issue.author?.login === owner)
      .map((issue) => ({ number: issue.number, title: issue.title, state: 'closed', body: '' })),
  ].slice(0, MAX_ISSUES_FOR_DUPLICATES);

  const candidates = {
    done: doneCandidates.slice(0, MAX_CANDIDATES),
    issuesForDuplicates: duplicatePool,
  };
  const report = {
    generatedAt: new Date(now).toISOString(),
    weeks,
    staleClaims,
    claimTimeUnknown,
    contradictoryLabels,
    inactiveIssues,
    staleDraftPrs,
    staleBranches,
    doneCandidateNumbers: doneCandidates.map((c) => c.number),
  };
  return { report, candidates, openIssues: closable, doneCandidates };
}

export function sanitizeText(text, max = 2000) {
  return String(text ?? '')
    .replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, '')
    .replace(/@/g, '@​')
    .replace(/</g, '&lt;')
    .replace(/\b(close[sd]?|fix(?:es|ed)?|resolve[sd]?)\s+(#\d+)/gi, '$1 `$2`')
    .slice(0, max)
    .trim();
}

const asNumber = (value) => (/^#?\d+$/.test(String(value ?? '').trim()) ? Number(String(value).trim().replace('#', '')) : null);

// Checks one closure request from the agent. `canonical` is what the API said about the named original
// ({ number, authorLogin, isPullRequest } or null when it does not exist). Returns { ok, reason } or
// { ok, kind, issue, args, comment }, where args are the arguments for `gh issue close`.
export function validateClosure(item, analysis, owner, canonical, runUrl = '') {
  const number = asNumber(item.issue);
  if (number === null) return { ok: false, reason: 'issue is not a number' };
  const issue = analysis.openIssues.find((candidate) => candidate.number === number);
  if (!issue) return { ok: false, reason: `#${number} is not an open issue authored by the owner` };
  const evidence = sanitizeText(item.evidence);
  if (evidence === '') return { ok: false, reason: `#${number}: no evidence` };
  const tail = runUrl ? `\n\n[Workflow run](${runUrl})` : '';

  if (item.class === 'duplicate') {
    const original = asNumber(item.canonical);
    if (original === null || original >= number) return { ok: false, reason: `#${number}: the original must be an older issue` };
    if (!canonical || canonical.number !== original || canonical.isPullRequest || canonical.authorLogin !== owner) {
      return { ok: false, reason: `#${number}: #${original} is not an issue authored by the owner` };
    }
    return {
      ok: true,
      kind: 'duplicate',
      issue: number,
      args: ['--reason', 'duplicate', '--duplicate-of', String(original)],
      comment: `${MARKER}\n\nClosing as a duplicate of #${original}.\n\nEvidence: ${evidence}${tail}`,
    };
  }

  if (item.class === 'completed') {
    const candidate = analysis.doneCandidates.find((entry) => entry.number === number);
    if (!candidate) return { ok: false, reason: `#${number}: no merged pull request by the owner references it, or it has no acceptance criteria` };
    const lines = String(item.criteria ?? '').split(/\r?\n/).map((line) => line.trim()).filter(Boolean);
    if (lines.length !== candidate.unticked.length) {
      return { ok: false, reason: `#${number}: ${candidate.unticked.length} unticked criteria need one evidence line each, got ${lines.length}` };
    }
    // Evidence layer: every criterion line must cite a merged pull request that this script collected itself.
    // This proves the cited pull request exists and references the issue, not that it meets the criterion.
    const known = new Set(candidate.mergedPrs.map((pr) => pr.number));
    for (const line of lines) {
      // The reference is the first thing on the line; a number further in is a mention, not a citation.
      const match = /^\s*#(\d+)\b/.exec(line);
      if (!match) return { ok: false, reason: `#${number}: a criterion line does not start with the number of a merged pull request` };
      if (!known.has(Number(match[1]))) {
        return { ok: false, reason: `#${number}: #${match[1]} is not a merged pull request that references the issue` };
      }
    }
    const prs = candidate.mergedPrs.map((pr) => `#${pr.number}`).join(', ');
    const criteria = lines.map((line) => `- ${sanitizeText(line, 500)}`).join('\n');
    return {
      ok: true,
      kind: 'completed',
      issue: number,
      args: ['--reason', 'completed'],
      comment:
        `${MARKER}\n\nClosing as completed: ${prs} merged and references this issue.\n\n` +
        `Evidence: ${evidence}${criteria ? `\n\nCriteria not ticked in the body:\n${criteria}` : ''}${tail}`,
    };
  }
  return { ok: false, reason: `#${number}: unknown class` };
}

// ---- GitHub access (only used by the commands below) ----

function gh(args) {
  return execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'inherit'] });
}
const ghJson = (args) => JSON.parse(gh(args));

function listBranches(repository) {
  const [owner, name] = repository.split('/');
  const query =
    'query($owner:String!,$name:String!,$cursor:String){repository(owner:$owner,name:$name){defaultBranchRef{name} ' +
    'refs(refPrefix:"refs/heads/",first:100,after:$cursor){pageInfo{hasNextPage endCursor} nodes{name target{... on Commit{committedDate}}}}}}';
  const branches = [];
  let defaultBranch = 'main';
  let cursor = '';
  for (;;) {
    const args = ['api', 'graphql', '-f', `query=${query}`, '-f', `owner=${owner}`, '-f', `name=${name}`];
    if (cursor) args.push('-f', `cursor=${cursor}`);
    const data = ghJson(args).data.repository;
    defaultBranch = data.defaultBranchRef?.name ?? defaultBranch;
    for (const node of data.refs.nodes) branches.push({ name: node.name, committedDate: node.target?.committedDate ?? new Date(0).toISOString() });
    if (!data.refs.pageInfo.hasNextPage) return { branches, defaultBranch };
    cursor = data.refs.pageInfo.endCursor;
  }
}

// jq filter for an issue's events: one line "<event> <created_at>" per reopening and per claim label. It must be
// a raw string: in a plain template literal "\(" loses its backslash and jq prints the text "(.event)" instead.
export const EVENTS_JQ = String.raw`.[] | select(.event=="reopened" or (.event=="labeled" and .label.name=="${CLAIM_LABEL}")) | "\(.event) \(.created_at)"`;

export const eventsPath = (repository, number) => `repos/${repository}/issues/${number}/events?per_page=100`;

// Reads the lines that EVENTS_JQ prints: whether the issue was ever reopened, and when it was last claimed.
export function parseEventLines(output) {
  const lines = String(output).split('\n').map((line) => line.trim()).filter(Boolean);
  const claims = lines.filter((line) => line.startsWith('labeled ')).map((line) => line.slice('labeled '.length)).sort();
  return { reopened: lines.some((line) => line.startsWith('reopened ')), claimedAt: claims.at(-1) ?? null };
}

function collectContext(repository, owner, now) {
  const issues = ghJson(['issue', 'list', '--repo', repository, '--state', 'open', '--author', owner, '--limit', '500', '--json', 'number,title,body,labels,updatedAt,author']);
  const closedIssues = ghJson(['issue', 'list', '--repo', repository, '--state', 'closed', '--author', owner, '--limit', '100', '--json', 'number,title,author']);
  const prs = ghJson(['pr', 'list', '--repo', repository, '--state', 'all', '--limit', '300', '--json', 'number,title,body,state,isDraft,headRefName,updatedAt,author,isCrossRepository']);
  const claimTimes = {};
  const reopened = [];
  for (const issue of issues) {
    // A failed call throws and stops the run: no data means no report and no closure.
    const events = parseEventLines(gh(['api', '--paginate', eventsPath(repository, issue.number), '--jq', EVENTS_JQ]));
    if (events.reopened) reopened.push(issue.number);
    if (events.claimedAt && labelNames(issue).includes(CLAIM_LABEL)) claimTimes[issue.number] = events.claimedAt;
  }
  return { owner, now, issues, closedIssues, prs, claimTimes, reopened, ...listBranches(repository) };
}

function requireEnv(name) {
  const value = process.env[name];
  if (!value) throw new Error(`${name} is not set`);
  return value;
}

function summaryMarkdown(report, dryRun) {
  const list = (title, rows, line) => `### ${title} (${rows.length})\n${rows.length ? rows.map((row) => `- ${line(row)}`).join('\n') : '- none'}\n`;
  return [
    `## Issue housekeeping report${dryRun ? ' (dry run)' : ''}\n`,
    list('Claims older than 24 hours without a pull request', report.staleClaims, (r) => `#${r.number} ${r.title} (${r.hours} h)`),
    list('Contradictory labels', report.contradictoryLabels, (r) => `#${r.number} ${r.title}: ${r.reasons.join('; ')}`),
    list(`Issues without activity for ${report.weeks} weeks`, report.inactiveIssues, (r) => `#${r.number} ${r.title} (${r.weeks} weeks)`),
    list('Stale draft pull requests', report.staleDraftPrs, (r) => `#${r.number} ${r.title}`),
    list('Stale branches', report.staleBranches, (r) => `${r.name} (last commit ${r.lastCommit})`),
  ].join('\n');
}

function setOutput(name, value) {
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${name}=${value}\n`);
}

function dryRunFromEnv() {
  return resolveDryRun({
    eventName: process.env.EVENT_NAME,
    inputDryRun: process.env.INPUT_DRY_RUN,
    varDryRun: process.env.VAR_DRY_RUN,
  });
}

function collect(outDir) {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  const dryRun = dryRunFromEnv();
  const weeks = parseWeeks(process.env.INACTIVE_WEEKS);
  const analysis = analyse(collectContext(repository, owner, Date.now()), weeks);
  // The diffs of the merged pull requests are read here, with the permissions this job already has, so the agent
  // needs no pull request tools. A diff that cannot be read is flagged, and the agent must not close on it.
  const diffs = {};
  for (const candidate of analysis.candidates.done) {
    for (const pr of candidate.mergedPrs) {
      try {
        const lines = gh(['api', '--paginate', `repos/${repository}/pulls/${pr.number}/files?per_page=100`, '--jq', '.[] | {filename, patch}']);
        diffs[pr.number] = lines.split('\n').filter((line) => line.trim() !== '').map((line) => JSON.parse(line));
      } catch {
        diffs[pr.number] = null;
      }
    }
  }
  // The agent only runs when there is something to judge, and never with a list over the byte budget.
  const judge = analysis.candidates.done.length > 0 || analysis.candidates.issuesForDuplicates.length > 1;
  analysis.candidates = attachDiffs(analysis.candidates, diffs);
  const candidates = JSON.stringify(analysis.candidates);
  const size = Buffer.byteLength(candidates);
  const fits = size <= MAX_CANDIDATE_BYTES;
  mkdirSync(outDir, { recursive: true });
  writeFileSync(join(outDir, 'report.json'), JSON.stringify({ dryRun, ...analysis.report }, null, 2));
  writeFileSync(join(outDir, 'candidates.json'), candidates);
  const unreadable = Object.values(diffs).filter((files) => files === null).length;
  const omitted = analysis.candidates.omittedDone;
  const summary = [
    summaryMarkdown(analysis.report, dryRun),
    unreadable > 0 ? `Diffs that could not be read: ${unreadable} merged pull request(s). The agent is told to treat those criteria as uncertain.\n` : '',
    omitted.length > 0
      ? `Done candidates left out because the candidate list is limited to ${MAX_CANDIDATE_BYTES} bytes: ${omitted.map((n) => `#${n}`).join(', ')}. They are not judged this week.\n`
      : '',
    guardNote(judge, size),
  ].filter(Boolean).join('\n');
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${summary}\n`);
  console.log(summary);
  setOutput('has_candidates', String(judge && fits));
  setOutput('candidates', fits ? candidates : '{}');
  setOutput('dry_run', String(dryRun));
}

// The only clean threat-detection verdict of gh-aw v1.2.2 is "success" (parse_threat_detection_results.cjs sets
// success, warning, failure or skipped). Anything else, including an empty value, blocks every closure.
export const CLEAN_DETECTION = 'success';

// Pure: decides what to do with the agent's closure requests. canonicals maps an original's number to what the API
// said about it. Returns the list of actions; those with action "close" are for the caller to run.
export function decideClosures({ items, analysis, owner, canonicals = {}, dryRun, detection, runUrl = '' }) {
  const verdict = String(detection ?? '').trim();
  if (verdict !== CLEAN_DETECTION) {
    const reason = `threat detection verdict is "${verdict || 'missing'}", not "${CLEAN_DETECTION}"`;
    return items.map(() => ({ action: 'rejected', reason }));
  }
  const taken = new Set();
  const actions = [];
  for (const item of items) {
    const original = asNumber(item.canonical);
    const canonical = original === null ? null : (canonicals[original] ?? null);
    const result = validateClosure(item, analysis, owner, canonical, runUrl);
    if (!result.ok) {
      actions.push({ action: 'rejected', reason: result.reason });
    } else if (taken.has(result.kind)) {
      actions.push({ action: 'rejected', issue: result.issue, reason: `only one ${result.kind} closure per run` });
    } else {
      taken.add(result.kind);
      actions.push({ action: dryRun ? 'would-close' : 'close', kind: result.kind, issue: result.issue, args: result.args, comment: result.comment });
    }
  }
  return actions;
}

function apply(agentOutputPath, outDir) {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  const dryRun = dryRunFromEnv();
  const runUrl = process.env.GITHUB_SERVER_URL && process.env.GITHUB_RUN_ID ? `${process.env.GITHUB_SERVER_URL}/${repository}/actions/runs/${process.env.GITHUB_RUN_ID}` : '';
  const items = (JSON.parse(readFileSync(agentOutputPath, 'utf8')).items ?? []).filter((item) => item.type === CLOSE_TYPE);
  const analysis = analyse(collectContext(repository, owner, Date.now()), parseWeeks(process.env.INACTIVE_WEEKS));
  const canonicals = {};
  for (const item of items.filter((i) => i.class === 'duplicate')) {
    const original = asNumber(item.canonical);
    if (original === null || original in canonicals) continue;
    try {
      const data = ghJson(['api', `repos/${repository}/issues/${original}`]);
      canonicals[original] = { number: data.number, authorLogin: data.user?.login, isPullRequest: Boolean(data.pull_request) };
    } catch {
      canonicals[original] = null;
    }
  }
  const planned = decideClosures({ items, analysis, owner, canonicals, dryRun, detection: process.env.GH_AW_DETECTION_CONCLUSION, runUrl });
  let failed = false;
  const actions = planned.map((entry) => {
    const { args, comment, ...recorded } = entry;
    if (entry.action !== 'close') return entry.action === 'would-close' ? { ...recorded, comment } : recorded;
    try {
      gh(['issue', 'close', String(entry.issue), '--repo', repository, ...args, '--comment', comment]);
      return { ...recorded, action: 'closed' };
    } catch (error) {
      failed = true;
      return { ...recorded, action: 'failed', reason: String(error.message).split('\n')[0].slice(0, 200) };
    }
  });
  mkdirSync(outDir, { recursive: true });
  writeFileSync(join(outDir, 'actions.json'), JSON.stringify({ dryRun, actions }, null, 2));
  const lines = actions.map((a) => `- ${a.action}${a.issue ? ` #${a.issue}` : ''}${a.kind ? ` (${a.kind})` : ''}${a.reason ? `: ${a.reason}` : ''}`);
  const text = `## Issue housekeeping actions${dryRun ? ' (dry run)' : ''}\n${lines.length ? lines.join('\n') : '- none requested'}\n`;
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  console.log(text);
  if (failed) process.exitCode = 1;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [command, ...rest] = process.argv.slice(2);
  const option = (name) => rest[rest.indexOf(name) + 1];
  if (command === 'collect') collect(option('--out'));
  else if (command === 'apply') apply(option('--agent-output'), option('--out'));
  else {
    console.error('usage: issue-housekeeping.mjs collect --out <dir> | apply --agent-output <file> --out <dir>');
    process.exit(2);
  }
}
