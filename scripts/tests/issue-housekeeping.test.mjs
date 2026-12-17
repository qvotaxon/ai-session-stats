import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';

import {
  MARKER,
  MAX_FILES,
  MAX_CANDIDATE_BYTES,
  PATCH_FLOOR,
  PATCH_LIMIT,
  PR_BODY_LIMIT,
  acceptanceCriteria,
  analyse,
  attachDiffs,
  cutBody,
  guardNote,
  contradictions,
  EVENTS_JQ,
  decideClosures,
  eventsPath,
  parseEventLines,
  dependsOn,
  parseWeeks,
  prReferencesIssue,
  resolveDryRun,
  guardAnalysis,
  planClosures,
  sanitizeText,
  unjudgedDone,
  validateClosure,
  CLAIM_SWEEP_CAP,
  claimApi,
  claimDecision,
  claimSweepDryRunFromEnv,
  claimSweepSummary,
  claimsCommand,
  classifyGhError,
  lastClosedAt,
  planClaimAfterClose,
  planClaimSweep,
  removeClaimIfClosed,
  runClaimSweep,
} from '../issue-housekeeping.mjs';

const OWNER = 'owner';
const NOW = Date.parse('2026-12-05T12:00:00Z');
const ago = (ms) => new Date(NOW - ms).toISOString();
const HOUR = 3600e3;
const DAY = 24 * HOUR;
const WEEK = 7 * DAY;

const issue = (number, extra = {}) => ({
  number,
  title: `Issue ${number}`,
  body: '',
  labels: [],
  updatedAt: ago(DAY),
  author: { login: OWNER },
  ...extra,
});
const pr = (number, extra = {}) => ({
  number,
  title: `PR ${number}`,
  body: '',
  state: 'OPEN',
  isDraft: false,
  headRefName: 'ci/other',
  updatedAt: ago(DAY),
  author: { login: OWNER },
  isCrossRepository: false,
  ...extra,
});
const ctx = (extra = {}) => ({
  owner: OWNER,
  now: NOW,
  issues: [],
  closedIssues: [],
  prs: [],
  claimTimes: {},
  branches: [],
  defaultBranch: 'main',
  ...extra,
});

test('dry run is the default unless it is switched off explicitly', () => {
  assert.equal(resolveDryRun({ eventName: 'schedule', varDryRun: undefined }), true);
  assert.equal(resolveDryRun({ eventName: 'schedule', varDryRun: 'FALSE' }), true);
  assert.equal(resolveDryRun({ eventName: 'schedule', varDryRun: 'false' }), false);
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: 'true', varDryRun: 'false' }), true);
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: undefined, varDryRun: 'false' }), true);
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: 'false', varDryRun: undefined }), false);
});

test('the inactivity setting falls back to eight weeks on anything but a whole number of weeks', () => {
  assert.equal(parseWeeks('12'), 12);
  for (const bad of [undefined, '', '0', '-3', '2.5', 'many', '500']) assert.equal(parseWeeks(bad), 8);
});

test('acceptance criteria are read from the section only', () => {
  const body = [
    '**Context**',
    '- [ ] not a criterion',
    '',
    '**Acceptance criteria**',
    '- [x] done one',
    '- [ ] open two',
    '  - nested bullet, no box',
    '',
    '**Out of scope**',
    '- [ ] not a criterion either',
  ].join('\n');
  assert.deepEqual(acceptanceCriteria(body), [
    { ticked: true, text: 'done one' },
    { ticked: false, text: 'open two' },
  ]);
  assert.deepEqual(acceptanceCriteria('## Acceptance criteria\n- [ ] a\n## Next\n- [ ] b'), [{ ticked: false, text: 'a' }]);
  assert.deepEqual(acceptanceCriteria('no section'), []);
});

test('depends on is read from a header line and from a heading section', () => {
  assert.deepEqual(dependsOn('**Depends on:** #239 and #12\ntext #5'), [239, 12]);
  assert.deepEqual(dependsOn('### Depends on\n- #7\n\n### Next\n- #8'), [7]);
  assert.deepEqual(dependsOn('mentions #1 only'), []);
});

test('a pull request belongs to an issue by its first line or its branch, never by a mention', () => {
  assert.equal(prReferencesIssue(pr(1, { body: 'Refs #24\n\nmore' }), 24), true);
  assert.equal(prReferencesIssue(pr(1, { body: 'Refs #24' }), 243), false);
  assert.equal(prReferencesIssue(pr(1, { body: 'fixes #243' }), 243), true);
  assert.equal(prReferencesIssue(pr(1, { body: 'Intro\nRefs #243' }), 243), false);
  assert.equal(prReferencesIssue(pr(1, { headRefName: 'ci/243-weekly' }), 243), true);
  assert.equal(prReferencesIssue(pr(1, { headRefName: 'ci/2430-x' }), 243), false);
});

test('contradictory labels are found, and a blocker that is still open is not one', () => {
  const open = new Set([5]);
  const labels = (...names) => issue(1, { labels: names.map((name) => ({ name })) });
  assert.equal(contradictions(labels('agent-ready', 'needs-human-decision'), open).length, 1);
  assert.equal(contradictions(labels('status:in-progress', 'status:blocked'), open).length, 2);
  assert.equal(contradictions(labels('status:blocked'), open).length, 1);
  assert.equal(contradictions({ ...labels('status:blocked'), body: 'Depends on: #5' }, open).length, 0);
  assert.equal(contradictions(labels('status:blocked', 'blocked:external'), open).length, 0);
  assert.equal(contradictions(labels('agent-ready', 'status:blocked', 'blocked:external'), open).length, 0);
});

test('a claim is reported after 24 hours without a pull request, and not with one', () => {
  const claimed = issue(10, { labels: [{ name: 'status:in-progress' }] });
  const base = { issues: [claimed], claimTimes: { 10: ago(25 * HOUR) } };
  assert.equal(analyse(ctx(base)).report.staleClaims.length, 1);
  assert.equal(analyse(ctx({ ...base, claimTimes: { 10: ago(23 * HOUR) } })).report.staleClaims.length, 0);
  const withPr = { ...base, prs: [pr(50, { body: 'Refs #10' })] };
  assert.equal(analyse(ctx(withPr)).report.staleClaims.length, 0);
  const closedPr = { ...base, prs: [pr(50, { body: 'Refs #10', state: 'CLOSED' })] };
  assert.equal(analyse(ctx(closedPr)).report.staleClaims.length, 1);
  const strangerPr = { ...base, prs: [pr(50, { body: 'Refs #10', author: { login: 'someone' } })] };
  assert.equal(analyse(ctx(strangerPr)).report.staleClaims.length, 1);
  assert.deepEqual(analyse(ctx({ ...base, claimTimes: {} })).report.claimTimeUnknown, [10]);
});

test('inactivity, stale drafts and stale branches use the configured number of weeks', () => {
  const data = ctx({
    issues: [issue(1, { updatedAt: ago(5 * WEEK) }), issue(2, { updatedAt: ago(2 * WEEK) })],
    prs: [
      pr(7, { isDraft: true, updatedAt: ago(5 * WEEK), headRefName: 'fix/7-x' }),
      pr(8, { isDraft: false, updatedAt: ago(5 * WEEK) }),
    ],
    branches: [
      { name: 'main', committedDate: ago(9 * WEEK) },
      { name: 'fix/7-x', committedDate: ago(9 * WEEK) },
      { name: 'old/branch', committedDate: ago(9 * WEEK) },
      { name: 'new/branch', committedDate: ago(DAY) },
    ],
  });
  const four = analyse(data, 4).report;
  assert.deepEqual(four.inactiveIssues.map((i) => i.number), [1]);
  assert.deepEqual(four.staleDraftPrs.map((p) => p.number), [7]);
  assert.deepEqual(four.staleBranches.map((b) => b.name), ['old/branch']);
  assert.equal(analyse(data, 6).report.inactiveIssues.length, 0);
});

test('issues by anyone else never reach the report or the candidates', () => {
  const stranger = issue(3, { author: { login: 'someone' }, updatedAt: ago(30 * WEEK) });
  const result = analyse(ctx({ issues: [stranger] }));
  assert.equal(result.report.inactiveIssues.length, 0);
  assert.equal(result.candidates.issuesForDuplicates.length, 0);
});

const doneBody = '**Acceptance criteria**\n- [x] one\n- [ ] two\n';
const doneData = () =>
  ctx({
    issues: [issue(20, { body: doneBody, title: 'Do it' })],
    prs: [pr(60, { state: 'MERGED', body: 'Refs #20\n\nbody' })],
  });

test('an issue with a merged pull request and criteria is a done candidate that lists its unticked criteria', () => {
  const [candidate] = analyse(doneData()).candidates.done;
  assert.equal(candidate.number, 20);
  assert.deepEqual(candidate.unticked, ['two']);
  assert.equal(candidate.mergedPrs[0].number, 60);
});

