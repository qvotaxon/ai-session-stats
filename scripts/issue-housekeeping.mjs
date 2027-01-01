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
import { appendFileSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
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
// At most this many done candidates go to the agent. Done issues beyond it are not in `omittedDone` (that lists the
// ones cut for size); only report.json lists them (`doneCandidateNumbers`), and they are not closable (unjudgedDone).
const MAX_CANDIDATES = 15;
const MAX_ISSUES_FOR_DUPLICATES = 150;
// The candidate list reaches the agent job as ONE step environment variable (GH_AW_DEFERRED_<hash>: ${{
// needs.prepare.outputs.candidates }} in the compiled lock file). Linux refuses to start a process when a single
// environment string is over MAX_ARG_STRLEN, 131,072 bytes (32 pages), name and "=" included, and the step then
// fails before the agent runs. So the budget is measured in UTF-8 bytes of the JSON, not in characters.
// Arithmetic: 131,072 - 33 (the name GH_AW_DEFERRED_ is 15 bytes, plus 16 hex digits, "=" and the NUL) = 131,039
// bytes of value; 120,000 leaves 11,039 bytes (8.4%) for anything gh-aw adds to the value and for a different
// compiler version.
export const MAX_CANDIDATE_BYTES = 120_000;
// Diff evidence per merged pull request, collected by the prepare step so the agent needs no pull request tools
// (ADR-0018: its GitHub toolset is `issues`). At most PATCH_LIMIT characters of patch and MAX_FILES file names per
// pull request, and everything together at most MAX_CANDIDATE_BYTES. When that is too much, things give way in
// this order: the patches (they take only what is left), then the pull request bodies (BODY_STEPS), then the file
// lists (FILE_STEPS), then the last candidates (named in `omittedDone`). Only when the duplicate list alone is too
// large does the guard trip (see guardNote).
export const PATCH_LIMIT = 8000;
export const MAX_FILES = 50;
// No patch is cut below PATCH_FLOOR bytes (plus its cut marker) while bodies, file lists or candidates can still give
// way: 1,000 bytes is enough for the file header and a small test or a few changed lines, which is what a citation
// needs. The marker, "\n[truncated, N characters omitted]" escaped in JSON, is about 45 bytes; MARKER_BYTES reserves
// 70 for a very large N. Both are reserved for EVERY pull request before any patch bytes are handed out.
export const PATCH_FLOOR = 1000;
const MARKER_BYTES = 70;
const BODY_STEPS = [PR_BODY_LIMIT, 6000, 3000, 1500, 800];
const FILE_STEPS = [MAX_FILES, 10];
const MAX_FILE_NAME = 200;
const SIZE_MARGIN = 500;

const byteSize = (value) => Buffer.byteLength(JSON.stringify(value));
// The first `limit` characters of the text, never ending in half of a surrogate pair (an emoji).
const headOf = (text, limit) => {
  const head = text.slice(0, limit);
  return /[\ud800-\udbff]$/.test(head) ? head.slice(0, -1) : head;
};
const cutText = (text, limit) => {
  if (text.length <= limit) return { text, truncated: false };
  const head = headOf(text, limit);
  return { text: `${head}\n[truncated, ${text.length - head.length} characters omitted]`, truncated: true };
};

// Cuts an already cut pull request body down to `limit` characters (never above PR_BODY_LIMIT, where the first
// cut was made). bodyChars is the length of the original body, so the marker counts from it.
function recutBody(pr, limit) {
  const head = pr.bodyTruncated ? pr.body.slice(0, pr.body.indexOf('\n[truncated, ')) : pr.body;
  if (head.length <= limit) return { body: pr.body, bodyTruncated: pr.bodyTruncated };
  const kept = headOf(head, limit);
  return { body: `${kept}\n[truncated, ${pr.bodyChars - kept.length} characters omitted]`, bodyTruncated: true };
}

// Hands out `budget` bytes of patch to the pull requests: an equal share each, where what a small patch does not use
// goes to the larger ones (water filling). Returns the patch text per pull request, each costing at most its share.
function sharePatches(raws, budget) {
  const cost = (text) => Buffer.byteLength(JSON.stringify(text)) - 2;
  const wanted = raws.map((raw) => cutText(raw, Math.min(PATCH_LIMIT, raw.length)));
  const order = wanted.map((_, index) => index).sort((a, b) => cost(wanted[a].text) - cost(wanted[b].text));
  const allowed = [];
  let remaining = budget;
  order.forEach((index, position) => {
    allowed[index] = Math.min(cost(wanted[index].text), Math.floor(remaining / (order.length - position)));
    remaining -= allowed[index];
  });
  return raws.map((raw, index) => {
    if (cost(wanted[index].text) <= allowed[index]) return wanted[index];
    // The longest cut that costs no more than its share. Cost grows with the length, so a binary search finds it.
    let low = 0;
    let high = raw.length > PATCH_LIMIT ? PATCH_LIMIT : raw.length - 1;
    while (low < high) {
      const middle = Math.ceil((low + high) / 2);
      if (cost(cutText(raw, middle).text) <= allowed[index]) low = middle;
      else high = middle - 1;
    }
    return cutText(raw, low);
  });
}

// diffs maps a pull request number to its changed files [{ filename, patch? }], or to null when they could not
// be read. Returns a copy of the candidates whose merged pull requests carry files, patch, filesOmitted,
// patchTruncated and diffAvailable, whose JSON is at most maxBytes (the final size is measured, not assumed), and
// whose `omittedDone` lists the done issues that did not fit. Only when even the duplicate list without any
// candidate is over maxBytes is the result over the budget (see guardNote).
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

  // Give way in order: patches (down to PATCH_FLOOR), then bodies, then file lists, then the last candidates. The
  // skeleton, with every patch empty, plus the floor and a marker for every patch must fit; the patches then share
  // what is left, and the final size is measured again before the attempt is accepted.
  for (let count = candidates.done.length; count >= 0; count -= 1) {
    for (const fileLimit of FILE_STEPS) {
      for (const bodyLimit of BODY_STEPS) {
        const attempt = build(count, fileLimit, bodyLimit);
        const patched = attempt.done.flatMap((candidate) => candidate.mergedPrs).filter((pr) => pr.diffAvailable);
        const skeleton = byteSize(attempt);
        if (skeleton + patched.length * (PATCH_FLOOR + MARKER_BYTES) + SIZE_MARGIN > maxBytes) continue;
        const raws = patched.map((pr) => diffs[pr.number].map((file) => `### ${file.filename}\n${file.patch ?? '[no patch: binary or too large]'}`).join('\n'));
        const cuts = sharePatches(raws, maxBytes - skeleton - SIZE_MARGIN);
        patched.forEach((pr, index) => {
          pr.patch = cuts[index].text;
          pr.patchTruncated = cuts[index].truncated;
        });
        if (byteSize(attempt) <= maxBytes) return attempt;
      }
    }
  }
  // Not even the duplicate list without any candidate fits: the guard note reports it.
  return build(0, FILE_STEPS.at(-1), BODY_STEPS.at(-1));
}

