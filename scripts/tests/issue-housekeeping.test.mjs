import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';

import {
  MARKER,
  MAX_FILES,
  MAX_OUTPUT_CHARS,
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
  sanitizeText,
  validateClosure,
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

test('fifteen candidates with maximal bodies and diffs stay under the size guard, and the patches give way first', () => {
  const diffs = {};
  for (let i = 0; i < 15; i += 1) diffs[200 + i] = [fileEntry('x.mjs', 'q"\n'.repeat(PATCH_LIMIT))];
  const data = candidatesOf(15, 'w'.repeat(PR_BODY_LIMIT * 2));
  data.issuesForDuplicates = Array.from({ length: 150 }, (_, i) => ({ number: i, title: 't'.repeat(100), state: 'open', body: 'b'.repeat(400) }));
  const result = attachDiffs(data, diffs);
  assert.ok(JSON.stringify(result).length < MAX_OUTPUT_CHARS);
  const prs = result.done.map((c) => c.mergedPrs[0]);
  assert.ok(prs.some((p) => p.patchTruncated && /omitted\]$/.test(p.patch)));
  assert.ok(prs.every((p) => p.files.length === 1));
});

test('the guard note says why the agent was skipped instead of skipping silently', () => {
  assert.equal(guardNote(true, MAX_OUTPUT_CHARS - 1), '');
  assert.equal(guardNote(false, MAX_OUTPUT_CHARS + 5), '');
  const note = guardNote(true, MAX_OUTPUT_CHARS + 5);
  assert.match(note, /agent was not run/i);
  assert.match(note, new RegExp(String(MAX_OUTPUT_CHARS + 5)));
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