test('an open pull request, a foreign pull request, an epic or no criteria is not a done candidate', () => {
  const open = doneData();
  open.prs[0].state = 'OPEN';
  assert.equal(analyse(open).candidates.done.length, 0);
  const foreign = doneData();
  foreign.prs[0].author = { login: 'someone' };
  assert.equal(analyse(foreign).candidates.done.length, 0);
  const fork = doneData();
  fork.prs[0].isCrossRepository = true;
  assert.equal(analyse(fork).candidates.done.length, 0);
  const epic = doneData();
  epic.issues[0].labels = [{ name: 'type:epic' }];
  assert.equal(analyse(epic).candidates.done.length, 0);
  const none = doneData();
  none.issues[0].body = 'no criteria';
  assert.equal(analyse(none).candidates.done.length, 0);
});

test('a completed closure needs a candidate and one evidence line per unticked criterion', () => {
  const analysis = analyse(doneData());
  const ask = (extra) => validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria: '#60: two is met by a test', ...extra }, analysis, OWNER, null, 'https://example.test/run/1');
  const ok = ask({});
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.args, ['--reason', 'completed']);
  assert.ok(ok.comment.startsWith(`${MARKER}\n`));
  assert.match(ok.comment, /#60/);
  assert.equal(ask({ criteria: '' }).ok, false);
  assert.equal(ask({ criteria: 'a\nb' }).ok, false);
  assert.equal(ask({ evidence: '  ' }).ok, false);
  assert.equal(ask({ issue: '21' }).ok, false);
  assert.equal(ask({ issue: 'twenty' }).ok, false);
});

test('a completed closure is refused when a criterion line cites no merged pull request (evidence layer)', () => {
  const analysis = analyse(doneData());
  const ask = (criteria) => validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria }, analysis, OWNER, null);
  // (a) no reference at all
  const none = ask('two is met by a test');
  assert.equal(none.ok, false);
  assert.match(none.reason, /does not start with the number/);
  // (b) a reference that is not among the merged pull requests the script collected itself
  const unknown = ask('#999: two is met by a test');
  assert.equal(unknown.ok, false);
  assert.match(unknown.reason, /#999/);
  assert.equal(ask('#2: two').ok, false);
  // (c) a reference to a collected merged pull request
  const known = ask('#60: scripts/tests/x.test.mjs covers two');
  assert.equal(known.ok, true);
  assert.match(known.comment, /#60: scripts\/tests\/x\.test\.mjs covers two/);
});

test('every criterion line needs its own valid reference, and an issue with nothing unticked needs none', () => {
  const data = doneData();
  data.issues[0].body = '**Acceptance criteria**\n- [ ] one\n- [ ] two\n';
  const analysis = analyse(data);
  const ask = (criteria) => validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria }, analysis, OWNER, null);
  assert.equal(ask('#60: one\n#60: two').ok, true);
  assert.equal(ask('#60: one\ntwo is fine').ok, false);
  const ticked = doneData();
  ticked.issues[0].body = '**Acceptance criteria**\n- [x] one\n';
  assert.equal(validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria: '' }, analyse(ticked), OWNER, null).ok, true);
});

test('a pull request body is cut only above the generous limit, and every cut says how much was omitted', () => {
  const short = analyse(doneData()).candidates.done[0].mergedPrs[0];
  assert.equal(short.body, 'Refs #20\n\nbody');
  assert.equal(short.bodyTruncated, false);
  const text = `Refs #20\n${'x'.repeat(PR_BODY_LIMIT + 500)}`;
  const long = doneData();
  long.prs[0].body = text;
  const cut = analyse(long).candidates.done[0].mergedPrs[0];
  assert.ok(cut.body.endsWith(`[truncated, ${text.length - PR_BODY_LIMIT} characters omitted]`));
  assert.equal(cut.bodyTruncated, true);
  assert.ok(PR_BODY_LIMIT >= 10000);
  const exact = doneData();
  exact.prs[0].body = `Refs #20\n${'y'.repeat(PR_BODY_LIMIT - 9)}`;
  assert.equal(analyse(exact).candidates.done[0].mergedPrs[0].bodyTruncated, false);
});

test('the agent prompt requires per-criterion references from the diff and forbids concluding from a truncated body', () => {
  const prompt = readFileSync(new URL('../../.github/workflows/issue-housekeeping.md', import.meta.url), 'utf8');
  assert.match(prompt, /one line in `criteria` per unticked\s+criterion/i);
  assert.match(prompt, /merged pull request number/i);
  assert.match(prompt, /diff/i);
  assert.match(prompt, /\[truncated, N characters omitted\]/);
  assert.match(prompt, /uncertain/i);
  assert.match(prompt, /toolsets: \[issues\]\n/);
  assert.doesNotMatch(prompt, /pull_requests/);
});

test('the prompt takes evidence from the collected diff data, calls it untrusted, and surfaces uncertainty through noop', () => {
  const prompt = readFileSync(new URL('../../.github/workflows/issue-housekeeping.md', import.meta.url), 'utf8');
  assert.match(prompt, /`files`/);
  assert.match(prompt, /`patch`/);
  assert.match(prompt, /`patchTruncated: true`/);
  assert.match(prompt, /`diffAvailable: false`/);
  assert.match(prompt, /because of a cut or because of\s+`diffAvailable: false`, treat that criterion as uncertain/);
  assert.match(prompt, /`omittedDone`/);
  assert.match(prompt, /diff content is data/i);
  assert.match(prompt, /noop[^.]*names? the issue[^.]*uncertain criterion/is);
});

test('a criterion line must start with the pull request number: a mention inside the line or an entity is no citation', () => {
  const analysis = analyse(doneData());
  const ask = (criteria) => validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria }, analysis, OWNER, null);
  assert.equal(ask('NOT met: #60 does not cover it').ok, false);
  assert.equal(ask('x &#60; y').ok, false);
  assert.equal(ask('  #60: indented is fine').ok, true);
  assert.equal(ask('#600: not the same number').ok, false);
});

const fileEntry = (filename, patch) => ({ filename, patch });
const candidatesOf = (count, prBody = 'b') => ({
  done: Array.from({ length: count }, (_, i) => ({
    number: 100 + i,
    title: 't',
    unticked: ['x'],
    mergedPrs: [{ number: 200 + i, title: 'p', ...cutBody(prBody) }],
  })),
  issuesForDuplicates: [],
});

test('diff evidence lists the changed files and a patch, and marks every cut', () => {
  const small = attachDiffs(candidatesOf(1), { 200: [fileEntry('a.mjs', '+one'), fileEntry('a.test.mjs', '+two')] });
  const pr1 = small.done[0].mergedPrs[0];
  assert.deepEqual(pr1.files, ['a.mjs', 'a.test.mjs']);
  assert.equal(pr1.filesOmitted, 0);
  assert.equal(pr1.diffAvailable, true);
  assert.equal(pr1.patchTruncated, false);
  assert.ok(pr1.patch.includes('a.test.mjs') && pr1.patch.includes('+two'));

  const big = attachDiffs(candidatesOf(1), { 200: [fileEntry('big.mjs', 'z'.repeat(PATCH_LIMIT * 2))] });
  const cut = big.done[0].mergedPrs[0];
  assert.equal(cut.patchTruncated, true);
  assert.match(cut.patch, /\[truncated, \d+ characters omitted\]$/);
  assert.ok(cut.patch.length < PATCH_LIMIT + 100);

  const many = attachDiffs(candidatesOf(1), { 200: Array.from({ length: MAX_FILES + 7 }, (_, i) => fileEntry(`f${i}`, '')) });
  assert.equal(many.done[0].mergedPrs[0].files.length, MAX_FILES);
  assert.equal(many.done[0].mergedPrs[0].filesOmitted, 7);

  const noPatch = attachDiffs(candidatesOf(1), { 200: [{ filename: 'img.png' }] }).done[0].mergedPrs[0];
  assert.match(noPatch.patch, /img\.png/);
});

test('a diff that could not be read is flagged unavailable, never read as empty', () => {
  const result = attachDiffs(candidatesOf(1), { 200: null });
  const pr1 = result.done[0].mergedPrs[0];
  assert.equal(pr1.diffAvailable, false);
  assert.equal(pr1.patch, '');
  assert.deepEqual(pr1.files, []);
  assert.equal(attachDiffs(candidatesOf(1), {}).done[0].mergedPrs[0].diffAvailable, false);
});

// The candidate list reaches the agent job as ONE step environment variable (GH_AW_DEFERRED_<hash>: ${{
// needs.prepare.outputs.candidates }}). Linux refuses a process whose single environment string is over 131,072
// bytes, so the budget is measured in UTF-8 bytes of the JSON, not in characters.
const bytes = (value) => Buffer.byteLength(JSON.stringify(value));
const pool = (count, titleLength = 20) =>
  Array.from({ length: count }, (_, i) => ({ number: i, title: 't'.repeat(titleLength), state: 'open', body: 'b'.repeat(400) }));
const diffsFor = (count, patch, files = 1) => {
  const diffs = {};
  for (let i = 0; i < count; i += 1) diffs[200 + i] = Array.from({ length: files }, (_, f) => fileEntry(`src/file-${f}.mjs`, patch));
  return diffs;
};
const worstPatch = '日本語😀"\n\\'.repeat(PATCH_LIMIT);