// The reason line for the step summary when the agent is not run because the candidate list is over the budget.
// doneCount is the number of done candidates that are still in the list: attachDiffs drops them all before it
// gives up, so a list over the budget with none left means that the duplicate list alone does not fit.
export function guardNote(judge, size, doneCount) {
  if (!judge || size <= MAX_CANDIDATE_BYTES) return '';
  const head = `The agent was not run: the candidate list is ${size} bytes, over the ${MAX_CANDIDATE_BYTES} byte budget (the list reaches the agent job as one environment variable, which Linux limits to 131,072 bytes), so nothing was judged this week.`;
  if (doneCount === 0) {
    return `${head} Every done candidate was already left out and the duplicate list alone does not fit. Shorten the issue bodies or reduce the number of open issues.`;
  }
  return `${head} The list is over the budget although cuts were made and ${doneCount} done candidate(s) are left; this is a bug in the size fitting, please report it.`;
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
  const head = headOf(text, limit);
  return { body: `${head}\n[truncated, ${text.length - head.length} characters omitted]`, bodyTruncated: true, bodyChars: text.length };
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
    // Fail closed: when a diff read failed, which issues the agent was shown cannot be established (guardAnalysis).
    if ((analysis.unreadableDiffs ?? []).length > 0) {
      return { ok: false, reason: `#${number}: the diffs of ${analysis.unreadableDiffs.map((n) => `#${n}`).join(', ')} could not be read in this step, so it cannot be shown which issues the agent was given; no completed closure is made this run` };
    }
    // The agent never saw this issue's evidence: it did not fit in the candidate list (see attachDiffs).
    if ((analysis.omittedDone ?? []).includes(number)) return { ok: false, reason: `#${number}: left out of the candidate list because of its size, so it is not judged this run` };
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

// jq filter for an issue's events: one line "<event> <created_at>" per reopening, per closing and per claim label. It
// must be a raw string: in a plain template literal "\(" loses its backslash and jq prints the text "(.event)" instead.
export const EVENTS_JQ = String.raw`.[] | select(.event=="reopened" or .event=="closed" or (.event=="labeled" and .label.name=="${CLAIM_LABEL}")) | "\(.event) \(.created_at)"`;

export const eventsPath = (repository, number) => `repos/${repository}/issues/${number}/events?per_page=100`;

// Reads the lines that EVENTS_JQ prints: whether the issue was ever reopened, and when it was last claimed.
export function parseEventLines(output) {
  const lines = String(output).split('\n').map((line) => line.trim()).filter(Boolean);
  const claims = lines.filter((line) => line.startsWith('labeled ')).map((line) => line.slice('labeled '.length)).sort();
  return { reopened: lines.some((line) => line.startsWith('reopened ')), claimedAt: claims.at(-1) ?? null };
}

// When the issue was last closed, from the same lines, or null when no closing is listed.
export function lastClosedAt(output) {
  const times = String(output).split('\n').map((line) => line.trim()).filter((line) => line.startsWith('closed ')).map((line) => line.slice('closed '.length)).sort();
  return times.at(-1) ?? null;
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

// The diffs of the merged pull requests are read with the permissions the prepare job already has, so the agent needs
// no pull request tools. A diff that cannot be read is null, and the agent must not close on it.
function readDiffs(repository, candidates) {
  const diffs = {};
  for (const candidate of candidates.done) {
    for (const pr of candidate.mergedPrs) {
      try {
        const lines = gh(['api', '--paginate', `repos/${repository}/pulls/${pr.number}/files?per_page=100`, '--jq', '.[] | {filename, patch}']);
        diffs[pr.number] = lines.split('\n').filter((line) => line.trim() !== '').map((line) => JSON.parse(line));
      } catch {
        diffs[pr.number] = null;
      }
    }
  }
  return diffs;
}

// The done issues the agent was never shown: those left out by attachDiffs, and those beyond MAX_CANDIDATES (which
// only report.json lists). The apply job has no access to the outputs of the prepare job, so it computes this again
// from the same inputs.
export function unjudgedDone(analysis, omittedByFit) {
  return [...omittedByFit, ...analysis.doneCandidates.slice(MAX_CANDIDATES).map((candidate) => candidate.number)];
}

// Pure: what the apply step may rely on when it re-derives which done issues the agent was shown. `diffs` are the
// results of reading the merged pull requests' files again (null for one that failed), or undefined when no
// completed closure was requested. A failed read cannot prove which issues were shown (it changes what fits in the
// list), so the analysis then says so and every completed closure is refused (validateClosure): it fails closed.
export function guardAnalysis(analysis, diffs) {
  if (!diffs) return analysis;
  const unreadableDiffs = Object.entries(diffs).filter(([, files]) => files === null).map(([number]) => Number(number));
  const omittedDone = unjudgedDone(analysis, attachDiffs(analysis.candidates, diffs).omittedDone);
  return { ...analysis, omittedDone, unreadableDiffs };
}

function collect(outDir) {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  const dryRun = dryRunFromEnv();
  const weeks = parseWeeks(process.env.INACTIVE_WEEKS);
  const analysis = analyse(collectContext(repository, owner, Date.now()), weeks);
  const diffs = readDiffs(repository, analysis.candidates);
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
    guardNote(judge, size, analysis.candidates.done.length),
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

// Pure apart from the reader: what the apply step does with the agent's closure requests. `readDiffs(candidates)` reads
// the merged pull requests' files again and is called only when a completed closure is requested. A completed closure
// for an issue that the agent was never shown, or when that cannot be established because a read failed, is refused
// (guardAnalysis, validateClosure). Nothing else is affected.
export function planClosures({ items, analysis, readDiffs: read, ...rest }) {
  const diffs = items.some((item) => item.class === 'completed') ? read(analysis.candidates) : undefined;
  return decideClosures({ items, analysis: guardAnalysis(analysis, diffs), ...rest });
}

// ---- Claim sweep (ADR-0018 amendment of #482): status:in-progress on closed issues ----
//
// A closed issue keeps the claim label. The `claims` command removes it from closed issues of the owner, and `apply`
// removes it right after a closure it made itself. Only that one label is touched, never a comment, never a body or
// title. Everything new sits above the apply command: the test that apply decides only through planClosures slices
// the source from the apply declaration to the end of the file.

export const CLAIM_SWEEP_CAP = 50;

const ISSUE_JQ = '{number: .number, state: .state, user: .user.login, labels: [.labels[].name], pull_request: (.pull_request != null)}';

// Like gh(), but stderr is piped so that a failure can be classified. gh() itself stays as it is.
function ghCall(args) {
  return execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'pipe'] });
}

// Pure: the HTTP status gh printed on stderr (null when none) and whether it is a rate limit (429, or a 403 that says so).
export function classifyGhError(error) {
  const text = String(error?.stderr ?? '');
  const match = /HTTP (\d{3})/.exec(text);
  const status = match ? Number(match[1]) : null;
  return { status, rateLimited: status === 429 || (status === 403 && /rate limit/i.test(text)) };
}

const errorClass = (error) => {
  const { status } = classifyGhError(error);
  return status ? `HTTP ${status}` : 'unknown';
};

// The GitHub reads and the one write of the sweep. `call` is injectable for the tests.
export function claimApi(repository, call = ghCall) {
  const issuePath = (number) => `repos/${repository}/issues/${number}`;
  return {
    listClosedClaimed(owner) {
      const path = `repos/${repository}/issues?state=closed&labels=${encodeURIComponent(CLAIM_LABEL)}&creator=${encodeURIComponent(owner)}&per_page=100`;
      return JSON.parse(call(['api', '--paginate', '--slurp', path])).flat()
        .filter((entry) => !entry.pull_request)
        .map((entry) => ({ number: entry.number, state: entry.state, user: entry.user?.login ?? null, labels: labelNames(entry), pull_request: false }));
    },
    getIssue: (number) => JSON.parse(call(['api', issuePath(number), '--jq', ISSUE_JQ])),
    events: (number) => call(['api', '--paginate', eventsPath(repository, number), '--jq', EVENTS_JQ]),
    removeLabel: (number) => call(['api', '--method', 'DELETE', `${issuePath(number)}/labels/${encodeURIComponent(CLAIM_LABEL)}`]),
  };
}

// Pure: may the claim label come off this issue? `issue` is the re-read projection {number, state, user, labels,
// pull_request}. Held: the label was added after the issue's last close (an equal time is not held). With
// checkHeld false the events are not consulted at all.
export function claimDecision({ issue, claimedAt, closedAt, owner, checkHeld = true }) {
  if (issue.user !== owner) return { skip: "not the owner's" };
  if (issue.pull_request) return { skip: 'pull request' };
  if (String(issue.state).toUpperCase() !== 'CLOSED') return { skip: 'open' };
  if (!issue.labels.includes(CLAIM_LABEL)) return { skip: 'label absent' };
  if (!checkHeld) return { remove: true };
  if (!closedAt) return { skip: 'close time unknown' };
  if (claimedAt && Date.parse(claimedAt) > Date.parse(closedAt)) return { skip: 'held' };
  return { remove: true };
}

// Pure: the order of the sweep, ascending and once per issue.
export function planClaimSweep({ found }) {
  return [...new Set(found.map((issue) => issue.number))].sort((a, b) => a - b);
}

// One issue: re-read it, decide, then remove the label (live) or say so (dry). A failed removal re-reads: a label that
// is gone is not a failure. `seenBeforeClose` is for callers that saw the label before this close (apply, and event
// runs): no events are read, because a read seconds after one's own close could miss the new closed event.
// Returns { number, outcome, attempted, reason?, class? }; an `attempted` outcome counts against the cap.
export function removeClaimIfClosed({ api, number, owner, dryRun, seenBeforeClose = false }) {
  const failure = (error, attempted) => (classifyGhError(error).rateLimited
    ? { number, outcome: 'rate-limited', attempted }
    : { number, outcome: 'failed', class: errorClass(error), attempted });
  let issue;
  try {
    issue = api.getIssue(number);
  } catch (error) {
    return failure(error, false);
  }
  let decision = claimDecision({ issue, owner, checkHeld: false });
  if (decision.remove && !seenBeforeClose) {
    try {
      const output = api.events(number);
      decision = claimDecision({ issue, claimedAt: parseEventLines(output).claimedAt, closedAt: lastClosedAt(output), owner });
    } catch (error) {
      return failure(error, false);
    }
  }
  if (decision.skip === 'held') return { number, outcome: 'held', attempted: false };
  if (decision.skip) return { number, outcome: 'skipped', reason: decision.skip, attempted: false };
  if (dryRun) return { number, outcome: 'would-remove', attempted: true };
  try {
    api.removeLabel(number);
    return { number, outcome: 'removed', attempted: true };
  } catch (error) {
    let gone = false;
    try {
      gone = !api.getIssue(number).labels.includes(CLAIM_LABEL);
    } catch {
      gone = false;
    }
    return gone ? { number, outcome: 'already-absent', attempted: true } : failure(error, true);
  }
}

// The whole sweep. Never throws for a GitHub failure and does not exit: the caller reports. A list failure writes
// nothing; a failed removal goes on with the next issue; a rate limit stops the writes and defers the rest.
export function runClaimSweep({ api, owner, dryRun, cap = CLAIM_SWEEP_CAP }) {
  const result = { dryRun, status: 'ok', found: 0, cap, removed: [], wouldRemove: [], deferred: [], held: [], skipped: [], failed: [] };
  let found;
  try {
    found = api.listClosedClaimed(owner);
  } catch {
    return { ...result, status: 'stopped (list failed)' };
  }
  const order = planClaimSweep({ found });
  result.found = order.length;
  let attempts = 0;
  for (const number of order) {
    if (result.status !== 'ok' || attempts >= cap) {
      result.deferred.push(number);
      continue;
    }
    const outcome = removeClaimIfClosed({ api, number, owner, dryRun });
    if (outcome.attempted) attempts += 1;
    if (outcome.outcome === 'removed') result.removed.push(number);
    else if (outcome.outcome === 'would-remove') result.wouldRemove.push(number);
    else if (outcome.outcome === 'held') result.held.push(number);
    else if (outcome.outcome === 'skipped') result.skipped.push({ number, reason: outcome.reason });
    else if (outcome.outcome === 'already-absent') result.skipped.push({ number, reason: 'already absent' });
    else if (outcome.outcome === 'failed') result.failed.push({ number, class: outcome.class });
    else {
      result.status = 'stopped (rate-limited)';
      result.deferred.push(number);
    }
  }
  return result;
}

// Pure: the step summary section. Numbers and reasons only.
export function claimSweepSummary(result, dryNote) {
  const verb = result.dryRun ? 'would remove' : 'removed';
  const done = result.dryRun ? result.wouldRemove : result.removed;
  const lines = [
    ...done.map((number) => [number, `${verb} ${CLAIM_LABEL}`]),
    ...result.held.map((number) => [number, 'held']),
    ...result.skipped.map(({ number, reason }) => [number, `skipped (${reason})`]),
    ...result.failed.map(({ number, class: kind }) => [number, `failed (${kind})`]),
    ...result.deferred.map((number) => [number, 'deferred']),
  ].sort((a, b) => a[0] - b[0]).map(([number, text]) => `- #${number}: ${text}`);
  return [
    `## Claim labels on closed issues (${result.dryRun ? 'dry run' : 'live'})`,
    '',
    `Status: ${result.status}. Mode: ${dryNote}.`,
    '',
    ...(lines.length ? lines : ['- nothing found']),
    '',
    `found ${result.found}, cap ${result.cap}, ${verb} ${done.length}, deferred ${result.deferred.length}, held ${result.held.length}, skipped ${result.skipped.length}, failed ${result.failed.length}`,
    `deferred issues: ${result.deferred.length ? result.deferred.map((number) => `#${number}`).join(', ') : 'none'}`,
    '',
  ].join('\n');
}

// Runs the sweep and reports it. It always exits 0: the agent job needs this job, so a handled failure is shown by
// an error annotation, the summary and claims.json, and never by a failed job.
export function claimsCommand({ api, owner, dryRun, dryNote, writeFile, log }) {
  const result = runClaimSweep({ api, owner, dryRun });
  const { removed, wouldRemove, ...rest } = result;
  const { dryRun: mode, status, found, cap, deferred, held, skipped, failed } = rest;
  writeFile('claims.json', JSON.stringify({ dryRun: mode, status, found, cap, [dryRun ? 'wouldRemove' : 'removed']: dryRun ? wouldRemove : removed, deferred, held, skipped, failed }, null, 2));
  const summary = claimSweepSummary(result, dryNote);
  writeFile('summary.md', summary);
  log(summary);
  if (status === 'stopped (list failed)') log('::error::claim sweep: list failed');
  else if (status !== 'ok') log(`::error::claim sweep: ${status}, ${deferred.length} deferred`);
  for (const { number, class: kind } of failed) log(`::error::claim sweep: #${number} failed (${kind})`);
  return { result, exitCode: 0 };
}

// The sweep has its own switch: INPUT_CLAIM_SWEEP_DRY_RUN for a manual run, VAR_CLAIM_SWEEP_DRY_RUN otherwise. The
// closure switch (INPUT_DRY_RUN, VAR_DRY_RUN) never counts here.
export function claimSweepDryRunFromEnv() {
  return resolveDryRun({
    eventName: process.env.EVENT_NAME,
    inputDryRun: process.env.INPUT_CLAIM_SWEEP_DRY_RUN,
    varDryRun: process.env.VAR_CLAIM_SWEEP_DRY_RUN,
  });
}

function claims(outDir) {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  const dryRun = claimSweepDryRunFromEnv();
  const manual = process.env.EVENT_NAME === 'workflow_dispatch';
  const dryNote = !dryRun ? 'live' : manual ? 'dry because the input claim_sweep_dry_run is not false' : 'dry because the variable ISSUE_CLAIM_SWEEP_DRY_RUN is not false';
  mkdirSync(outDir, { recursive: true });
  const writeFile = (name, text) => {
    if (name === 'summary.md') {
      if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
    } else {
      writeFileSync(join(outDir, name), text);
    }
  };
  process.exitCode = claimsCommand({ api: claimApi(repository), owner, dryRun, dryNote, writeFile, log: console.log }).exitCode;
}

// Pure: what to do with the claim label of an issue that apply just handled. `entry` is the outcome of the closure
// ({ action: 'closed' | 'would-close' | 'failed' | ... }). A closure that did not happen, or an issue whose label was
// not collected, plans nothing. The removal is live only when the closure and the sweep switch are both live.
export function planClaimAfterClose({ entry, collectedLabels, closureDryRun, claimSweepDryRun }) {
  if (entry.action !== 'closed' && entry.action !== 'would-close') return null;
  if (!collectedLabels.includes(CLAIM_LABEL)) return null;
  if (entry.action === 'would-close' || closureDryRun || claimSweepDryRun) return { claim: 'would-remove' };
  return { claim: 'remove' };
}

function apply(agentOutputPath, outDir) {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  const dryRun = dryRunFromEnv();
  const claimSweepDryRun = claimSweepDryRunFromEnv();
  const runUrl = process.env.GITHUB_SERVER_URL && process.env.GITHUB_RUN_ID ? `${process.env.GITHUB_SERVER_URL}/${repository}/actions/runs/${process.env.GITHUB_RUN_ID}` : '';
  const items = (JSON.parse(readFileSync(agentOutputPath, 'utf8')).items ?? []).filter((item) => item.type === CLOSE_TYPE);
  const context = collectContext(repository, owner, Date.now());
  const labelsOf = new Map(context.issues.map((collected) => [collected.number, labelNames(collected)]));
  const analysis = analyse(context, parseWeeks(process.env.INACTIVE_WEEKS));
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
  const planned = planClosures({ items, analysis, readDiffs: (candidates) => readDiffs(repository, candidates), owner, canonicals, dryRun, detection: process.env.GH_AW_DETECTION_CONCLUSION, runUrl });
  let failed = false;
  const actions = planned.map((entry) => {
    const { args, comment, ...recorded } = entry;
    let outcome;
    if (entry.action !== 'close') {
      outcome = entry.action === 'would-close' ? { ...recorded, comment } : recorded;
    } else {
      try {
        gh(['issue', 'close', String(entry.issue), '--repo', repository, ...args, '--comment', comment]);
        outcome = { ...recorded, action: 'closed' };
      } catch (error) {
        failed = true;
        outcome = { ...recorded, action: 'failed', reason: String(error.message).split('\n')[0].slice(0, 200) };
      }
    }
    // The claim label of an issue this run closed itself comes off right after the close (never before it, never after a failed one).
    const claimPlan = planClaimAfterClose({ entry: outcome, collectedLabels: labelsOf.get(Number(outcome.issue)) ?? [], closureDryRun: dryRun, claimSweepDryRun });
    if (!claimPlan) return outcome;
    if (claimPlan.claim === 'would-remove') return { ...outcome, claim: 'would-remove' };
    const removal = removeClaimIfClosed({ api: claimApi(repository), number: Number(outcome.issue), owner, dryRun: false, seenBeforeClose: true });
    if (removal.outcome === 'removed') return { ...outcome, claim: 'removed' };
    if (removal.outcome === 'already-absent') return { ...outcome, claim: 'absent' };
    if (removal.outcome === 'skipped') return { ...outcome, claim: `skipped (${removal.reason})` };
    failed = true;
    return { ...outcome, claim: 'failed' };
  });
  mkdirSync(outDir, { recursive: true });
  writeFileSync(join(outDir, 'actions.json'), JSON.stringify({ dryRun, actions }, null, 2));
  const lines = actions.map((a) => `- ${a.action}${a.issue ? ` #${a.issue}` : ''}${a.kind ? ` (${a.kind})` : ''}${a.reason ? `: ${a.reason}` : ''}${a.claim ? ` [claim label: ${a.claim}]` : ''}`);
  const text = `## Issue housekeeping actions${dryRun ? ' (dry run)' : ''}\n${lines.length ? lines.join('\n') : '- none requested'}\n`;
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  console.log(text);
  if (failed) process.exitCode = 1;
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const [command, ...rest] = process.argv.slice(2);
  const option = (name) => rest[rest.indexOf(name) + 1];
  if (command === 'collect') collect(option('--out'));
  else if (command === 'apply') apply(option('--agent-output'), option('--out'));
  else if (command === 'claims') claims(option('--out'));
  else {
    console.error('usage: issue-housekeeping.mjs collect --out <dir> | apply --agent-output <file> --out <dir> | claims --out <dir>');
    process.exit(2);
  }
}