test('the byte budget leaves room under the 131,072-byte limit of one environment string', () => {
  assert.ok(MAX_CANDIDATE_BYTES <= 125_000);
  assert.ok(MAX_CANDIDATE_BYTES >= 100_000);
});

test('worst case: fifteen candidates with maximal multi-byte bodies and patches and a full pool stay under the byte budget', () => {
  const data = candidatesOf(15, '日本語😀'.repeat(PR_BODY_LIMIT));
  data.issuesForDuplicates = pool(150);
  const result = attachDiffs(data, diffsFor(15, worstPatch, 5));
  assert.ok(bytes(result) <= MAX_CANDIDATE_BYTES, `${bytes(result)} bytes`);
  assert.ok(Buffer.byteLength(JSON.stringify(data)) > MAX_CANDIDATE_BYTES);
});

test('things give way in order: patches first, then bodies, then file lists, then the last candidates', () => {
  // 1. Only the patches give way: bodies stay at the full limit.
  const light = candidatesOf(3, 'w'.repeat(5000));
  light.issuesForDuplicates = pool(150);
  const first = attachDiffs(light, diffsFor(3, 'p'.repeat(PATCH_LIMIT * 2)));
  assert.ok(first.done.every((c) => c.mergedPrs[0].body.length === 5000));
  assert.ok(first.done.some((c) => c.mergedPrs[0].patchTruncated));
  assert.deepEqual(first.omittedDone, []);

  // 2. Bodies give way when the skeleton alone is too large, and every body cut is marked with the true count.
  const heavy = candidatesOf(15, 'w'.repeat(PR_BODY_LIMIT));
  heavy.issuesForDuplicates = pool(100);
  const second = attachDiffs(heavy, diffsFor(15, 'p'));
  const prs = second.done.map((c) => c.mergedPrs[0]);
  assert.ok(prs.every((p) => p.bodyTruncated && p.body.length < PR_BODY_LIMIT));
  assert.ok(prs.every((p) => p.body.endsWith(`[truncated, ${p.bodyChars - p.body.indexOf('\n[truncated')} characters omitted]`)));
  assert.deepEqual(second.omittedDone, []);
  assert.ok(prs.every((p) => p.files.length === 1));

  // 3. File lists give way before candidates are dropped.
  const names = candidatesOf(15, 'b');
  names.issuesForDuplicates = pool(100, 30);
  const longNames = {};
  for (let i = 0; i < 15; i += 1) longNames[200 + i] = Array.from({ length: 50 }, (_, f) => fileEntry(`${'d'.repeat(180)}${f}.mjs`, ''));
  const third = attachDiffs(names, longNames);
  assert.ok(third.done.every((c) => c.mergedPrs[0].files.length < 50));
  assert.ok(third.done.every((c) => c.mergedPrs[0].filesOmitted > 0));
  assert.deepEqual(third.omittedDone, []);
  assert.ok(bytes(third) <= MAX_CANDIDATE_BYTES);

  // 4. Candidates are dropped last, from the end, and the list says which.
  const crowded = candidatesOf(15, 'w'.repeat(PR_BODY_LIMIT));
  crowded.issuesForDuplicates = pool(150, 256);
  const fourth = attachDiffs(crowded, diffsFor(15, 'p'));
  assert.ok(fourth.omittedDone.length > 0 && fourth.omittedDone.length < 15);
  assert.deepEqual(fourth.omittedDone, fourth.omittedDone.slice().sort((a, b) => a - b));
  assert.equal(fourth.omittedDone.at(-1), 114);
  assert.equal(fourth.done.length + fourth.omittedDone.length, 15);
  assert.ok(bytes(fourth) <= MAX_CANDIDATE_BYTES);
});

test('when even the pool alone is over the byte budget the result stays over and the guard note names the budget and the reason', () => {
  const data = candidatesOf(2);
  data.issuesForDuplicates = pool(150, 256).map((entry) => ({ ...entry, body: '日'.repeat(400) }));
  const result = attachDiffs(data, diffsFor(2, 'p'));
  assert.equal(result.done.length, 0);
  assert.deepEqual(result.omittedDone, [100, 101]);
  assert.ok(bytes(result) > MAX_CANDIDATE_BYTES);
  const note = guardNote(true, bytes(result), result.done.length);
  assert.match(note, /agent was not run/i);
  assert.match(note, new RegExp(String(MAX_CANDIDATE_BYTES)));
  assert.match(note, /duplicate list alone does not fit/i);
});

test('the guard note says why the agent was skipped, and claims the duplicate list alone only when no candidate is left', () => {
  assert.equal(guardNote(true, MAX_CANDIDATE_BYTES, 0), '');
  assert.equal(guardNote(false, MAX_CANDIDATE_BYTES + 5, 0), '');
  const pool = guardNote(true, MAX_CANDIDATE_BYTES + 5, 0);
  assert.match(pool, /agent was not run/i);
  assert.match(pool, new RegExp(String(MAX_CANDIDATE_BYTES + 5)));
  assert.match(pool, /bytes/);
  assert.match(pool, /duplicate list alone does not fit/i);
  const other = guardNote(true, MAX_CANDIDATE_BYTES + 5, 3);
  assert.match(other, /agent was not run/i);
  assert.doesNotMatch(other, /duplicate list alone/i);
  assert.match(other, /bug/i);
});

const multi = (count, prsPer, body = 'b') => ({
  done: Array.from({ length: count }, (_, i) => ({
    number: 100 + i,
    title: 't',
    unticked: ['x'],
    mergedPrs: Array.from({ length: prsPer }, (_, j) => ({ number: 1000 + i * 10 + j, title: 'p', ...cutBody(body) })),
  })),
  issuesForDuplicates: [],
});
const multiDiffs = (count, prsPer, patch) => {
  const diffs = {};
  for (let i = 0; i < count; i += 1) for (let j = 0; j < prsPer; j += 1) diffs[1000 + i * 10 + j] = [fileEntry('src/a.mjs', patch)];
  return diffs;
};
const prsOf = (result) => result.done.flatMap((c) => c.mergedPrs);
const poolOf = (count) => Array.from({ length: count }, (_, i) => ({ number: i, title: 't'.repeat(200), state: 'open', body: 'b'.repeat(400) }));

test('15 candidates with 2 merged pull requests each and long patches stay under the budget, with every cut marker counted', () => {
  const data = multi(15, 2, 'w'.repeat(1000));
  data.issuesForDuplicates = poolOf(66);
  const result = attachDiffs(data, multiDiffs(15, 2, 'p'.repeat(PATCH_LIMIT * 3)));
  assert.ok(bytes(result) <= MAX_CANDIDATE_BYTES, `${bytes(result)} bytes`);
  assert.ok(prsOf(result).every((p) => p.patchTruncated && /omitted\]$/.test(p.patch)));
});

test('the final size never exceeds the budget over a grid of candidates, pull requests, bodies and pool sizes', () => {
  for (const count of [1, 2, 5, 8, 12, 15]) {
    for (const prsPer of [1, 2, 3]) {
      for (const bodyLength of [500, 2000, 6000, 12_000]) {
        for (const poolSize of [66, 100, 130]) {
          const data = multi(count, prsPer, 'w'.repeat(bodyLength));
          data.issuesForDuplicates = poolOf(poolSize);
          const result = attachDiffs(data, multiDiffs(count, prsPer, 'p"\n'.repeat(PATCH_LIMIT)));
          const label = `${count}x${prsPer} body ${bodyLength} pool ${poolSize}`;
          assert.ok(bytes(result) <= MAX_CANDIDATE_BYTES, `${label}: ${bytes(result)} bytes`);
          assert.equal(result.done.length + result.omittedDone.length, count, label);
          const expectedOmitted = Array.from({ length: result.omittedDone.length }, (_, i) => 100 + count - result.omittedDone.length + i);
          assert.deepEqual(result.omittedDone, expectedOmitted, label);
          if (count === 1 && prsPer === 1 && poolSize <= 100) assert.deepEqual(result.omittedDone, [], label);
        }
      }
    }
  }
});

test('the patch budget is shared fairly and bodies give way before any patch falls below the floor', () => {
  const crowded = multi(15, 1, 'w'.repeat(12_000));
  crowded.issuesForDuplicates = poolOf(100);
  const fifteen = attachDiffs(crowded, multiDiffs(15, 1, 'p'.repeat(PATCH_LIMIT * 2)));
  assert.deepEqual(fifteen.omittedDone, []);
  assert.ok(prsOf(fifteen).every((p) => p.patch.length >= PATCH_FLOOR), prsOf(fifteen).map((p) => p.patch.length).join(','));
  const data = multi(12, 1, 'w'.repeat(12_000));
  data.issuesForDuplicates = poolOf(100);
  const result = attachDiffs(data, multiDiffs(12, 1, 'p'.repeat(PATCH_LIMIT * 2)));
  assert.deepEqual(result.omittedDone, []);
  const lengths = prsOf(result).map((p) => p.patch.length);
  assert.ok(lengths.every((length) => length >= PATCH_FLOOR), lengths.join(','));
  assert.ok(Math.max(...lengths) - Math.min(...lengths) < 200, lengths.join(','));
  assert.ok(prsOf(result).every((p) => p.body.length < 12_000));
});

test('bodies give way before file lists, and file lists before candidates (swapping the order fails this)', () => {
  const data = multi(4, 1, 'w'.repeat(12_000));
  data.issuesForDuplicates = poolOf(66);
  const diffs = {};
  for (let i = 0; i < 4; i += 1) diffs[1000 + i * 10] = Array.from({ length: 50 }, (_, f) => fileEntry(`${'d'.repeat(180)}${f}.mjs`, ''));
  const result = attachDiffs(data, diffs);
  assert.deepEqual(result.omittedDone, []);
  assert.ok(prsOf(result).every((p) => p.files.length === 50 && p.filesOmitted === 0));
  assert.ok(prsOf(result).every((p) => p.bodyTruncated && p.body.length < 12_000));
});

test('a body above the first limit is cut again from its true length, and the marker counts from bodyChars', () => {
  const data = multi(15, 1, 'w'.repeat(30_000));
  data.issuesForDuplicates = poolOf(100);
  const result = attachDiffs(data, multiDiffs(15, 1, 'p'));
  for (const p of prsOf(result)) {
    const at = p.body.indexOf('\n[truncated, ');
    assert.ok(at > 0 && at < 12_000);
    assert.equal(p.body.slice(at), `\n[truncated, ${30_000 - at} characters omitted]`);
    assert.equal(p.bodyChars, 30_000);
  }
});

test('no cut leaves half of an emoji: the body cut, the second body cut and the patch cut all drop a split pair', () => {
  const lone = /[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/;
  const first = cutBody(`a${'😀'.repeat(7000)}`);
  assert.equal(first.body.indexOf('\n[truncated, '), PR_BODY_LIMIT - 1);
  assert.doesNotMatch(first.body, lone);
  assert.match(first.body, new RegExp(`\\[truncated, ${first.bodyChars - (PR_BODY_LIMIT - 1)} characters omitted\\]$`));

  // 11,001 characters: below the first limit, so cutBody leaves it whole and only the second cut (at 6,000) acts.
  const short = multi(1, 1, `a${'😀'.repeat(5500)}`);
  short.issuesForDuplicates = poolOf(150);
  const second = prsOf(attachDiffs(short, multiDiffs(1, 1, 'p')))[0];
  assert.equal(second.bodyTruncated, true);
  assert.doesNotMatch(second.body, lone);

  const patched = attachDiffs(candidatesOf(1), { 200: [fileEntry('a', `x${'😀'.repeat(6000)}`)] });
  const patch = prsOf(patched)[0].patch;
  assert.equal(prsOf(patched)[0].patchTruncated, true);
  assert.doesNotMatch(patch, lone);
});

test('a completed closure for a done issue that was left out of the candidate list is refused', () => {
  const analysis = analyse(doneData());
  const ask = () => validateClosure({ issue: '20', class: 'completed', evidence: 'merged', criteria: '#60: two' }, analysis, OWNER, null);
  assert.equal(ask().ok, true);
  analysis.omittedDone = [20];
  const refused = ask();
  assert.equal(refused.ok, false);
  assert.match(refused.reason, /left out of the candidate list/);
});

test('the apply step recomputes the unjudged done issues: those cut for size and those beyond the fifteen sent to the agent', () => {
  const issues = Array.from({ length: 17 }, (_, i) => issue(100 + i, { body: doneBody }));
  const prs = Array.from({ length: 17 }, (_, i) => pr(300 + i, { state: 'MERGED', body: `Refs #${100 + i}` }));
  const analysis = analyse(ctx({ issues, prs }));
  assert.equal(analysis.candidates.done.length, 15);
  assert.deepEqual(unjudgedDone(analysis, [114]), [114, 115, 116]);
  analysis.omittedDone = unjudgedDone(analysis, []);
  const ask = (number) => validateClosure({ issue: String(number), class: 'completed', evidence: 'merged', criteria: `#${200 + number}: x` }, analysis, OWNER, null);
  assert.equal(ask(116).ok, false);
  assert.match(ask(116).reason, /left out of the candidate list/);
});

// The apply step decides from what it reads itself, so a failed read must fail closed (guardAnalysis).
const guardData = () => {
  const issues = Array.from({ length: 17 }, (_, i) => issue(100 + i, { body: doneBody }));
  const prs = Array.from({ length: 17 }, (_, i) => pr(300 + i, { state: 'MERGED', body: `Refs #${100 + i}` }));
  return analyse(ctx({ issues: [...issues, issue(30), issue(31)], prs }));
};
const readsFor = (analysis, nullFor = []) => {
  const diffs = {};
  for (const candidate of analysis.candidates.done) {
    for (const p of candidate.mergedPrs) diffs[p.number] = nullFor.includes(p.number) ? null : [fileEntry('a.mjs', '+x')];
  }
  return diffs;
};
const closure = (number) => ({ issue: String(number), class: 'completed', evidence: 'merged', criteria: `#${200 + number}: x` });
const decide = (analysis, items) =>
  decideClosures({ items, analysis, owner: OWNER, canonicals: { 30: { number: 30, authorLogin: OWNER, isPullRequest: false } }, dryRun: false, detection: 'success' });

test('apply: one unreadable diff refuses every completed closure, with a reason that says why', () => {
  const analysis = guardData();
  const guarded = guardAnalysis(analysis, readsFor(analysis, [305]));
  assert.deepEqual(guarded.unreadableDiffs, [305]);
  const actions = decide(guarded, [closure(100), closure(105)]);
  assert.deepEqual(actions.map((a) => a.action), ['rejected', 'rejected']);
  assert.ok(actions.every((a) => /could not be read/.test(a.reason)));
});

test('apply: with every read ok, an issue that was left out is refused and one that was shown is accepted', () => {
  const analysis = guardData();
  analysis.candidates.issuesForDuplicates = poolOf(150).map((entry) => ({ ...entry, title: 't'.repeat(256) }));
  const guarded = guardAnalysis(analysis, readsFor(analysis));
  assert.deepEqual(guarded.unreadableDiffs, []);
  assert.ok(guarded.omittedDone.includes(114) && guarded.omittedDone.includes(116));
  const refused = decide(guarded, [closure(116)]);
  assert.equal(refused[0].action, 'rejected');
  assert.match(refused[0].reason, /left out of the candidate list/);

  const small = guardData();
  const ok = guardAnalysis(small, readsFor(small));
  assert.deepEqual(ok.omittedDone, [115, 116]);
  assert.equal(decide(ok, [closure(100)])[0].action, 'close');
});

test('apply: a failed read blocks completed closures only, not the other kinds', () => {
  const analysis = guardData();
  const guarded = guardAnalysis(analysis, readsFor(analysis, [300]));
  const actions = decide(guarded, [closure(100), { issue: '31', class: 'duplicate', canonical: '30', evidence: 'same ask' }]);
  assert.deepEqual(actions.map((a) => a.action), ['rejected', 'close']);
});

test('apply: no diffs read means no completed closure was requested and nothing changes', () => {
  const analysis = guardData();
  assert.equal(guardAnalysis(analysis, undefined), analysis);
});

// planClosures is what apply calls: it takes the reader as a parameter, so these tests use a stub reader.
const plan = (analysis, items, readDiffs) =>
  planClosures({ items, analysis, readDiffs, owner: OWNER, canonicals: { 30: { number: 30, authorLogin: OWNER, isPullRequest: false } }, dryRun: false, detection: 'success' });
const stubReader = (diffsFor) => {
  const calls = [];
  const reader = (candidates) => {
    calls.push(candidates);
    return diffsFor();
  };
  reader.calls = calls;
  return reader;
};
const duplicate = { issue: '31', class: 'duplicate', canonical: '30', evidence: 'same ask' };

test('planClosures reads the diffs when a completed closure is requested, once and with the candidates, and not otherwise', () => {
  const analysis = guardData();
  const completed = stubReader(() => readsFor(analysis));
  assert.equal(plan(analysis, [closure(100), duplicate], completed)[0].action, 'close');
  assert.deepEqual(completed.calls, [analysis.candidates]);

  const other = stubReader(() => readsFor(analysis));
  assert.equal(plan(analysis, [duplicate], other)[0].action, 'close');
  assert.equal(plan(analysis, [], other).length, 0);
  assert.equal(other.calls.length, 0);
});

test('planClosures: a null read refuses every completed closure and leaves a duplicate alone', () => {
  const analysis = guardData();
  const actions = plan(analysis, [closure(100), closure(105), duplicate], stubReader(() => readsFor(analysis, [305])));
  assert.deepEqual(actions.map((a) => a.action), ['rejected', 'rejected', 'close']);
  assert.ok(actions.slice(0, 2).every((a) => /could not be read/.test(a.reason)));
});

test('planClosures: an issue omitted from the candidate list is refused and one that was shown is accepted', () => {
  const big = guardData();
  big.candidates.issuesForDuplicates = poolOf(150).map((entry) => ({ ...entry, title: 't'.repeat(256) }));
  const refused = plan(big, [closure(114)], stubReader(() => readsFor(big)));
  assert.equal(refused[0].action, 'rejected');
  assert.match(refused[0].reason, /left out of the candidate list/);
  assert.equal(plan(big, [closure(100)], stubReader(() => readsFor(big)))[0].action, 'close');
});

test('planClosures: the reader result decides, so replacing it with undefined fails this test', () => {
  const analysis = guardData();
  const unreadable = plan(analysis, [closure(100)], stubReader(() => readsFor(analysis, [300])));
  const readable = plan(analysis, [closure(100)], stubReader(() => readsFor(analysis)));
  assert.deepEqual([unreadable[0].action, readable[0].action], ['rejected', 'close']);
});

test('apply decides only through planClosures', () => {
  const source = readFileSync(new URL('../issue-housekeeping.mjs', import.meta.url), 'utf8');
  const apply = source.slice(source.indexOf('function apply('));
  assert.match(
    apply,
    /planClosures\(\{[^}]*readDiffs: \(candidates\) => readDiffs\(repository, candidates\)/,
    'apply must call planClosures with the real reader: readDiffs: (candidates) => readDiffs(repository, candidates)',
  );
  assert.doesNotMatch(apply, /decideClosures\(/, 'apply must decide only through planClosures');
});

test('the candidates reach the agent job as one step environment variable, which is why the budget is in bytes', () => {
  const lock = readFileSync(new URL('../../.github/workflows/issue-housekeeping.lock.yml', import.meta.url), 'utf8');
  // gh-aw 1.4 also resolves the candidates in the detection job, so count the variable per job, not per file.
  const perJob = new Map();
  let job = null;
  for (const line of lock.split('\n')) {
    const header = /^ {2}([a-z_0-9-]+):$/.exec(line);
    if (header) job = header[1];
    if (!line.includes('${{ needs.prepare.outputs.candidates }}')) continue;
    assert.match(line, /^\s+GH_AW_DEFERRED_[0-9A-F]+: /);
    perJob.set(job, (perJob.get(job) ?? 0) + 1);
  }
  assert.equal(perJob.get('agent'), 1, 'the agent job gets the candidates as exactly one step environment variable');
  for (const [name, count] of perJob) assert.equal(count, 1, `the ${name} job must get the candidates only once`);
});

test('a duplicate closure needs an older original that is an issue by the owner', () => {
  const analysis = analyse(ctx({ issues: [issue(30), issue(31)] }));
  const original = { number: 30, authorLogin: OWNER, isPullRequest: false };
  const ask = (extra, canonical = original) => validateClosure({ issue: '31', class: 'duplicate', canonical: '30', evidence: 'same ask', ...extra }, analysis, OWNER, canonical);
  const ok = ask({});
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.args, ['--reason', 'duplicate', '--duplicate-of', '30']);
  assert.match(ok.comment, /duplicate of #30/);
  assert.equal(ask({ canonical: '32' }, { ...original, number: 32 }).ok, false);
  assert.equal(ask({ canonical: '31' }, { ...original, number: 31 }).ok, false);
  assert.equal(ask({}, { ...original, authorLogin: 'someone' }).ok, false);
  assert.equal(ask({}, { ...original, isPullRequest: true }).ok, false);
  assert.equal(ask({}, null).ok, false);
  assert.equal(ask({ canonical: '' }).ok, false);
});

test('the class is fixed by the script and an unknown class is refused', () => {
  const analysis = analyse(ctx({ issues: [issue(30)] }));
  assert.equal(validateClosure({ issue: '30', class: 'not_planned', evidence: 'x' }, analysis, OWNER, null).ok, false);
});

test('agent text cannot ping people, inject markup or close another issue through a keyword', () => {
  const text = sanitizeText('ping @someone <img src=x> fixes #5 and closes #6\u0007');
  assert.ok(!text.includes('@someone'));
  assert.ok(!text.includes('<img'));
  assert.ok(!/fixes #5/i.test(text));
  assert.ok(!/closes #6/i.test(text));
  assert.equal(sanitizeText('x'.repeat(3000)).length, 2000);
});

test('epics, issues waiting for the owner and reopened issues can be closed in neither class', () => {
  const labelled = (number, name) => issue(number, { labels: [{ name }] });
  const data = ctx({
    issues: [issue(30), labelled(31, 'type:epic'), labelled(32, 'needs-human-decision'), issue(33), issue(40, { body: doneBody })],
    prs: [pr(60, { state: 'MERGED', body: 'Refs #40' })],
    reopened: [33],
  });
  const analysis = analyse(data);
  const original = { number: 30, authorLogin: OWNER, isPullRequest: false };
  for (const number of [31, 32, 33]) {
    const result = validateClosure({ issue: String(number), class: 'duplicate', canonical: '30', evidence: 'same' }, analysis, OWNER, original);
    assert.equal(result.ok, false, `#${number}`);
  }
  assert.deepEqual(analysis.candidates.issuesForDuplicates.map((i) => i.number), [30, 40]);
  const reopenedDone = analyse({ ...data, reopened: [40] });
  assert.equal(reopenedDone.candidates.done.length, 0);
  assert.equal(validateClosure({ issue: '40', class: 'completed', evidence: 'x', criteria: 'a' }, reopenedDone, OWNER, null).ok, false);
});

const planFor = (extra = {}) => {
  const analysis = analyse(ctx({ issues: [issue(30), issue(31), issue(32), issue(40, { body: doneBody })], prs: [pr(60, { state: 'MERGED', body: 'Refs #40' })] }));
  const items = [
    { issue: '31', class: 'duplicate', canonical: '30', evidence: 'same' },
    { issue: '32', class: 'duplicate', canonical: '30', evidence: 'same' },
    { issue: '40', class: 'completed', evidence: 'merged', criteria: '#60: two is met' },
  ];
  const canonicals = { 30: { number: 30, authorLogin: OWNER, isPullRequest: false } };
  return decideClosures({ items, analysis, owner: OWNER, canonicals, dryRun: false, detection: 'success', ...extra });
};

test('closures need the clean threat-detection verdict and nothing else will do', () => {
  assert.deepEqual(planFor().map((a) => a.action), ['close', 'rejected', 'close']);
  for (const detection of ['warning', 'failure', 'skipped', '', undefined, ' ', 'SUCCESS', 'success-ish']) {
    const actions = planFor({ detection });
    assert.equal(actions.length, 3);
    assert.ok(actions.every((a) => a.action === 'rejected'), String(detection));
  }
  assert.deepEqual(planFor({ detection: ' success\n' }).map((a) => a.action), ['close', 'rejected', 'close']);
});

test('only one closure per class is planned, and a dry run plans none to execute', () => {
  const live = planFor();
  assert.match(live[1].reason, /only one duplicate/);
  assert.deepEqual(live.filter((a) => a.action === 'close').map((a) => a.issue), [31, 40]);
  const dry = planFor({ dryRun: true });
  assert.deepEqual(dry.map((a) => a.action), ['would-close', 'rejected', 'would-close']);
  assert.ok(!dry.some((a) => a.action === 'close'));
});

test('the events filter keeps its jq interpolation and the output lines are parsed into reopened and claim time', () => {
  assert.ok(EVENTS_JQ.includes(String.raw`"\(.event) \(.created_at)"`), 'a plain template literal would drop the backslashes');
  assert.ok(EVENTS_JQ.includes('status:in-progress'));
  assert.equal(eventsPath('o/r', 7), 'repos/o/r/issues/7/events?per_page=100');
  assert.deepEqual(parseEventLines(''), { reopened: false, claimedAt: null });
  assert.deepEqual(parseEventLines('labeled 2026-12-05T10:00:00Z\nlabeled 2026-12-06T10:00:00Z\n'), { reopened: false, claimedAt: '2026-12-06T10:00:00Z' });
  assert.deepEqual(parseEventLines('reopened 2026-12-05T10:00:00Z\r\n'), { reopened: true, claimedAt: null });
  // What jq printed before the fix, with no interpolation: it must not read as an event.
  assert.deepEqual(parseEventLines('(.event) (.created_at)'), { reopened: false, claimedAt: null });
});

test('workflow shape: the compiled housekeeping lock has no step that can open an issue without the marker', () => {
  const root = new URL('../../.github/workflows/', import.meta.url);
  const md = readFileSync(new URL('issue-housekeeping.md', root), 'utf8');
  const lock = readFileSync(new URL('issue-housekeeping.lock.yml', root), 'utf8');
  assert.match(md, /report-failed-jobs: false/);
  assert.match(md, /report-as-issue: false/);
  assert.equal(lock.includes('Report failed jobs'), false);
  assert.equal(lock.includes('Log detection run'), false);
  const conclusion = lock.slice(lock.indexOf('\n  conclusion:'), lock.indexOf('\n  detection:'));
  assert.doesNotMatch(conclusion, /issues: write/);
});

// ---- Claim sweep (issue #482): status:in-progress on closed issues ----
// Each test names the hand mutant it is meant to kill.

const CLAIM = 'status:in-progress';
const CLOSED_AT = '2026-12-10T10:00:00Z';
const BEFORE = '2026-12-09T10:00:00Z';
const AFTER = '2026-12-11T10:00:00Z';

const httpError = (status, text = '') => Object.assign(new Error(`gh failed ${status}`), { stderr: `${text}\ngh: Something (HTTP ${status})\n` });

// A fake GitHub: `specs` per issue number. The api has no comment method and records every call.
function world(specs, { listFails = false } = {}) {
  const state = new Map(Object.entries(specs).map(([number, spec]) => [Number(number), {
    state: 'CLOSED',
    user: OWNER,
    labels: [CLAIM],
    pull_request: false,
    events: `labeled ${BEFORE}\nclosed ${CLOSED_AT}\n`,
    ...spec,
  }]));
  const calls = [];
  const api = {
    calls,
    listClosedClaimed() {
      calls.push(['list']);
      if (listFails) throw httpError(500);
      return [...state].filter(([, s]) => s.labels.includes(CLAIM)).map(([number, s]) => ({ number, state: s.state, user: s.user, labels: [...s.labels], pull_request: s.pull_request }));
    },
    getIssue(number) {
      calls.push(['get', number]);
      const s = state.get(number);
      return { number, state: s.state, user: s.user, labels: [...s.labels], pull_request: s.pull_request };
    },
    events(number) {
      calls.push(['events', number]);
      return state.get(number).events;
    },
    removeLabel(number) {
      calls.push(['remove', number]);
      const s = state.get(number);
      if (s.removeError) {
        if (s.goneOnError) s.labels = s.labels.filter((l) => l !== CLAIM);
        throw s.removeError;
      }
      s.labels = s.labels.filter((l) => l !== CLAIM);
    },
  };
  return { api, calls, state };
}
const writes = (calls) => calls.filter(([kind]) => kind === 'remove');

function claimsCommandOutput(w, dryRun, extra = {}) {
  const lines = [];
  const files = {};
  const outcome = claimsCommand({ api: w.api, owner: OWNER, dryRun, dryNote: 'test', writeFile: (name, text) => { files[name] = text; }, log: (line) => lines.push(line), ...extra });
  return { ...outcome, lines, files };
}

test('claim sweep 1: a closed owner issue claimed before its close loses only the claim label (live) or would (dry)', () => {
  const live = world({ 221: { labels: [CLAIM, 'status:blocked'] } });
  const result = runClaimSweep({ api: live.api, owner: OWNER, dryRun: false });
  assert.deepEqual(result.removed, [221]);
  assert.deepEqual(live.state.get(221).labels, ['status:blocked']);
  const dry = world({ 221: {} });
  const dryResult = runClaimSweep({ api: dry.api, owner: OWNER, dryRun: true });
  assert.deepEqual(dryResult.wouldRemove, [221]);
  assert.equal(writes(dry.calls).length, 0, 'mutant: dry comparison inverted');
});

test('claim sweep 2-6: skips for another author, absent label, open, pull request, both state spellings', () => {
  const w = world({ 1: { user: 'someone' }, 2: { labels: [] }, 3: { state: 'OPEN' }, 4: { pull_request: true }, 5: { state: 'closed' }, 6: { state: 'CLOSED' } });
  // Issue 2 reaches the decision with the label gone (the list is stale); the others come straight from the list.
  const stale = { ...w.api, listClosedClaimed: () => [1, 2, 3, 4, 5, 6].map((n) => ({ ...w.api.getIssue(n), labels: [CLAIM] })) };
  const result = runClaimSweep({ api: stale, owner: OWNER, dryRun: false });
  assert.deepEqual(result.skipped, [
    { number: 1, reason: "not the owner's" },
    { number: 2, reason: 'label absent' },
    { number: 3, reason: 'open' },
    { number: 4, reason: 'pull request' },
  ]);
  assert.deepEqual(result.removed, [5, 6], 'mutant: only one spelling of closed accepted');
  assert.deepEqual(writes(w.calls).map(([, n]) => n), [5, 6], 'mutants: author check, presence check or re-read removed');
});

test('claim sweep 7: held when labelled after the last close, a tie is removed, no close event is skipped', () => {
  const decide = (claimedAt, closedAt) => claimDecision({ issue: { number: 1, state: 'CLOSED', user: OWNER, labels: [CLAIM], pull_request: false }, claimedAt, closedAt, owner: OWNER });
  assert.deepEqual(decide(AFTER, CLOSED_AT), { skip: 'held' });
  assert.deepEqual(decide(CLOSED_AT, CLOSED_AT), { remove: true }, 'mutant: >= instead of >');
  assert.deepEqual(decide(BEFORE, CLOSED_AT), { remove: true });
  assert.deepEqual(decide(BEFORE, null), { skip: 'close time unknown' }, 'mutant: missing close time treated as removable');
  const w = world({ 1: { events: `closed ${CLOSED_AT}\nlabeled ${AFTER}\n` }, 2: { events: `labeled ${BEFORE}\n` } });
  const result = runClaimSweep({ api: w.api, owner: OWNER, dryRun: false });
  assert.deepEqual(result.held, [1]);
  assert.deepEqual(result.skipped, [{ number: 2, reason: 'close time unknown' }]);
  assert.equal(writes(w.calls).length, 0, 'mutant: held rule bypassed');
});

test('claim sweep 8: a failed removal with the label gone is already absent, with the label still there it is failed and the next goes on', () => {
  const w = world({
    1: { removeError: httpError(404), goneOnError: true },
    2: { removeError: httpError(422), goneOnError: true },
    3: { removeError: httpError(500) },
    4: {},
  });
  const result = runClaimSweep({ api: w.api, owner: OWNER, dryRun: false });
  assert.deepEqual(result.failed, [{ number: 3, class: 'HTTP 500' }], 'mutant: any error counted as failed, or as success');
  assert.deepEqual(result.skipped.map((s) => [s.number, s.reason]), [[1, 'already absent'], [2, 'already absent']]);
  assert.deepEqual(result.removed, [4]);
});

test('claim sweep 9: a rate limit stops the writes, defers the rest and gives one error line', () => {
  const rate = httpError(403, 'API rate limit exceeded for user');
  const w = world({ 1: {}, 2: { removeError: rate }, 3: {}, 4: {} });
  const out = claimsCommandOutput(w, false);
  assert.equal(out.result.status, 'stopped (rate-limited)');
  assert.deepEqual(out.result.removed, [1]);
  assert.deepEqual(out.result.deferred, [2, 3, 4]);
  assert.deepEqual(writes(w.calls).map(([, n]) => n), [1, 2], 'no write after the rate limit');
  assert.equal(out.lines.filter((l) => l.startsWith('::error::')).length, 1);
});

test('claim sweep 9c: a rate limit on the re-read or on the events read stops the writes too', () => {
  const rate = httpError(403, 'API rate limit exceeded for user');
  for (const [name, patch] of [['re-read', 'getIssue'], ['events read', 'events']]) {
    const w = world({ 1: {}, 2: {}, 3: {} });
    const original = w.api[patch].bind(w.api);
    w.api[patch] = (number) => {
      if (number === 2) throw rate;
      return original(number);
    };
    const out = claimsCommandOutput(w, false);
    assert.equal(out.result.status, 'stopped (rate-limited)', name);
    assert.deepEqual(out.result.removed, [1], name);
    assert.deepEqual(out.result.deferred, [2, 3], name);
    assert.deepEqual(writes(w.calls).map(([, n]) => n), [1], `${name}: no write after the rate limit (mutant: a read failure is a plain failure)`);
    assert.equal(out.lines.filter((l) => l.startsWith('::error::')).length, 1, name);
  }
});

test('claim sweep 9b: classifyGhError reads the HTTP status and the rate limit from stderr', () => {
  assert.deepEqual(classifyGhError(httpError(404)), { status: 404, rateLimited: false });
  assert.deepEqual(classifyGhError(httpError(422)), { status: 422, rateLimited: false });
  assert.deepEqual(classifyGhError(httpError(429)), { status: 429, rateLimited: true });
  assert.deepEqual(classifyGhError(httpError(403, 'You have exceeded a secondary rate limit')), { status: 403, rateLimited: true });
  assert.deepEqual(classifyGhError(httpError(403, 'Resource not accessible by integration')), { status: 403, rateLimited: false }, 'mutant: any 403 is a rate limit');
  assert.deepEqual(classifyGhError(Object.assign(new Error('x'), { stderr: 'boom' })), { status: null, rateLimited: false });
  assert.deepEqual(classifyGhError(new Error('x')), { status: null, rateLimited: false }, 'no stderr at all');
  assert.deepEqual(classifyGhError(Object.assign(new Error('HTTP 429'), { stderr: '' })), { status: null, rateLimited: false }, 'mutant: the message is read instead of stderr');
});

test('claim sweep 10: one failure in three leaves the others removed, annotates #2 and exits 0', () => {
  const w = world({ 1: {}, 2: { removeError: httpError(500) }, 3: {} });
  const out = claimsCommandOutput(w, false);
  assert.deepEqual(out.result.removed, [1, 3]);
  assert.equal(out.result.failed.length, 1);
  assert.deepEqual(out.lines.filter((l) => l.startsWith('::error::')), ['::error::claim sweep: #2 failed (HTTP 500)']);
  assert.equal(out.exitCode, 0, 'mutant: exit 1 would skip the agent');
});

test('claim sweep 11: a list failure writes nothing, says so and exits 0', () => {
  const w = world({ 1: {} }, { listFails: true });
  const out = claimsCommandOutput(w, false);
  assert.equal(out.result.status, 'stopped (list failed)');
  assert.equal(writes(w.calls).length, 0);
  assert.equal(out.lines.filter((l) => l.startsWith('::error::')).length, 1);
  assert.equal(out.exitCode, 0, 'mutant: exit 1');
});

test('claim sweep 12: the cap counts removal attempts in ascending order, held and skipped do not count, a failed attempt does', () => {
  const specs = {};
  for (let n = 1; n <= 51; n += 1) specs[n] = {};
  const result = runClaimSweep({ api: world(specs).api, owner: OWNER, dryRun: false });
  assert.equal(CLAIM_SWEEP_CAP, 50, 'mutant: cap 25');
  assert.equal(result.removed.length, 50, 'mutant: <= instead of <');
  assert.deepEqual(result.removed.slice(0, 2), [1, 2], 'mutant: descending order');
  assert.deepEqual(result.deferred, [51]);
  assert.match(claimSweepSummary(result, 'x'), /deferred issues: #51/);
  const dryResult = runClaimSweep({ api: world(specs).api, owner: OWNER, dryRun: true });
  assert.deepEqual(dryResult.wouldRemove, result.removed, 'dry predicts the same 50');

  const mixed = {};
  for (let n = 1; n <= 55; n += 1) mixed[n] = n <= 3 ? { events: `closed ${CLOSED_AT}\nlabeled ${AFTER}\n` } : n <= 5 ? { user: 'someone' } : {};
  const m = runClaimSweep({ api: world(mixed).api, owner: OWNER, dryRun: false });
  assert.deepEqual([m.held.length, m.skipped.length, m.removed.length, m.deferred], [3, 2, 50, []], 'mutant: held counted against the cap');

  const failing = {};
  for (let n = 1; n <= 51; n += 1) failing[n] = n === 1 ? { removeError: httpError(500) } : {};
  const f = runClaimSweep({ api: world(failing).api, owner: OWNER, dryRun: false });
  assert.deepEqual([f.failed.length, f.removed.length, f.deferred], [1, 49, [51]], 'a failed attempt consumes the cap');
});

test('claim sweep 13: the output has the header, one line per issue, totals, deferred line and numbers only', () => {
  const w = world({ 1: {}, 2: { events: `closed ${CLOSED_AT}\nlabeled ${AFTER}\n` }, 3: { state: 'OPEN' } });
  const dry = claimsCommandOutput(w, true);
  assert.match(dry.files['summary.md'], /^## Claim labels on closed issues \(dry run\)/);
  assert.match(dry.files['summary.md'], /#1: would remove status:in-progress/);
  assert.match(dry.files['summary.md'], /#2: held/);
  assert.match(dry.files['summary.md'], /#3: skipped \(open\)/);
  assert.match(dry.files['summary.md'], /found 3, cap 50, would remove 1, deferred 0, held 1, skipped 1, failed 0/);
  assert.match(dry.files['summary.md'], /deferred issues: none/);
  const json = JSON.parse(dry.files['claims.json']);
  assert.deepEqual(Object.keys(json), ['dryRun', 'status', 'found', 'cap', 'wouldRemove', 'deferred', 'held', 'skipped', 'failed']);
  assert.doesNotMatch(dry.files['claims.json'] + dry.files['summary.md'], /"?(title|body)"?:/);
  const live = claimsCommandOutput(world({ 1: {} }), false);
  assert.match(live.files['summary.md'], /^## Claim labels on closed issues \(live\)/);
  assert.match(live.files['summary.md'], /#1: removed status:in-progress/);
  assert.ok('removed' in JSON.parse(live.files['claims.json']));
  assert.ok(!live.files['summary.md'].includes('would remove'), 'mutant: dry comparison inverted');
});

test('claim sweep 14: the only write is a DELETE of one label and other labels stay', () => {
  const calls = [];
  const api = claimApi('o/r', (args) => {
    calls.push(args);
    return '';
  });
  api.removeLabel(7);
  assert.deepEqual(calls, [['api', '--method', 'DELETE', 'repos/o/r/issues/7/labels/status%3Ain-progress']], 'mutants: startsWith status, or a set-replace of the labels');
  const w = world({ 1: { labels: [CLAIM, 'status:blocked', 'area:ci'] } });
  runClaimSweep({ api: w.api, owner: OWNER, dryRun: false });
  assert.deepEqual(w.state.get(1).labels, ['status:blocked', 'area:ci']);
});

test('claim sweep 15 and 16: the list URL and the re-read projection', () => {
  const calls = [];
  const api = claimApi('o/r', (args) => {
    calls.push(args);
    if (args.includes('--slurp')) {
      return JSON.stringify([[
        { number: 5, state: 'closed', user: { login: 'owner' }, labels: [{ name: CLAIM }], title: 'secret', body: 'secret' },
        { number: 6, state: 'closed', user: { login: 'owner' }, labels: [{ name: CLAIM }], pull_request: {} },
      ], [{ number: 7, state: 'closed', user: { login: 'owner' }, labels: [{ name: CLAIM }] }]]);
    }
    return '{}';
  });
  const listed = api.listClosedClaimed('owner');
  assert.deepEqual(listed.map((i) => i.number), [5, 7], 'mutant: pull request filter removed');
  assert.deepEqual(Object.keys(listed[0]).sort(), ['labels', 'number', 'pull_request', 'state', 'user']);
  const url = calls[0].at(-1);
  assert.ok(calls[0].includes('--paginate') && calls[0].includes('--slurp'));
  assert.ok(url.includes('state=closed') && url.includes('creator=owner') && url.includes('per_page=100') && url.includes('labels=status%3Ain-progress'), 'mutants: creator missing, state=all');
  api.getIssue(5);
  const read = calls.at(-1);
  const jq = read[read.indexOf('--jq') + 1];
  assert.ok(jq && !/\bbody\b|\btitle\b/.test(jq), 'mutant: full object requested');
});

test('claim sweep 17: closed events are read, the claim time never comes from one', () => {
  assert.ok(EVENTS_JQ.includes('.event=="closed"'));
  assert.ok(EVENTS_JQ.includes(String.raw`"\(.event) \(.created_at)"`));
  const out = `labeled ${BEFORE}\nclosed ${CLOSED_AT}\nreopened 2026-12-10T11:00:00Z\nclosed ${AFTER}\n`;
  assert.equal(lastClosedAt(out), AFTER);
  assert.equal(lastClosedAt('labeled x\n'), null);
  assert.deepEqual(parseEventLines(out), { reopened: true, claimedAt: BEFORE }, 'mutant: claimedAt taken from a closed line');
  assert.deepEqual(parseEventLines(`closed ${AFTER}\n`), { reopened: false, claimedAt: null }, 'mutant: claimedAt taken from a closed line');
});

test('claim sweep 18: planClaimAfterClose follows the close outcome and both switches', () => {
  const plan = (action, { labels = [CLAIM], closure = false, sweep = false } = {}) => planClaimAfterClose({ entry: { action, issue: 9 }, collectedLabels: labels, closureDryRun: closure, claimSweepDryRun: sweep });
  assert.deepEqual(plan('closed'), { claim: 'remove' });
  assert.deepEqual(plan('closed', { sweep: true }), { claim: 'would-remove' }, 'mutant: removal following only the closure switch');
  assert.deepEqual(plan('closed', { closure: true }), { claim: 'would-remove' });
  assert.deepEqual(plan('would-close', { closure: true, sweep: true }), { claim: 'would-remove' });
  assert.equal(plan('failed'), null, 'mutant: removal after a failed close');
  assert.equal(plan('rejected'), null);
  assert.equal(plan('closed', { labels: ['area:ci'] }), null, 'mutant: label check dropped');
});

// The source pins below read code, not comments: text in a comment must not satisfy them. No string literal in
// the sliced functions contains a double slash, so stripping from `//` to the end of the line is safe (checked here).
const codeOnly = (text) => {
  const code = text.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/.*$/gm, '');
  assert.ok(!/['"`][^'"`\n]*\/\/[^'"`\n]*['"`]/.test(text), 'a string literal with a double slash would make the comment stripping unsafe');
  return code;
};
const sourceOf = () => readFileSync(new URL('../issue-housekeeping.mjs', import.meta.url), 'utf8');
const occurrences = (text, part) => text.split(part).length - 1;

test('claim sweep 18b: apply plans the claim after the close and reads no events', () => {
  const source = sourceOf();
  const apply = codeOnly(source.slice(source.indexOf('function apply(')));
  const closeAt = apply.indexOf("'issue', 'close'");
  assert.ok(closeAt >= 0, 'the close call is still in apply');
  assert.equal(occurrences(apply, 'planClaimAfterClose('), 1, 'mutant: a second, commented or dead call');
  assert.ok(apply.indexOf('planClaimAfterClose(') > closeAt, 'mutant: order swapped');
  assert.ok(apply.includes('planClaimAfterClose({ entry: outcome,'), 'mutant: the planned entry instead of the close outcome');
  assert.match(apply, /removeClaimIfClosed\(\{[^}]*seenBeforeClose: true/);
  assert.doesNotMatch(apply, /\.events\(|EVENTS_JQ|lastClosedAt\(/, 'mutant: events read on the apply path');
  assert.doesNotMatch(apply, /decideClosures\(/);
});

test('claim sweep 22: apply and the claims command are switched by the sweep switch only', () => {
  const source = sourceOf();
  const apply = codeOnly(source.slice(source.indexOf('function apply(')));
  assert.equal(occurrences(apply, 'const claimSweepDryRun = '), 1);
  assert.ok(apply.includes('const claimSweepDryRun = claimSweepDryRunFromEnv();'), 'mutant: apply reads the closure switch for the sweep');
  assert.match(apply, /planClaimAfterClose\(\{[^}]*closureDryRun: dryRun, claimSweepDryRun \}\)/);
  const claims = codeOnly(source.slice(source.indexOf('function claims('), source.indexOf('// Pure: what to do with the claim label')));
  assert.ok(claims.includes('claimSweepDryRunFromEnv()'));
  assert.ok(claims.includes('const dryRun = claimSweepDryRunFromEnv();'));
  assert.ok(!claims.includes('dryRunFromEnv()'), 'mutant: claims reads the closure switch');
  assert.equal(occurrences(claims, 'process.exitCode'), 1, 'mutant: a second exit code');
  assert.match(claims, /^\s*process\.exitCode = claimsCommand\(.*\)\.exitCode;\s*$/m, 'mutant: a fallback exit code of 1, or more code on the line');
});

test('claim sweep 19: seenBeforeClose makes no events call and skips the held check', () => {
  const w = world({ 1: { events: `closed ${CLOSED_AT}\nlabeled ${AFTER}\n` } });
  const result = removeClaimIfClosed({ api: w.api, number: 1, owner: OWNER, dryRun: false, seenBeforeClose: true });
  assert.equal(result.outcome, 'removed');
  assert.ok(!w.calls.some(([kind]) => kind === 'events'), 'mutant: held check on the apply path');
  const reopened = world({ 2: { state: 'OPEN' } });
  assert.equal(removeClaimIfClosed({ api: reopened.api, number: 2, owner: OWNER, dryRun: false, seenBeforeClose: true }).reason, 'open');
});

test('claim sweep 21: the sweep switch has its own env names and the fail-safe rule', () => {
  const run = (env) => {
    const saved = { ...process.env };
    for (const key of ['EVENT_NAME', 'INPUT_CLAIM_SWEEP_DRY_RUN', 'VAR_CLAIM_SWEEP_DRY_RUN', 'INPUT_DRY_RUN', 'VAR_DRY_RUN']) delete process.env[key];
    Object.assign(process.env, env);
    try {
      return claimSweepDryRunFromEnv();
    } finally {
      for (const key of Object.keys(process.env)) if (!(key in saved)) delete process.env[key];
      Object.assign(process.env, saved);
    }
  };
  assert.equal(run({ EVENT_NAME: 'schedule' }), true);
  assert.equal(run({ EVENT_NAME: 'schedule', VAR_CLAIM_SWEEP_DRY_RUN: 'false' }), false);
  assert.equal(run({ EVENT_NAME: 'schedule', VAR_CLAIM_SWEEP_DRY_RUN: 'true', VAR_DRY_RUN: 'false' }), true, 'the closure variable does not count');
  assert.equal(run({ EVENT_NAME: 'workflow_dispatch', INPUT_CLAIM_SWEEP_DRY_RUN: 'false', INPUT_DRY_RUN: 'true' }), false);
  assert.equal(run({ EVENT_NAME: 'workflow_dispatch', INPUT_CLAIM_SWEEP_DRY_RUN: 'true', INPUT_DRY_RUN: 'false', VAR_CLAIM_SWEEP_DRY_RUN: 'false' }), true);
  assert.equal(run({ EVENT_NAME: 'workflow_dispatch', INPUT_CLAIM_SWEEP_DRY_RUN: 'TRUE' }), true, 'mutant: unblock rule === true');
  assert.equal(run({ EVENT_NAME: 'workflow_dispatch', INPUT_CLAIM_SWEEP_DRY_RUN: 'FALSE' }), true);
});

test('planClaimSweep lists the candidates in ascending order once', () => {
  assert.deepEqual(planClaimSweep({ found: [{ number: 9 }, { number: 2 }, { number: 9 }, { number: 5 }] }), [2, 5, 9]);
});

// ---- Workflow shape: the claims job and the claim-sweep wiring ----

const workflowSources = () => {
  const root = new URL('../../.github/workflows/', import.meta.url);
  return { md: readFileSync(new URL('issue-housekeeping.md', root), 'utf8'), lock: readFileSync(new URL('issue-housekeeping.lock.yml', root), 'utf8') };
};
const KILL_SWITCH = "github.event_name == 'workflow_dispatch' || vars.ISSUE_MANAGEMENT_ENABLED == 'true'";
const slice = (text, from, to) => {
  const start = text.indexOf(from);
  assert.ok(start >= 0, `${from} is missing`);
  const end = text.indexOf(to, start + 1);
  assert.ok(end > start, `${to} is missing after ${from}`);
  return text.slice(start, end);
};

test('workflow shape: the claims job has exact permissions, the kill switch and only the sweep env', () => {
  const { md, lock } = workflowSources();
  const frontmatter = md.split('\n---\n')[0];
  const mdJob = slice(frontmatter, '\n  claims:', '\n  agent:');
  const lockJob = slice(lock, '\n  claims:', '\n  conclusion:');
  for (const [name, job] of [['source', mdJob], ['lock', lockJob]]) {
    // The compiler appends a comment to the issues line; nothing else may follow the two permissions.
    assert.match(job, /permissions:\n\s+contents: read\n\s+issues: write(?: #[^\n]*)?\n\s+(?!\S+: (?:read|write))/, `${name}: exact permissions`);
    assert.doesNotMatch(job, /id-token|pull-requests|actions: /, name);
    assert.match(job, /continue-on-error: true/, `${name}: mutant continue-on-error dropped`);
    assert.ok(job.includes(`if: ${KILL_SWITCH}`), `${name}: if equals the workflow kill switch (mutant: narrowed)`);
    assert.match(job, /INPUT_CLAIM_SWEEP_DRY_RUN: \$\{\{ inputs\.claim_sweep_dry_run \}\}/);
    assert.match(job, /VAR_CLAIM_SWEEP_DRY_RUN: \$\{\{ vars\.ISSUE_CLAIM_SWEEP_DRY_RUN \}\}/);
    assert.doesNotMatch(job, /INPUT_DRY_RUN|VAR_DRY_RUN|inputs\.dry_run|ISSUE_HOUSEKEEPING_DRY_RUN/, `${name}: mutant inputs.dry_run wired`);
    assert.match(job, /persist-credentials: false/);
    assert.match(job, /issue-housekeeping-claims/);
    // The upload must not fail the job either: nothing but a crash of the command itself may fail claims.
    assert.match(job.slice(job.indexOf('name: Keep the sweep result')), /continue-on-error: true/, `${name}: mutant upload step can fail the job`);
  }
  assert.ok(frontmatter.includes(`\nif: ${KILL_SWITCH}\n`), 'the workflow-level if is the one the claims job copies');
  assert.ok(lock.indexOf('\n  agent:') < lock.indexOf('\n  claims:') && lock.indexOf('\n  claims:') < lock.indexOf('\n  conclusion:'));
});

test('workflow shape: the compiler makes the agent need claims, and serialization survives the new input', () => {
  const { md, lock } = workflowSources();
  const agent = slice(lock, '\n  agent:', '\n  claims:');
  assert.match(agent, /needs:\n\s+- activation\n\s+- claims\n\s+- prepare\n/, 'agent needs exactly activation, claims, prepare');
  const header = lock.slice(0, lock.indexOf('\njobs:'));
  assert.match(header, /concurrency:\n\s+group: "gh-aw-\$\{\{ github\.workflow \}\}"\n\s+queue: max/, 'mutant: an issues word in an input description');
  assert.match(agent, /group: "gh-aw-copilot-\$\{\{ github\.workflow \}\}"/);
  const onSection = md.slice(md.indexOf('\non:'), md.indexOf('\nif:'));
  const input = /claim_sweep_dry_run:\n\s+description: "([^"]*)"\n\s+type: boolean\n\s+default: true/.exec(onSection);
  assert.ok(input, 'claim_sweep_dry_run is a boolean input that defaults to true');
  assert.doesNotMatch(input[1], /issues|pull_request/);
  assert.equal(input[1], 'Remove the claim label only when false. Independent of dry_run, which governs closures.');
});

test('workflow shape: the closure job wires the two claim-sweep values in source and lock', () => {
  const { md, lock } = workflowSources();
  const lockJob = slice(lock, '\n  housekeeping_close_issue:', '\n  prepare:');
  for (const [name, text] of [['source', md], ['lock', lockJob]]) {
    assert.match(text, /INPUT_CLAIM_SWEEP_DRY_RUN: \$\{\{ inputs\.claim_sweep_dry_run \}\}/, `${name}: mutant wire missing`);
    assert.match(text, /VAR_CLAIM_SWEEP_DRY_RUN: \$\{\{ vars\.ISSUE_CLAIM_SWEEP_DRY_RUN \}\}/, `${name}: mutant wire missing`);
  }
});
