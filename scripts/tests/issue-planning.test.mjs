import assert from 'node:assert/strict';
import { copyFileSync, existsSync, linkSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';
import { ghApi } from '../issue-dependencies.mjs';
import {
  EPIC_STALE_WEEKS,
  MAX_BODY_CHARS,
  MAX_PER_CATEGORY,
  MAX_PROJECT_WRITES,
  MUTATIONS,
  NEXT_PER_WAVE,
  PlanningError,
  UPLOAD_PATHS,
  UPSTREAM_WORKFLOWS,
  blockingChains,
  buildModel,
  cap,
  closedByWorkflows,
  collect,
  doneThisWeek,
  downloadArtifact,
  failedCheckSummary,
  epicsWithoutProgress,
  findThisWeeksUpdate,
  findExternalBlockersRun,
  findUpstreamRun,
  listBlockedBy,
  listClosingComments,
  listEventsInWindow,
  listOwnerIssues,
  listOwnerPrs,
  listRunJobs,
  listSubIssues,
  needsOwner,
  nextPerWave,
  normaliseIssue,
  parseProjectWrites,
  pickRun,
  planSync,
  postingDecision,
  proposals,
  readBacklogProject,
  readPlanningEnv,
  renderStatusUpdate,
  resolvedBlockers,
  runReport,
  runStatusUpdate,
  runSync,
  sectionCounts,
  serializeCollected,
  setPlanningRunner,
  statusDrift,
  syncLine,
  externalReason,
  upstreamFindings,
  upstreamStatus,
  watchState,
  waveOf,
  weekWindow,
} from '../issue-planning.mjs';
import * as planning from '../issue-planning.mjs';
import { DETECTION_REASON_PREFIX, REASON } from '../external-blockers.mjs';
import { MARKER, eligibleForProject } from '../issue-triage.mjs';

const OWNER = 'octo-owner';
const WAVES = ['Wave 0', 'Wave 1', 'Wave 2', 'Wave 3', 'Wave 4', 'Wave 5'];
const GOOD_BODY = '### Context\nwhy\n\n### Acceptance criteria\n- [ ] one';
const READY_LABELS = ['type:task', 'area:ci', 'priority:should', 'effort:S'];

test('externalReason labels the held reason exactly as external-blockers.mjs writes it, not as other', () => {
  assert.equal(externalReason('blocked:external was changed by hand after the workflow acted'), 'label changed by hand');
});

test('every reason text external-blockers.mjs can write has its own label in the weekly report, and the detection text has one too', () => {
  const labels = Object.values(REASON).map((text) => externalReason(text));
  assert.equal(labels.includes('other'), false, `unmapped: ${Object.values(REASON).filter((t) => externalReason(t) === 'other').join(' | ')}`);
  assert.equal(new Set(labels).size, labels.length, 'one label per reason');
  assert.equal(externalReason(`${DETECTION_REASON_PREFIX} "warning", not "success": nothing was written`), 'detection not clean');
  assert.equal(externalReason('some text nobody wrote'), 'other');
});

// The shape the collect step hands over: author is the REST `user.login`, labels are names, milestone is its title.
const issue = (number, labels = [], extra = {}) => ({
  number,
  title: `Issue ${number}`,
  state: 'open',
  stateReason: null,
  author: 'Octo-Owner',
  labels,
  milestone: null,
  body: GOOD_BODY,
  isPullRequest: false,
  ...extra,
});
// The shape `depsApi.blockedBy` returns (toBlocker in issue-dependencies.mjs).
const blocker = (number, state = 'open', stateReason = null, ref = `#${number}`) => ({ id: number * 10, number, state, stateReason, ref });
const build = (issues, blockers = {}, extra = {}) => buildModel({ issues, blockers, subIssues: {}, owner: OWNER, waveOptions: WAVES, ...extra });
const numbers = (list) => list.map((item) => item.number);

test('the Q7 constants are pinned', () => {
  assert.equal(EPIC_STALE_WEEKS, 4);
  assert.equal(NEXT_PER_WAVE, 3);
  assert.equal(MAX_BODY_CHARS, 20000);
  assert.equal(MAX_PER_CATEGORY, 10);
  assert.equal(MAX_PROJECT_WRITES, 49);
});

test('waveOf accepts only an exact "Wave N" that is also a Project option', () => {
  assert.equal(waveOf('Wave 2', WAVES), 'Wave 2');
  assert.equal(waveOf('Wave 2 (old)', WAVES), null);
  assert.equal(waveOf('Wave 2\n', WAVES), null);
  assert.equal(waveOf('Wave 2 (old)', [...WAVES, 'Wave 2 (old)']), null);
  assert.equal(waveOf('wave 2', WAVES), null);
  assert.equal(waveOf('Wave 9', WAVES), null);
  assert.equal(waveOf('Wave', WAVES), null);
  assert.equal(waveOf(null, WAVES), null);
  assert.equal(waveOf(undefined, WAVES), null);
});

test('buildModel keeps only open or closed issues the owner authored, compared exactly and case-insensitively', () => {
  const model = build([
    issue(1),
    issue(2, [], { author: 'octo-owner2' }),
    issue(3, [], { author: 'someone-else' }),
    issue(4, [], { isPullRequest: true }),
    issue(5, [], { author: null }),
    issue(6, [], { author: 'OCTO-OWNER', state: 'closed' }),
  ]);
  assert.deepEqual(numbers(model.issues), [1, 6]);
  assert.deepEqual(numbers(model.open), [1]);
});

test('buildModel resolves the wave from the milestone through waveOf', () => {
  const model = build([
    issue(1, [], { milestone: 'Wave 2' }),
    issue(2, [], { milestone: 'Wave 2 (old)' }),
    issue(3, [], { milestone: null }),
  ]);
  assert.deepEqual(
    model.issues.map((node) => node.wave),
    ['Wave 2', null, null],
  );
});

test('blockingChains reports the longest chain per wave', () => {
  const model = build(
    [
      issue(1, [], { milestone: 'Wave 1' }),
      issue(2, [], { milestone: 'Wave 1' }),
      issue(3, [], { milestone: 'Wave 1' }),
      issue(4, [], { milestone: 'Wave 2' }),
      issue(5, [], { milestone: 'Wave 2' }),
      issue(6, [], { milestone: 'Wave 2' }),
    ],
    { 1: [blocker(2)], 2: [blocker(3)], 4: [blocker(5)], 6: [] },
  );
  assert.deepEqual(blockingChains(model).chains, [
    { wave: 'Wave 1', length: 3, path: [1, 2, 3] },
    { wave: 'Wave 2', length: 2, path: [4, 5] },
  ]);
});

test('blockingChains does not hang on a cycle and reports it', () => {
  const model = build([issue(1), issue(2), issue(3)], { 1: [blocker(2)], 2: [blocker(1)], 3: [blocker(1)] });
  const result = blockingChains(model);
  assert.deepEqual(result.cycles, [[1, 2]]);
});

test('blockingChains flags a wave inversion: blocked by a later wave or by no wave', () => {
  const model = build(
    [
      issue(1, [], { milestone: 'Wave 1' }),
      issue(2, [], { milestone: 'Wave 3' }),
      issue(3, [], { milestone: null }),
      issue(4, [], { milestone: 'Wave 1' }),
      issue(5, [], { milestone: 'Wave 0' }),
    ],
    { 1: [blocker(2), blocker(3), blocker(4), blocker(5)] },
  );
  assert.deepEqual(blockingChains(model).inversions, [
    { issue: 1, wave: 'Wave 1', blocker: 2, blockerWave: 'Wave 3' },
    { issue: 1, wave: 'Wave 1', blocker: 3, blockerWave: null },
  ]);
});

test('a blocker closed as completed is ignored: no chain, no inversion, no risk', () => {
  const model = build(
    [issue(1, [], { milestone: 'Wave 1' }), issue(2, [], { milestone: 'Wave 3', state: 'closed', stateReason: 'completed' })],
    { 1: [blocker(2, 'closed', 'completed')] },
  );
  assert.deepEqual(blockingChains(model), { chains: [], cycles: [], inversions: [], foreignBlockers: [], closedNotCompleted: [], blockedWithoutBlocker: [] });
});

test('a blocker closed without completed gives a risk line and no chain', () => {
  const model = build(
    [issue(1, [], { milestone: 'Wave 1' }), issue(2, [], { milestone: 'Wave 3', state: 'closed', stateReason: 'not_planned' }), issue(3)],
    { 1: [blocker(2, 'closed', 'not_planned')], 3: [blocker(9, 'closed', null)] },
  );
  const result = blockingChains(model);
  assert.deepEqual(result.chains, []);
  assert.deepEqual(result.inversions, []);
  assert.deepEqual(result.closedNotCompleted, [
    { issue: 1, blocker: '#2', stateReason: 'not_planned' },
    { issue: 3, blocker: '#9', stateReason: null },
  ]);
});

test('an open blocker in another repository is a foreign-blocker risk and blocks the issue', () => {
  const model = build([issue(1), issue(2)], {
    1: [blocker(5, 'open', null, 'other/repo#5'), blocker(6, 'closed', 'not_planned', 'other/repo#6')],
    2: [blocker(7, 'closed', 'completed', 'other/repo#7')],
  });
  const result = blockingChains(model);
  assert.deepEqual(result.foreignBlockers, [{ issue: 1, blocker: 'other/repo#5' }]);
  assert.deepEqual(result.chains, []);
  assert.equal(model.byNumber.get(1).openBlockers.length, 1);
});

// A fake `gh` that prints one canned REST page, so the real `toBlocker` mapping of issue-dependencies.mjs runs.
function withFakeGh(output, run) {
  const dir = mkdtempSync(join(tmpdir(), 'fake-gh-'));
  const exe = join(dir, process.platform === 'win32' ? 'gh.exe' : 'gh');
  try {
    try {
      linkSync(process.execPath, exe);
    } catch {
      copyFileSync(process.execPath, exe);
    }
    const preload = join(dir, 'preload.cjs');
    writeFileSync(preload, "process.stdout.write(process.env.FAKE_GH_OUT);\nprocess.exit(0);\n");
    const saved = { PATH: process.env.PATH, NODE_OPTIONS: process.env.NODE_OPTIONS, FAKE_GH_OUT: process.env.FAKE_GH_OUT };
    process.env.PATH = `${dir}${delimiter}${process.env.PATH}`;
    process.env.NODE_OPTIONS = `--require ${JSON.stringify(preload)}`;
    process.env.FAKE_GH_OUT = output;
    const restore = () => {
      for (const [key, value] of Object.entries(saved)) {
        if (value === undefined) delete process.env[key];
        else process.env[key] = value;
      }
    };
    return Promise.resolve(run()).finally(restore);
  } finally {
    // The files stay until the process ends on Windows if the executable is still locked; ignore that.
    setImmediate(() => rmSync(dir, { recursive: true, force: true, maxRetries: 3 }));
  }
}

test('a raw REST blocked_by fixture goes through the real toBlocker mapping into blockingChains', async () => {
  const raw = [
    [
      { id: 501, number: 5, state: 'open', state_reason: null, repository_url: 'https://api.github.com/repos/other/repo' },
      { id: 502, number: 2, state: 'open', state_reason: null, repository_url: 'https://api.github.com/repos/octo/repo' },
      { id: 503, number: 3, state: 'closed', state_reason: 'not_planned', repository_url: 'https://api.github.com/repos/octo/repo' },
    ],
  ];
  const mapped = await withFakeGh(JSON.stringify(raw), () => ghApi('octo/repo').blockedBy(1));
  assert.deepEqual(mapped[0], { id: 501, number: 5, state: 'open', stateReason: null, ref: 'other/repo#5' });
  const model = build([issue(1), issue(2)], { 1: mapped });
  const result = blockingChains(model);
  assert.deepEqual(result.foreignBlockers, [{ issue: 1, blocker: 'other/repo#5' }]);
  assert.deepEqual(result.closedNotCompleted, [{ issue: 1, blocker: '#3', stateReason: 'not_planned' }]);
  assert.deepEqual(result.chains, [{ wave: null, length: 2, path: [1, 2] }]);
});

test('the import closure of issue-planning.mjs stays inside scripts/ and has no dynamic import or URL read', () => {
  const scriptsDir = resolve(dirname(fileURLToPath(import.meta.url)), '..');
  const seen = new Set();
  const visit = (file) => {
    if (seen.has(file)) return;
    seen.add(file);
    const source = readFileSync(file, 'utf8');
    if (file.endsWith('issue-planning.mjs')) {
      assert.doesNotMatch(source, /\bimport\s*\(/, 'no dynamic import');
      assert.doesNotMatch(source, /readFileSync\(\s*new URL\(/, 'no read through new URL');
    }
    for (const match of source.matchAll(/^\s*(?:import|export)\b[^'"]*?from\s+['"]([^'"]+)['"]/gm)) {
      const specifier = match[1];
      if (specifier.startsWith('node:')) continue;
      assert.ok(specifier.startsWith('.'), `${specifier} must be relative or a node: builtin`);
      const target = resolve(dirname(file), specifier);
      assert.ok(target.startsWith(`${scriptsDir}${process.platform === 'win32' ? '\\' : '/'}`), `${specifier} leaves scripts/`);
      visit(target);
    }
  };
  visit(join(scriptsDir, 'issue-planning.mjs'));
  assert.ok(seen.has(join(scriptsDir, 'issue-triage.mjs')), 'the closure reaches the imported triage script');
});

// ---- step 2 ----

const PR = (number, extra = {}) => ({
  number,
  title: `PR ${number}`,
  author: { login: 'Octo-Owner' },
  isDraft: true,
  isCrossRepository: false,
  body: `Fixes #${number}\n\nbody`,
  ...extra,
});

test('needsOwner lists needs-human-decision issues', () => {
  const model = build([issue(1, ['needs-human-decision']), issue(2), issue(3, ['needs-human-decision'], { state: 'closed' })]);
  assert.deepEqual(numbers(needsOwner({ model, prs: [] }).needsHumanDecision), [1]);
});

test('needsOwner lists agent-ready candidates only when nothing blocks them', () => {
  const model = build(
    [
      issue(1, READY_LABELS),
      issue(2, [...READY_LABELS, 'agent-ready']),
      issue(3, READY_LABELS),
      issue(4, READY_LABELS),
      issue(5, [...READY_LABELS, 'blocked:external']),
      issue(6, [...READY_LABELS, 'status:blocked']),
      issue(7, [...READY_LABELS, 'status:in-progress']),
      issue(8, [...READY_LABELS, 'needs-human-decision']),
      issue(9, READY_LABELS, { body: 'no sections' }),
      issue(10, READY_LABELS),
      issue(11, READY_LABELS),
    ],
    {
      3: [blocker(30, 'open')],
      4: [blocker(40, 'open', null, 'other/repo#40')],
      10: [blocker(100, 'closed', 'not_planned')],
      11: [blocker(110, 'closed', 'completed')],
    },
  );
  const result = needsOwner({ model, prs: [] });
  assert.deepEqual(numbers(result.agentReadyCandidates), [1, 11]);
  assert.deepEqual(result.closedBlockers, [{ issue: 10, blocker: '#100', stateReason: 'not_planned' }]);
});

test('needsOwner lists draft owner pull requests whose first body line is Fixes #n', () => {
  const model = build([]);
  const prs = [
    PR(1),
    PR(2, { isDraft: false }),
    PR(3, { isCrossRepository: true }),
    PR(4, { isCrossRepository: undefined }),
    PR(5, { author: { login: 'someone-else' } }),
    PR(6, { author: { login: 'octo-owner2' } }),
    PR(7, { body: 'Refs #7\n\nbody' }),
    PR(8, { body: 'Intro\nFixes #8' }),
    PR(9, { body: null }),
    PR(10, { author: { login: 'octo-owner' } }),
  ];
  assert.deepEqual(numbers(needsOwner({ model, prs }).pullRequestsWaiting), [1, 10]);
});

test('needsOwner lists open issues whose body misses a section', () => {
  const model = build([issue(1, [], { body: 'nothing' }), issue(2, [], { body: '### Context\nonly' }), issue(3), issue(4, [], { body: 'x', state: 'closed' }), issue(5, ['type:epic'], { body: 'x' })]);
  assert.deepEqual(needsOwner({ model, prs: [] }).bodiesToRewrite, [
    { number: 1, title: 'Issue 1', missing: ['Context', 'Acceptance criteria'] },
    { number: 2, title: 'Issue 2', missing: ['Acceptance criteria'] },
  ]);
});

test('nextPerWave sorts by priority before number and keeps NEXT_PER_WAVE items', () => {
  const model = build([
    issue(1, ['priority:could'], { milestone: 'Wave 1' }),
    issue(2, ['priority:must', 'effort:L'], { milestone: 'Wave 1' }),
    issue(3, [], { milestone: 'Wave 1' }),
    issue(4, ['priority:should'], { milestone: 'Wave 1' }),
    issue(5, ['priority:must'], { milestone: 'Wave 1' }),
    issue(6, ['priority:should'], { milestone: 'Wave 0' }),
  ]);
  const result = nextPerWave(model);
  assert.deepEqual(
    result.map((entry) => [entry.wave, numbers(entry.items)]),
    [
      ['Wave 0', [6]],
      ['Wave 1', [2, 5, 4]],
    ],
  );
  assert.deepEqual(result[1].items[0], { number: 2, title: 'Issue 2', priority: 'must', effort: 'effort:L' });
  assert.equal(result[1].items[1].effort, null);
});

test('nextPerWave leaves out epics, blocked and in-progress work, undecided issues, open blockers and issues without a wave', () => {
  const wave = { milestone: 'Wave 1' };
  const model = build(
    [
      issue(1, ['agent-ready'], wave),
      issue(2, ['type:epic'], wave),
      issue(3, ['status:in-progress'], wave),
      issue(4, ['status:blocked'], wave),
      issue(5, ['blocked:external'], wave),
      issue(6, ['needs-human-decision'], wave),
      issue(7, [], wave),
      issue(8, [], wave),
      issue(9, [], wave),
      issue(10, [], { milestone: null }),
      issue(11, [], { ...wave, state: 'closed' }),
      issue(12, [], wave),
    ],
    { 7: [blocker(70, 'open')], 8: [blocker(80, 'open', null, 'other/repo#80')], 9: [blocker(90, 'closed', 'completed')], 12: [blocker(120, 'closed', 'not_planned')] },
  );
  assert.deepEqual(
    nextPerWave(model).map((entry) => [entry.wave, numbers(entry.items)]),
    [['Wave 1', [1, 9, 12]]],
  );
});

test('proposals: a wave for an issue without a milestone, a priority raise and the agent-ready candidates', () => {
  const model = build(
    [
      issue(1, [], { milestone: 'Wave 2' }),
      issue(2, [], { milestone: 'Wave 3' }),
      issue(3, [], { milestone: 'Wave 1' }),
      issue(4, ['priority:must'], { milestone: 'Wave 1' }),
      issue(5, ['priority:could'], { milestone: 'Wave 1' }),
      issue(6, [], { milestone: 'Wave 2 (old)' }),
      issue(7, [...READY_LABELS], { milestone: 'Wave 3' }),
      issue(8, ['priority:should'], { milestone: 'Wave 1' }),
      issue(9, [], { milestone: null }),
      issue(10, ['priority:must'], { milestone: 'Wave 1' }),
    ],
    { 6: [blocker(1), blocker(2)], 4: [blocker(5), blocker(8), blocker(10)] },
  );
  const result = proposals(model);
  assert.deepEqual(result.waves, [
    { issue: 6, wave: 'Wave 3', reason: 'highest wave among its blockers' },
    { issue: 9, wave: 'Wave 1', reason: 'lowest open wave' },
  ]);
  assert.deepEqual(result.priorityRaises, [
    { issue: 5, from: 'could', to: 'must', because: 4 },
    { issue: 8, from: 'should', to: 'must', because: 4 },
  ]);
  assert.deepEqual(numbers(result.agentReady), [7]);
});

test('step 2 results are plain data and never a write; inputs are not changed', () => {
  const frozen = (value) => {
    if (value && typeof value === 'object') Object.values(value).forEach(frozen);
    return Object.freeze(value);
  };
  const issues = frozen([issue(1, READY_LABELS, { milestone: 'Wave 1' }), issue(2, ['needs-human-decision'])]);
  const prs = frozen([PR(3)]);
  const model = build(issues);
  const out = { needs: needsOwner({ model, prs }), next: nextPerWave(model), proposed: proposals(model) };
  const text = JSON.stringify(out);
  assert.deepEqual(JSON.parse(text), out);
  assert.doesNotMatch(text, /"(?:action|mutation|write|type)"\s*:/);
});

// ---- step 3: week facts, drift, upstream ----

const win = weekWindow(new Date('2026-12-09T10:00:00Z')); // reported week: Monday 2026-11-30 to Monday 2026-12-07
const at = (hoursFromWeekEnd) => new Date(win.weekEnd.getTime() + hoursFromWeekEnd * 3600000).toISOString();

test('weekWindow: weekEnd is the latest Monday 00:00 UTC at or before now', () => {
  assert.equal(win.weekEnd.toISOString(), '2026-12-07T00:00:00.000Z');
  assert.equal(win.weekStart.toISOString(), '2026-11-30T00:00:00.000Z');
  assert.equal(win.startDate, '2026-11-30');
  assert.equal(weekWindow(new Date('2026-12-07T00:00:00.000Z')).weekEnd.toISOString(), '2026-12-07T00:00:00.000Z');
  assert.equal(weekWindow(new Date('2026-12-08T00:00:00.000Z')).startDate, '2026-11-30', 'Tuesday is not a boundary');
});

test('weekWindow: Sunday 23:59 and Monday 00:01 UTC give different weeks; a week gives one key', () => {
  assert.equal(weekWindow(new Date('2026-12-06T23:59:00Z')).startDate, '2026-11-23');
  assert.equal(weekWindow(new Date('2026-12-07T00:01:00Z')).startDate, '2026-11-30');
  assert.equal(weekWindow(new Date('2026-12-07T06:00:00Z')).startDate, weekWindow(new Date('2026-12-13T23:00:00Z')).startDate);
});

test('weekWindow does not depend on the machine time zone', () => {
  const saved = process.env.TZ;
  process.env.TZ = 'Pacific/Kiritimati';
  try {
    assert.equal(weekWindow(new Date('2026-12-06T23:59:00Z')).startDate, '2026-11-23');
    assert.equal(weekWindow(new Date('2026-12-07T00:00:00Z')).startDate, '2026-11-30');
  } finally {
    if (saved === undefined) delete process.env.TZ;
    else process.env.TZ = saved;
  }
});

test('doneThisWeek lists issues closed as completed and merged owner pull requests inside the week', () => {
  const model = build([
    issue(1, [], { state: 'closed', stateReason: 'completed', closedAt: at(-30) }),
    issue(2, [], { state: 'closed', stateReason: 'not_planned', closedAt: at(-30) }),
    issue(3, [], { state: 'closed', stateReason: 'completed', closedAt: at(-24 * 8) }),
    issue(4, [], { state: 'closed', stateReason: 'completed', closedAt: at(0) }),
    issue(5, [], { state: 'closed', stateReason: 'completed', closedAt: at(-24 * 7) }),
  ]);
  const merged = (number, extra = {}) => ({ ...PR(number), mergedAt: at(-5), ...extra });
  const prs = [
    merged(10),
    merged(11, { author: { login: 'app/dependabot' } }),
    merged(12, { isCrossRepository: true }),
    merged(13, { mergedAt: at(1) }),
    merged(14, { mergedAt: null }),
    merged(15, { author: { login: 'OCTO-OWNER' } }),
  ];
  const result = doneThisWeek({ model, prs, window: win });
  assert.deepEqual(numbers(result.issues), [1, 5]);
  assert.deepEqual(numbers(result.prs), [10, 15]);
});

const closedBy = (number, extra = {}) => issue(number, [], { state: 'closed', stateReason: 'completed', closedAt: at(-30), ...extra });
const markerComment = (minutesBefore, extra = {}) => ({
  author: 'github-actions',
  at: new Date(Date.parse(at(-30)) - minutesBefore * 60000).toISOString(),
  body: `${MARKER}\nreason`,
  ...extra,
});

test('closedByWorkflows needs a non-owner closer and a marker comment within 10 minutes before the closure', () => {
  const model = build([1, 2, 3, 4, 5, 6, 7, 8].map((n) => closedBy(n)));
  const closer = { actor: 'github-actions', at: at(-30) };
  const closures = {
    1: closer,
    2: closer, // Project auto-close: no marker comment
    3: { actor: 'Octo-Owner', at: at(-30) },
    4: closer,
    5: closer,
    6: closer,
    7: closer,
    8: { actor: 'github-actions', at: at(-24 * 9) },
  };
  const comments = {
    1: [markerComment(5)],
    3: [markerComment(5)],
    4: [markerComment(11)],
    5: [{ ...markerComment(5), at: at(-29) }],
    6: [markerComment(5, { author: 'octo-owner' })],
    7: [markerComment(5, { body: `text\n${MARKER}` })],
    8: [{ ...markerComment(5), at: new Date(Date.parse(at(-24 * 9)) - 5 * 60000).toISOString() }],
  };
  const result = closedByWorkflows({ model, window: win, closures, comments, housekeepingActions: null, resolved: [], mergedPrs: [] });
  assert.deepEqual(numbers(result.items), [1]);
});

test('closedByWorkflows renders the class from live data, and would-close is never a closure', () => {
  const model = build(
    [1, 2, 3, 4, 5, 6]
      .map((n) => closedBy(n, n === 4 ? { stateReason: 'not_planned' } : {}))
      .concat(issue(7), issue(8, [], { state: 'closed', stateReason: 'duplicate', closedAt: at(-30) })),
  );
  const closer = { actor: 'github-actions', at: at(-30) };
  const closures = Object.fromEntries([1, 2, 3, 4, 5, 6, 8].map((n) => [n, closer]));
  const comments = Object.fromEntries([1, 2, 3, 4, 5, 6, 8].map((n) => [n, [markerComment(1)]]));
  const housekeepingActions = [
    { action: 'closed', kind: 'duplicate', issue: 1 },
    { action: 'closed', kind: 'completed', issue: 2 },
    { action: 'closed', kind: 'completed', issue: 3 },
    { action: 'would-close', kind: 'duplicate', issue: 5 },
    { action: 'closed', kind: 'duplicate', issue: 7 },
    { action: 'closed', kind: 'duplicate', issue: 99 },
  ];
  const mergedPrs = [{ ...PR(40, { body: 'Fixes #2\n' }), mergedAt: at(-31) }, PR(41, { body: 'Fixes #3', author: { login: 'someone-else' } })];
  const result = closedByWorkflows({ model, window: win, closures, comments, housekeepingActions, resolved: [6], mergedPrs, duplicateOf: { 1: 9, 5: 8 } });
  const classes = Object.fromEntries(result.items.map((item) => [item.number, item.class]));
  assert.deepEqual(classes, {
    1: 'duplicate of #9',
    2: 'completed: merged PR #40',
    3: 'completed',
    4: 'not_planned',
    5: 'completed',
    6: 'external blocker resolved',
    8: 'duplicate',
  });
  assert.deepEqual(result.reportedClosedButOpen, [7]);
});

test('closedByWorkflows never reads the free text of an artifact entry', () => {
  const model = build([closedBy(1)]);
  const housekeepingActions = [
    { action: 'closed', kind: 'completed', issue: 1, reason: 'SECRET-reason', comment: 'SECRET-comment', args: { x: 'SECRET-args' }, agent_explanation: 'SECRET-expl' },
  ];
  const result = closedByWorkflows({
    model,
    window: win,
    closures: { 1: { actor: 'github-actions', at: at(-30) } },
    comments: { 1: [markerComment(1)] },
    housekeepingActions,
    resolved: [],
    mergedPrs: [],
    duplicateOf: {},
  });
  assert.doesNotMatch(JSON.stringify(result), /SECRET/);
});

test('resolvedBlockers: unlabel by a non-owner or the external-blockers artifact, closed issues included, owner issues only', () => {
  const model = build([issue(1), issue(2), issue(3), issue(4), issue(5), closedBy(6), issue(7)]);
  const events = [
    { issue: 1, label: 'blocked:external', actor: 'github-actions', at: at(-30) },
    { issue: 2, label: 'blocked:external', actor: 'Octo-Owner', at: at(-30) },
    { issue: 3, label: 'status:blocked', actor: 'github-actions', at: at(-30) },
    { issue: 4, label: 'blocked:external', actor: 'github-actions', at: at(5) },
    { issue: 6, label: 'blocked:external', actor: null, at: at(-30) },
    { issue: 99, label: 'blocked:external', actor: 'github-actions', at: at(-30) },
  ];
  const resolved = [{ issue: 5, closed: false, evidence: ['SECRET'] }, { issue: 6 }, { issue: 98 }, { issue: null }];
  const result = resolvedBlockers({ model, events, window: win, resolved });
  assert.deepEqual(numbers(result), [1, 5, 6]);
  assert.doesNotMatch(JSON.stringify(result), /SECRET/);
  assert.deepEqual(numbers(resolvedBlockers({ model, events: [], window: win, resolved: null })), []);
});

test('statusDrift: expected Done, In Progress or Todo, and a Wave that differs from the milestone', () => {
  const model = build([
    issue(1),
    issue(2),
    issue(3, ['status:in-progress']),
    issue(4),
    issue(5),
    issue(6, [], { state: 'closed', stateReason: 'completed' }),
    issue(7, [], { state: 'closed', stateReason: 'completed' }),
    issue(8, [], { milestone: 'Wave 2' }),
    issue(9, [], { milestone: 'Wave 2' }),
    issue(10, [], { milestone: 'Wave 2' }),
    issue(11, [], { milestone: 'Wave 2 (old)' }),
    issue(12),
  ]);
  const prs = [
    PR(21, { body: 'Refs #1\n', state: 'OPEN' }),
    PR(22, { body: 'Refs #2\n', state: 'MERGED' }),
    PR(23, { body: 'Refs #4\n', state: 'OPEN', author: { login: 'someone-else' } }),
    PR(24, { body: 'Refs #5\n', state: 'OPEN', isCrossRepository: true }),
  ];
  const project = {
    1: { Status: 'Todo' },
    2: { Status: 'Todo' },
    3: { Status: 'Todo' },
    4: { Status: 'Todo' },
    5: { Status: 'Todo' },
    6: { Status: 'Done' },
    7: { Status: 'Todo' },
    8: { Status: 'Todo', Wave: 'Wave 1' },
    9: { Status: 'Todo', Wave: 'Wave 2' },
    10: { Status: 'Todo', Wave: null },
    11: { Status: 'Todo', Wave: 'Wave 1' },
    12: { Status: null },
  };
  const result = statusDrift({ model, prs, project });
  assert.deepEqual(result.status, [
    { issue: 1, expected: 'In Progress', actual: 'Todo' },
    { issue: 3, expected: 'In Progress', actual: 'Todo' },
    { issue: 7, expected: 'Done', actual: 'Todo' },
    { issue: 12, expected: 'Todo', actual: null },
  ]);
  assert.deepEqual(result.wave, [{ issue: 8, milestone: 'Wave 2', actual: 'Wave 1' }]);
});

test('epicsWithoutProgress: no sub-issues, or none closed within EPIC_STALE_WEEKS', () => {
  const week = 7 * 24 * 3600000;
  const now = new Date('2026-12-07T06:00:00Z');
  const ago = (weeks) => new Date(now.getTime() - weeks * week).toISOString();
  const epic = (number, subs, labels = ['type:epic']) => [issue(number, labels), [number, subs]];
  const parts = [
    epic(1, []),
    epic(2, [{ number: 20, state: 'closed', closedAt: ago(3) }]),
    epic(3, [
      { number: 30, state: 'closed', closedAt: ago(5) },
      { number: 31, state: 'open', closedAt: null },
    ]),
    epic(4, [{ number: 40, state: 'open', closedAt: null }]),
    epic(5, [], []),
  ];
  const model = build(
    parts.map(([item]) => item),
    {},
    { subIssues: Object.fromEntries(parts.map(([, entry]) => entry)) },
  );
  assert.deepEqual(epicsWithoutProgress({ model, now }), [
    { issue: 1, reason: 'no sub-issues' },
    { issue: 3, reason: 'no sub-issue closed in 4 weeks' },
    { issue: 4, reason: 'no sub-issue closed in 4 weeks' },
  ]);
});

test('pickRun takes the newest run with weekStart <= created_at < weekEnd', () => {
  const run = (id, hours) => ({ id, created_at: at(hours), conclusion: 'success' });
  assert.equal(pickRun([run(1, -20)], win).id, 1);
  assert.equal(pickRun([run(1, -20 - 24 * 7)], win), null, 'the previous Sunday is not this week');
  assert.equal(pickRun([run(1, 0)], win), null, 'a run at exactly weekEnd is next week');
  assert.equal(pickRun([run(1, 4)], win), null);
  assert.equal(pickRun([run(1, -24 * 7)], win).id, 1, 'weekStart itself is inside');
  assert.equal(pickRun([run(1, -40), run(2, -20), run(3, -30)], win).id, 2);
  assert.equal(pickRun([], win), null);
});

test('upstreamStatus says "not run this week", never "none", and names the conclusion and dry runs', () => {
  assert.deepEqual(upstreamStatus(null), { found: false, line: 'not run this week' });
  assert.equal(upstreamStatus({ conclusion: 'success' }, { dryRun: true }).line, 'success, dry run');
  assert.equal(upstreamStatus({ conclusion: 'failure' }, { dryRun: false }).line, 'failure');
  assert.equal(upstreamStatus({ conclusion: null }).line, 'in progress');
  assert.equal(upstreamStatus({ conclusion: 'SECRET\n### x' }).line, 'other');
});

test('watchState separates a skipped agent from a missing watch artifact', () => {
  assert.equal(watchState({ jobs: [{ name: 'agent', conclusion: 'skipped' }], watchAvailable: false }), 'no watch matches to check this week');
  assert.equal(watchState({ jobs: [{ name: 'agent', conclusion: 'success' }], watchAvailable: false }), 'not available');
  assert.equal(watchState({ jobs: [{ name: 'agent', conclusion: 'success' }], watchAvailable: true }), 'available');
  assert.equal(watchState({ jobs: null, watchAvailable: false }), 'not available');
  assert.equal(watchState({ jobs: [{ name: 'other', conclusion: 'success' }], watchAvailable: false }), 'not available');
});

const findingsModel = () => build([1, 2, 3, 4, 5, 6, 7, 8, 9].map((n) => issue(n)));
const entryNumbers = (categories, name) => categories.find((c) => c.category === name)?.items.map((i) => i.number);

test('upstreamFindings: housekeeping findings go under needs-owner and risks, with live titles', () => {
  const livePrs = [PR(50, { title: 'Live PR title', state: 'OPEN' }), PR(52, { state: 'MERGED' })];
  const result = upstreamFindings({
    model: findingsModel(),
    livePrs,
    housekeepingReport: {
      staleClaims: [{ number: 1, title: 'ARTIFACT TITLE', hours: 30 }],
      claimTimeUnknown: [2],
      contradictoryLabels: [{ number: 3, reasons: ['agent-ready together with needs-human-decision', 'SECRET\n### forged'] }],
      inactiveIssues: [{ number: 4, title: 'x', weeks: 9 }],
      staleDraftPrs: [
        { number: 50, title: 'ARTIFACT PR' },
        { number: 51, title: 'not live' },
        { number: 52, title: 'merged, not open' },
      ],
      staleBranches: [{ name: 'ci/x\n### forged heading', lastCommit: 'SECRET' }],
    },
    upstream: null,
    watch: null,
  });
  assert.deepEqual(entryNumbers(result.needsOwner, 'stale claim'), [1]);
  assert.equal(result.needsOwner.find((c) => c.category === 'stale claim').items[0].title, 'Issue 1');
  assert.deepEqual(entryNumbers(result.needsOwner, 'claim time unknown'), [2]);
  assert.deepEqual(result.needsOwner.find((c) => c.category === 'contradictory labels').items[0].reasons, ['agent-ready with needs-human-decision', 'other']);
  assert.deepEqual(result.needsOwner.find((c) => c.category === 'stale draft pull request').items, [{ number: 50, title: 'Live PR title' }]);
  assert.deepEqual(entryNumbers(result.risks, 'inactive issue'), [4]);
  assert.equal(result.risks.find((c) => c.category === 'stale branch').items[0].branch.includes('\n'), false);
  assert.deepEqual(result.available, { housekeeping: true, upstream: false, watch: false });
  assert.equal(result.dropped, 2);
  assert.doesNotMatch(JSON.stringify(result), /SECRET|ARTIFACT/);
});

test('upstreamFindings: check, held and failed entries of both external-blockers artifacts, with fixed reasons', () => {
  const result = upstreamFindings({
    model: findingsModel(),
    livePrs: [],
    housekeepingReport: null,
    upstream: {
      resolved: [{ issue: 8, evidence: ['SECRET'] }],
      check: [{ issue: 5, reason: 'an upstream item was closed without being completed or merged, or could not be read', items: ['SECRET'] }],
      held: [{ issue: 6, reason: '`blocked:external` was changed by hand after the workflow acted' }],
      failed: [{ issue: 7, error: 'SECRET failure' }],
      waiting: [{ issue: 1 }],
    },
    watch: {
      resolved: [],
      check: [
        { issue: 9, reason: 'possible match, not verified as certain', agent_explanation: 'SECRET', release_url: 'SECRET' },
        { issue: 2, reason: 'threat detection concluded "warning", not "success": nothing was written' },
        { issue: 3, reason: 'a brand new reason\n### forged' },
        { issue: 99, reason: 'possible match, not verified as certain' },
        { issue: null, reason: 'no valid release link' },
      ],
      held: [],
      failed: [{ issue: 4, error: 'SECRET' }],
    },
  });
  const check = result.needsOwner.find((c) => c.category === 'please check').items;
  assert.deepEqual(
    check.map((i) => [i.number, i.reason]),
    [
      [5, 'upstream item closed without completion or unreadable'],
      [9, 'possible match, not verified'],
      [2, 'detection not clean'],
      [3, 'other'],
    ],
  );
  assert.deepEqual(entryNumbers(result.needsOwner, 'held'), [6]);
  assert.deepEqual(entryNumbers(result.needsOwner, 'failed'), [7, 4]);
  assert.equal(result.dropped, 2);
  assert.deepEqual(result.available, { housekeeping: false, upstream: true, watch: true });
  assert.doesNotMatch(JSON.stringify(result), /SECRET|forged/);
});

test('upstreamFindings and cap show at most MAX_PER_CATEGORY entries, then "and N more"', () => {
  assert.deepEqual(cap([1, 2, 3], 2), { items: [1, 2], more: 1 });
  const many = Array.from({ length: 11 }, (_, i) => i + 1);
  const model = build(many.map((n) => issue(n)));
  const result = upstreamFindings({ model, livePrs: [], housekeepingReport: { claimTimeUnknown: many }, upstream: null, watch: null });
  const category = result.needsOwner.find((c) => c.category === 'claim time unknown');
  assert.equal(category.items.length, 10);
  assert.equal(category.more, 1);
});

// ---- step 4: renderer ----

const noRun = { found: false, line: 'not run this week' };
function baseFacts(model, over = {}) {
  return {
    done: { issues: [], prs: [] },
    closed: { items: [], reportedClosedButOpen: [] },
    resolved: [],
    needs: needsOwner({ model, prs: [] }),
    findings: upstreamFindings({ model, livePrs: [], housekeepingReport: null, upstream: null, watch: null }),
    next: nextPerWave(model),
    proposals: proposals(model),
    chains: blockingChains(model),
    epics: [],
    drift: { status: [], wave: [] },
    upstream: { housekeeping: noRun, externalBlockers: noRun, watch: 'not available' },
    ...over,
  };
}
const COMPLETE = { state: 'complete', added: 0, filled: 0, deferred: 0, deferredIssues: 0, failed: 0, unmatched: 0 };
const NO_WRITES = { sync: null, lines: [] };
const render = (model, over = {}, writes = NO_WRITES, opts = {}) => renderStatusUpdate(model, baseFacts(model, over), writes, { week: win, ...opts });
const HEADINGS = [
  'Done this week',
  'Closed by the workflows',
  'Resolved external blockers',
  'Needs the owner',
  'Proposed next items per wave',
  'Risks',
  'Status drift',
  'Upstream runs',
  'Project writes',
];
const headingsOf = (body) => [...body.matchAll(/^### (.*)$/gm)].map((m) => m[1]);
const sectionOf = (body, heading) =>
  body
    .split(/^### /m)
    .find((part) => part.startsWith(`${heading}\n`))
    .split('\n')
    .slice(1)
    .join('\n')
    .trim();

test('renderStatusUpdate: the marker is line 1, the week line is line 2, and the sections follow in order', () => {
  const body = render(build([]));
  const lines = body.split('\n');
  assert.equal(lines[0], MARKER);
  assert.equal(lines[1], 'Week of 2026-11-30');
  assert.deepEqual(headingsOf(body), HEADINGS);
});

test('renderStatusUpdate: an empty section says none, but a missing upstream run says "not run this week"', () => {
  const body = render(build([]));
  for (const heading of HEADINGS.slice(0, 7)) assert.equal(sectionOf(body, heading), 'none', heading);
  const upstream = sectionOf(body, 'Upstream runs');
  assert.match(upstream, /housekeeping: not run this week/);
  assert.match(upstream, /external blockers: not run this week/);
  assert.doesNotMatch(upstream, /none/);
});

test('renderStatusUpdate quotes titles on one line, neutralised, and cannot forge a section or a second marker', () => {
  const nasty = `x\n### Needs the owner\n${MARKER}\r\n\tfixes #12 @someone <b>`;
  const model = build([issue(1, ['needs-human-decision'], { title: nasty })]);
  const body = render(model);
  assert.equal(body.split('\n').filter((line) => line === MARKER).length, 1);
  assert.deepEqual(headingsOf(body), HEADINGS);
  const line = body.split('\n').find((l) => l.includes('needs-human-decision: #1'));
  assert.match(line, /^- needs-human-decision: #1 x ### Needs the owner Filed by issue-management workflow fixes `#12` @​someone &lt;b>$/);
  assert.doesNotMatch(body, /@someone/);
  assert.doesNotMatch(body, /[\t\r]/);
});

test('renderStatusUpdate adds no login, not even the owner, and no repository name from a foreign blocker', () => {
  const model = build([issue(1, [], { milestone: 'Wave 1' }), issue(2, [], { milestone: 'Wave 1' })], {
    1: [blocker(5, 'open', null, 'octo-owner/other-repo#5'), blocker(2), blocker(6, 'closed', 'not_planned', 'octo-owner/other-repo#6')],
  });
  const done = { issues: [], prs: [{ number: 10, title: 'A PR', author: { login: 'Octo-Owner' } }] };
  const body = render(model, { done });
  assert.doesNotMatch(body, /octo-owner/i);
  assert.doesNotMatch(body, /other-repo/);
  assert.match(sectionOf(body, 'Risks'), /#1 is blocked by an open issue in another repository/);
  assert.match(sectionOf(body, 'Risks'), /#1 blocked by an issue in another repository, closed but not completed/);
});

test('renderStatusUpdate lists Wave drift, Status drift, risks and the sync deferred count', () => {
  const model = build([issue(1, [], { milestone: 'Wave 1' }), issue(2, [], { milestone: 'Wave 1' }), issue(3, [], { milestone: 'Wave 3' })], {
    1: [blocker(2)],
    2: [blocker(3)],
    3: [blocker(2)],
  });
  const body = render(
    model,
    {
      drift: {
        status: [
          { issue: 1, expected: 'In Progress', actual: 'Todo' },
          { issue: 2, expected: 'Todo', actual: null },
        ],
        wave: [{ issue: 3, milestone: 'Wave 3', actual: 'Wave 1' }],
      },
      epics: [{ issue: 7, reason: 'no sub-issues' }],
    },
    { sync: { ...COMPLETE, deferred: 4, deferredIssues: 2 }, lines: [] },
  );
  const drift = sectionOf(body, 'Status drift');
  assert.match(drift, /- #1 expected In Progress, is Todo/);
  assert.match(drift, /- #2 expected Todo, is empty/);
  assert.match(drift, /- Wave differs from milestone: #3/);
  const risks = sectionOf(body, 'Risks');
  assert.match(risks, /cycle: #2, #3/);
  assert.match(risks, /inversion: #2 \(Wave 1\) is blocked by #3 \(Wave 3\)/);
  assert.match(risks, /epic #7: no sub-issues/);
  assert.match(risks, /Project sync deferred 4 writes for 2 issues/);
});

test('renderStatusUpdate shows effort next to proposed items and labels proposals as proposals', () => {
  const model = build([issue(1, ['priority:must', 'effort:L'], { milestone: 'Wave 1' }), issue(2, [], { milestone: null })]);
  const section = sectionOf(render(model), 'Proposed next items per wave');
  assert.match(section, /- Wave 1: #1 Issue 1 \(must, effort:L\)/);
  assert.match(section, /proposal: put #2 in Wave 1 \(lowest open wave\)/);
});

test('renderStatusUpdate shows at most MAX_PER_CATEGORY entries per category, then "and N more"', () => {
  const many = Array.from({ length: 11 }, (_, i) => i + 1);
  const model = build(many.map((n) => issue(n, [], { state: 'closed', stateReason: 'completed', closedAt: at(-30) })));
  const body = render(model, { done: { issues: model.issues, prs: [] } });
  const done = sectionOf(body, 'Done this week').split('\n');
  assert.equal(done.length, 11);
  assert.equal(done[10], '- and 1 more');
});

test('renderStatusUpdate stays within max, keeps the first two lines and the Project writes record, and says "and N more"', () => {
  const model = build(Array.from({ length: 8 }, (_, i) => issue(i + 1, ['needs-human-decision'])));
  const writes = { sync: { ...COMPLETE, filled: 1 }, lines: ['#4 Priority=should'] };
  const body = render(model, {}, writes, { max: 450 });
  assert.ok(body.length <= 450, `length ${body.length}`);
  const lines = body.split('\n');
  assert.equal(lines[0], MARKER);
  assert.equal(lines[1], 'Week of 2026-11-30');
  assert.ok(lines.some((line) => /^and \d+ more$/.test(line)));
  assert.match(sectionOf(body, 'Project writes'), /- sync: added 0, filled 1, deferred 0 writes for 0 issues, failed 0\n- #4 Priority=should$/);
  assert.doesNotMatch(render(model, {}, writes), /^and \d+ more$/m);
});

test('renderStatusUpdate: Project writes shows the sync state, never zero counts for a missing or incomplete sync', () => {
  const model = build([]);
  assert.match(sectionOf(render(model), 'Project writes'), /^- sync: not available$/);
  const incomplete = render(model, {}, { sync: { ...COMPLETE, state: 'incomplete', filled: 1, failed: 1 }, lines: [] });
  assert.match(sectionOf(incomplete, 'Project writes'), /^- sync: incomplete, added 0, filled 1, deferred 0 writes for 0 issues, failed 1$/);
  const unmatched = render(model, {}, { sync: { ...COMPLETE, unmatched: 2 }, lines: ['deferred: #7, #8'] });
  assert.match(sectionOf(unmatched, 'Project writes'), /unmatched 2\n- deferred: #7, #8$/);
});

test('renderStatusUpdate prints upstream findings, with "report not available" for a run whose artifact is missing', () => {
  const model = findingsModel();
  const findings = upstreamFindings({ model, livePrs: [], housekeepingReport: { claimTimeUnknown: [2, 99] }, upstream: null, watch: null });
  const body = render(model, {
    findings,
    upstream: { housekeeping: { found: true, line: 'success' }, externalBlockers: { found: true, line: 'success, dry run' }, watch: 'no watch matches to check this week' },
  });
  assert.match(sectionOf(body, 'Needs the owner'), /- claim time unknown: #2 Issue 2/);
  const upstream = sectionOf(body, 'Upstream runs');
  assert.match(upstream, /- housekeeping: success$/m);
  assert.match(upstream, /- external blockers: success, dry run, report not available/);
  assert.match(upstream, /- external blockers watch: no watch matches to check this week/);
  assert.match(upstream, /- dropped upstream entries: 1/);
});

const SYNC = { state: 'complete', added: 2, filled: 3, deferred: 1, deferredIssues: 1, failed: 0, unmatched: 0 };
const ONE_WRITE = [{ issue: 12, field: 'Wave', option: 'Wave 1' }];

test('runReport: a dry run prints the full body, a live run prints counts only (O-4)', () => {
  const model = build([issue(12, ['needs-human-decision'], { title: 'Secret Title' })]);
  const body = render(model);
  const dry = runReport({ dryRun: true, body, sync: SYNC, outcome: 'dry run, nothing written', writes: ONE_WRITE });
  assert.match(dry.summary, /Secret Title/);
  assert.deepEqual(dry.writesJson.writes, ONE_WRITE);
  for (const outcome of ['created', 'updated']) {
    const live = runReport({ dryRun: false, body, sync: SYNC, outcome, writes: ONE_WRITE });
    assert.match(live.summary, /sync: added 2, filled 3, deferred 1 writes for 1 issues, failed 0/);
    assert.match(live.summary, new RegExp(`status update: ${outcome}`));
    assert.match(live.summary, /Needs the owner 1/);
    assert.doesNotMatch(live.summary, /Secret Title|#12|Wave 1/);
    assert.equal(live.report, live.summary);
    assert.deepEqual(Object.keys(live.writesJson).sort(), ['dryRun', 'outcome', 'sections', 'sync']);
    assert.doesNotMatch(JSON.stringify(live.writesJson), /Secret Title|#12|Wave 1|"issue"/);
  }
});

test('runReport: a frozen live run prints counts and "update frozen", never the body; a frozen dry run prints the body', () => {
  const body = render(build([issue(12, ['needs-human-decision'], { title: 'Secret Title' })]));
  const live = runReport({ dryRun: false, body, sync: SYNC, outcome: 'update frozen', writes: [] });
  assert.match(live.summary, /update frozen/);
  assert.doesNotMatch(live.summary, /Secret Title|### /);
  const dry = runReport({ dryRun: true, body, sync: SYNC, outcome: 'update frozen', writes: [] });
  assert.match(dry.summary, /Secret Title/);
});

test('runReport fails closed: anything but dryRun === true prints counts only', () => {
  const body = render(build([issue(12, ['needs-human-decision'], { title: 'Secret Title' })]));
  for (const dryRun of [undefined, null, 'true', 1]) {
    assert.doesNotMatch(runReport({ dryRun, body, sync: SYNC, outcome: 'created', writes: [] }).summary, /Secret Title/);
  }
});

test('sectionCounts counts bullet lines per section and reads none as 0', () => {
  const body = render(build([issue(1, ['needs-human-decision']), issue(2, ['needs-human-decision'])]));
  const counts = sectionCounts(body);
  assert.equal(counts['Needs the owner'], 2);
  assert.equal(counts['Done this week'], 0);
});

// ---- step 5: Project sync and status update (fake gh runner) ----

const PROJECT_URL = 'https://github.com/users/octo-owner/projects/2';
const FIELD_DEFS = {
  Status: { id: 'F_S', options: { Todo: 'O_st', 'In Progress': 'O_si', Done: 'O_sd' } },
  Priority: { id: 'F_P', options: { must: 'O_pm', should: 'O_ps', could: 'O_pc' } },
  Effort: { id: 'F_E', options: { S: 'O_es', M: 'O_em', L: 'O_el' } },
  Wave: { id: 'F_W', options: Object.fromEntries(WAVES.map((wave, index) => [wave, `O_w${index}`])) },
};
const fieldNodes = (defs = FIELD_DEFS) =>
  Object.entries(defs).map(([name, def]) => ({ id: def.id, name, options: Object.entries(def.options).map(([option, id]) => ({ id, name: option })) }));
const projectItem = (number, values = {}, extra = {}) => ({
  id: `I_${number}`,
  isArchived: false,
  content: { number, repository: { nameWithOwner: 'octo/repo' } },
  fieldValues: { nodes: Object.entries(values).map(([field, name]) => ({ name, field: { name: field } })) },
  ...extra,
});
const rawIssue = (number, extra = {}) => ({
  number,
  title: `Issue ${number}`,
  body: GOOD_BODY,
  state: 'open',
  state_reason: null,
  closed_at: null,
  user: { login: 'Octo-Owner' },
  labels: [],
  milestone: null,
  node_id: `N_${number}`,
  ...extra,
});
const rawLabels = (...names) => names.map((name) => ({ name }));
const argValue = (args, key) => args.find((arg) => arg.startsWith(`${key}=`))?.slice(key.length + 1);
const queryOf = (call) => (argValue(call.args, 'query') ?? (call.input ? JSON.parse(call.input).query : ''));
const isMutation = (call) => queryOf(call).startsWith('mutation');

// A fake `gh`: records argv, stdin and token of every call, and answers by what the call asks for.
function makeRunner({ issues = [], items = [], projectUrl = PROJECT_URL, itemValues = {}, failSet = () => false, abortAt = 0, statusPages = [[]], statusFail = null, statusError = null, archivedFor = {}, fieldDefs = FIELD_DEFS } = {}) {
  const calls = [];
  let sets = 0;
  const runner = (args, options = {}) => {
    calls.push({ args: [...args], input: options.input ?? null, token: options.token ?? null });
    if (args.includes('--paginate')) return JSON.stringify([issues]);
    const query = queryOf(calls.at(-1));
    if (query.startsWith('mutation')) {
      if (query.includes('addProjectV2ItemById')) return JSON.stringify({ data: { addProjectV2ItemById: { item: { id: `I_new_${argValue(args, 'contentId')}` } } } });
      if (query.includes('updateProjectV2ItemFieldValue')) {
        sets += 1;
        if (abortAt && sets === abortAt) throw new PlanningError('abort');
        if (failSet(argValue(args, 'itemId'), argValue(args, 'fieldId'), sets)) throw new Error('Command failed: gh api graphql SECRET-ARGV #12 Priority=should');
        return JSON.stringify({ data: { updateProjectV2ItemFieldValue: { projectV2Item: { id: argValue(args, 'itemId') } } } });
      }
      if (statusError) throw new Error(statusError);
      return JSON.stringify({ data: { statusUpdate: { statusUpdate: { id: 'SU_1' } } } });
    }
    if (query.includes('statusUpdates')) {
      if (statusFail === 'throw') throw new Error('Command failed: gh api graphql SECRET-READ');
      if (statusFail === 'errors') return JSON.stringify({ errors: [{ message: 'boom' }], data: null });
      const cursor = argValue(args, 'cursor');
      const index = cursor ? Number(cursor.slice(1)) : 0;
      const hasNextPage = statusFail === 'nocursor' ? true : index + 1 < statusPages.length;
      const endCursor = statusFail === 'nocursor' ? null : `c${index + 1}`;
      return JSON.stringify({ data: { node: { statusUpdates: { pageInfo: { hasNextPage, endCursor }, nodes: statusPages[index] ?? [] } } } });
    }
    if (query.includes('projectV2(number')) {
      return JSON.stringify({
        data: { user: { projectV2: { id: 'PVT1', url: projectUrl, fields: { nodes: [...fieldNodes(fieldDefs), {}] }, items: { pageInfo: { hasNextPage: false, endCursor: null }, nodes: items } } } },
      });
    }
    if (query.includes('projectItems')) {
      const entry = archivedFor[argValue(args, 'id')];
      if (entry === 'fail') throw new Error('Command failed: gh api graphql SECRET-ARCHIVED');
      if (entry === 'more') return JSON.stringify({ data: { node: { projectItems: { pageInfo: { hasNextPage: true }, nodes: [] } } } });
      if (entry === 'not-archived') return JSON.stringify({ data: { node: { projectItems: { pageInfo: { hasNextPage: false }, nodes: [{ isArchived: false, project: { id: 'PVT1' } }] } } } });
      const nodes = entry === undefined ? [] : [{ isArchived: true, project: { id: entry === true ? 'PVT1' : entry } }];
      return JSON.stringify({ data: { node: { projectItems: { pageInfo: { hasNextPage: false }, nodes } } } });
    }
    if (query.includes('node(id:$id)')) {
      const id = argValue(args, 'id');
      const values = itemValues[id] ?? Object.fromEntries((items.find((entry) => entry.id === id)?.fieldValues.nodes ?? []).map((node) => [node.field.name, node.name]));
      return JSON.stringify({ data: { node: { fieldValues: { nodes: Object.entries(values).map(([field, name]) => ({ name, field: { name: field } })) } } } });
    }
    throw new Error(`unexpected call ${args.join(' ')}`);
  };
  return { runner, calls, mutations: () => calls.filter(isMutation) };
}

function withRunner(fake, run) {
  setPlanningRunner(fake.runner);
  try {
    return run();
  } finally {
    setPlanningRunner(null);
  }
}
function inTmp(run) {
  const dir = mkdtempSync(join(tmpdir(), 'planning-'));
  try {
    return run(dir);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}
const ENV = { EVENT_NAME: 'workflow_dispatch', INPUT_DRY_RUN: 'false', VAR_DRY_RUN: '', GITHUB_REPOSITORY: 'octo/repo', REPO_OWNER: 'octo-owner', PROJECT_NUMBER: '2', GH_PROJECT_TOKEN: 'tok' };
const DRY_ENV = { ...ENV, INPUT_DRY_RUN: 'true' };
const readJson = (dir, name) => JSON.parse(readFileSync(join(dir, name), 'utf8'));
const mutationQueries = (calls) => calls.filter(isMutation).map(queryOf);
const MAX_SET = (fake) => fake.mutations().filter((call) => queryOf(call).includes('updateProjectV2ItemFieldValue'));
// Every -F argument must be a whole number; no string value may be sent with -F.
function assertSafeArgs(calls) {
  for (const call of calls) {
    call.args.forEach((arg, index) => {
      if (arg === '-F') assert.match(call.args[index + 1], /^[A-Za-z_]+=\d+$/, 'only whole numbers go in with -F');
    });
  }
}

test('step 5 shape contracts: a raw REST issue passes planning\'s normaliser into eligibleForProject, a raw Project into planProjectFields', () => {
  const normal = normaliseIssue(rawIssue(5, { labels: rawLabels('priority:should') }));
  assert.equal(eligibleForProject(normal, OWNER), true);
  assert.equal(normaliseIssue(rawIssue(6, { pull_request: {} })).isPullRequest, true);
  const fake = makeRunner({ items: [projectItem(5)] });
  withRunner(fake, () => {
    const project = readBacklogProject({ token: 't', owner: OWNER, number: '2', repository: 'octo/repo' });
    assert.deepEqual(project.items.get(5), { id: 'I_5', archived: false, values: {} });
    const plan = planSync({ issues: [normal], project, owner: OWNER });
    assert.deepEqual(plan.fills.map((fill) => [fill.issue, fill.field, fill.option, fill.optionId]), [[5, 'Priority', 'should', 'O_ps']]);
  });
  assertSafeArgs(fake.calls);
});

test('planSync never passes Status to the planner and drops a Status write the planner returns', () => {
  const normal = normaliseIssue(rawIssue(5, { labels: rawLabels('priority:should') }));
  const fake = makeRunner({ items: [projectItem(5)] });
  withRunner(fake, () => {
    const project = readBacklogProject({ token: 't', owner: OWNER, number: '2', repository: 'octo/repo' });
    const seen = [];
    const planner = ({ fields }) => {
      seen.push(Object.keys(fields));
      return [
        { field: 'Status', option: 'Todo', fieldId: 'F_S', optionId: 'O_st' },
        { field: 'Priority', option: 'should', fieldId: 'F_P', optionId: 'O_ps' },
      ];
    };
    const plan = planSync({ issues: [normal], project, owner: OWNER, planner });
    assert.deepEqual(plan.fills.map((fill) => fill.field), ['Priority']);
    assert.ok(seen.length > 0 && seen.every((keys) => !keys.includes('Status')));
  });
});

test('runSync writes only Priority, Effort and Wave, from exact labels and milestone, never Status', () => {
  const fake = makeRunner({
    issues: [rawIssue(5, { labels: rawLabels('priority:should', 'effort:M'), milestone: { title: 'Wave 2' } }), rawIssue(6, { labels: rawLabels('priority:must'), milestone: { title: 'Wave 2 (old)' } })],
    items: [projectItem(5), projectItem(6)],
  });
  inTmp((dir) => withRunner(fake, () => runSync({ env: ENV, outDir: dir })));
  const sets = MAX_SET(fake).map((call) => [argValue(call.args, 'itemId'), argValue(call.args, 'fieldId'), argValue(call.args, 'optionId')]);
  assert.deepEqual(sets, [
    ['I_5', 'F_P', 'O_ps'],
    ['I_5', 'F_E', 'O_em'],
    ['I_5', 'F_W', 'O_w2'],
    ['I_6', 'F_P', 'O_pm'],
  ]);
  assertSafeArgs(fake.calls);
});

test('runSync in a dry run makes no mutation and reports what it would do', () => {
  const fake = makeRunner({ issues: [rawIssue(5, { labels: rawLabels('priority:should') }), rawIssue(6)], items: [projectItem(5)] });
  inTmp((dir) => {
    withRunner(fake, () => runSync({ env: DRY_ENV, outDir: dir }));
    assert.equal(fake.mutations().length, 0);
    const writes = readJson(dir, 'writes.json');
    assert.deepEqual(writes.sync, { complete: true, state: 'complete', added: 1, filled: 1, deferred: 0, deferredIssues: 0, failed: 0, unmatched: 0, errorClass: null });
    assert.deepEqual(writes.writes, ['#6 would add', '#5 would fill Priority=should']);
  });
});

test('runSync does not write a field the live re-read shows as set, and re-reads an added item before filling', () => {
  const fake = makeRunner({
    issues: [rawIssue(5, { labels: rawLabels('priority:should', 'effort:M'), milestone: { title: 'Wave 1' } }), rawIssue(6, { labels: rawLabels('priority:should') })],
    items: [projectItem(5)],
    itemValues: { I_5: { Priority: 'could', Wave: 'Wave 2' }, I_new_N_6: { Status: 'Todo', Priority: 'must' } },
  });
  inTmp((dir) => withRunner(fake, () => runSync({ env: ENV, outDir: dir })));
  assert.deepEqual(mutationQueries(fake.calls).map((query) => query.slice(0, 40)), [
    MUTATIONS[0].slice(0, 40),
    MUTATIONS[1].slice(0, 40),
  ]);
  const set = MAX_SET(fake);
  assert.deepEqual(set.map((call) => argValue(call.args, 'fieldId')), ['F_E']);
});

test('runSync leaves PRs, closed and non-owner issues alone and fills no item of such an issue', () => {
  const fake = makeRunner({
    issues: [
      rawIssue(1, { pull_request: {} }),
      rawIssue(2, { state: 'closed' }),
      rawIssue(3, { user: { login: 'someone-else' } }),
      rawIssue(4),
      rawIssue(12, { user: { login: 'someone-else' }, labels: rawLabels('priority:should') }),
      rawIssue(13, { state: 'closed', labels: rawLabels('priority:should') }),
    ],
    items: [projectItem(12), projectItem(13)],
  });
  inTmp((dir) => withRunner(fake, () => runSync({ env: ENV, outDir: dir })));
  const mutations = fake.mutations();
  assert.equal(mutations.length, 1);
  assert.equal(argValue(mutations[0].args, 'contentId'), 'N_4');
});

test('runSync skips archived items and matches the repository case-insensitively', () => {
  const fake = makeRunner({
    issues: [rawIssue(5, { labels: rawLabels('priority:should') }), rawIssue(8, { labels: rawLabels('priority:should') })],
    items: [projectItem(5, {}, { isArchived: true }), projectItem(8, {}, { content: { number: 8, repository: { nameWithOwner: 'OCTO/Repo' } } })],
  });
  inTmp((dir) => withRunner(fake, () => runSync({ env: ENV, outDir: dir })));
  assert.deepEqual(fake.mutations().map((call) => argValue(call.args, 'itemId') ?? argValue(call.args, 'contentId')), ['I_8']);
});

test('runSync reads no issue, item or value from model.json', () => {
  const issues = [rawIssue(5, { labels: rawLabels('priority:should') }), rawIssue(6)];
  const run = (prepare) =>
    inTmp((dir) => {
      prepare(dir);
      const fake = makeRunner({ issues, items: [projectItem(5)] });
      withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
      return mutationQueries(fake.calls).concat(fake.mutations().map((call) => call.args.join(' ')));
    });
  const absent = run(() => {});
  const tampered = run((dir) => writeFileSync(join(dir, 'model.json'), JSON.stringify({ issues: [{ number: 99, nodeId: 'N_99', labels: ['priority:must'] }], items: { 99: 'I_99' } })));
  assert.deepEqual(tampered, absent);
});

test('the write budget counts attempts: adds first, the highest issue numbers are deferred, a dry run reports the same', () => {
  const fresh = Array.from({ length: 10 }, (_, i) => rawIssue(i + 1));
  const known = Array.from({ length: 50 }, (_, i) => rawIssue(101 + i, { labels: rawLabels('priority:should') }));
  const items = known.map((raw) => projectItem(raw.number));
  const live = makeRunner({ issues: [...fresh, ...known], items });
  inTmp((dir) => {
    withRunner(live, () => runSync({ env: ENV, outDir: dir }));
    assert.equal(live.mutations().length, MAX_PROJECT_WRITES);
    assert.ok(live.mutations().slice(0, 10).every((call) => queryOf(call).includes('addProjectV2ItemById')));
    const writes = readJson(dir, 'writes.json');
    assert.deepEqual(writes.sync, { complete: true, state: 'complete', added: 10, filled: 39, deferred: 11, deferredIssues: 11, failed: 0, unmatched: 0, errorClass: null });
    assert.deepEqual(readJson(dir, 'sync-items.json').lines.at(-1), `deferred issues: ${Array.from({ length: 11 }, (_, i) => `#${140 + i}`).join(', ')}`);
  });
  const dry = makeRunner({ issues: [...fresh, ...known], items });
  inTmp((dir) => {
    withRunner(dry, () => runSync({ env: DRY_ENV, outDir: dir }));
    assert.equal(dry.mutations().length, 0);
    const { sync } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.added, sync.filled, sync.deferred], [10, 39, 11]);
  });
});

test('the cap is 49 sync writes plus 1 status update, 50 in all', () => {
  assert.equal(MAX_PROJECT_WRITES, 49);
  const run = status({ now: T(6) });
  assert.equal(run.statusMutations.length, 1, 'the status update is its own single write');
});

test('failed mutations count against the budget: at most MAX_PROJECT_WRITES attempts, failed equals attempted', () => {
  const known = Array.from({ length: 60 }, (_, i) => rawIssue(101 + i, { labels: rawLabels('priority:should') }));
  const fake = makeRunner({ issues: known, items: known.map((raw) => projectItem(raw.number)), failSet: () => true });
  inTmp((dir) => {
    withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
    assert.equal(fake.mutations().length, MAX_PROJECT_WRITES);
    const { sync } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.filled, sync.failed, sync.deferred, sync.complete, sync.errorClass], [0, MAX_PROJECT_WRITES, 60 - MAX_PROJECT_WRITES, true, 'gh-failed']);
  });
});

test('a partial sync leaves its counts with complete: false, and the status step keeps and renders them', () => {
  const issues = [rawIssue(5, { labels: rawLabels('priority:should') }), rawIssue(6, { labels: rawLabels('priority:should') }), rawIssue(7, { labels: rawLabels('priority:should') })];
  const items = issues.map((raw) => projectItem(raw.number));
  const fake = makeRunner({ issues, items, failSet: (_item, _field, count) => count === 1, abortAt: 3 });
  inTmp((dir) => {
    assert.throws(() => withRunner(fake, () => runSync({ env: ENV, outDir: dir })), PlanningError);
    const { sync } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.complete, sync.state, sync.filled, sync.failed], [false, 'incomplete', 1, 1]);
    assert.ok(existsSync(join(dir, 'sync-items.json')));
    writeCollected(dir, build([issue(1, ['needs-human-decision'])]));
    const status = withRunner(makeRunner({ items }), () => runStatusUpdate({ env: DRY_ENV, outDir: dir, now: new Date(win.weekEnd.getTime() + 6 * 3600000) }));
    assert.match(status.summary, /sync: incomplete, would add 0, would fill 1, deferred 0 writes for 0 issues, failed 1/);
    assert.deepEqual(readJson(dir, 'writes.json').sync, sync);
  });
});

test('a missing sync result renders as not available, never as zero counts', () => {
  inTmp((dir) => {
    writeCollected(dir, build([issue(1, ['needs-human-decision'])]));
    const status = withRunner(makeRunner(), () => runStatusUpdate({ env: DRY_ENV, outDir: dir, now: new Date(win.weekEnd.getTime() + 6 * 3600000) }));
    assert.match(status.summary, /sync: not available/);
    assert.doesNotMatch(status.summary, /added 0/);
    assert.equal(readJson(dir, 'writes.json').sync.state, 'not available');
  });
});

test('a Project that is not the backlog stops both commands before any write', () => {
  const wrong = { projectUrl: 'https://github.com/users/octo-owner/projects/3', issues: [rawIssue(5)] };
  inTmp((dir) => {
    const sync = makeRunner(wrong);
    assert.throws(() => withRunner(sync, () => runSync({ env: ENV, outDir: dir })), PlanningError);
    assert.equal(sync.mutations().length, 0);
    writeCollected(dir, build([issue(1)]));
    const status = makeRunner(wrong);
    assert.throws(() => withRunner(status, () => runStatusUpdate({ env: ENV, outDir: dir, now: new Date(win.weekEnd.getTime() + 3600000) })), PlanningError);
    assert.equal(status.mutations().length, 0);
    assert.equal(status.calls.filter((call) => queryOf(call).includes('statusUpdates')).length, 0);
  });
});

test('both commands throw before any call when EVENT_NAME is missing or not schedule or workflow_dispatch', () => {
  for (const eventName of [undefined, '', 'push', 'issues']) {
    const env = { ...ENV, EVENT_NAME: eventName, VAR_DRY_RUN: 'false' };
    const fake = makeRunner({ issues: [rawIssue(5)] });
    inTmp((dir) => {
      assert.throws(() => withRunner(fake, () => runSync({ env, outDir: dir })), PlanningError);
      assert.throws(() => withRunner(fake, () => runStatusUpdate({ env, outDir: dir, now: new Date() })), PlanningError);
    });
    assert.equal(fake.calls.length, 0);
  }
  assert.throws(() => readPlanningEnv({ ...ENV, GH_PROJECT_TOKEN: '' }), PlanningError);
});

test('readPlanningEnv: manual runs follow the input, scheduled runs are dry unless the variable is exactly false', () => {
  assert.equal(readPlanningEnv({ ...ENV, INPUT_DRY_RUN: 'false' }).dryRun, false);
  assert.equal(readPlanningEnv({ ...ENV, INPUT_DRY_RUN: 'true', VAR_DRY_RUN: 'false' }).dryRun, true);
  assert.equal(readPlanningEnv({ ...ENV, EVENT_NAME: 'schedule', VAR_DRY_RUN: '' }).dryRun, true);
  assert.equal(readPlanningEnv({ ...ENV, EVENT_NAME: 'schedule', VAR_DRY_RUN: 'false' }).dryRun, false);
});

// ---- step 5: status update ----

const writeCollected = (dir, model, { prs = [], window = win, facts = {} } = {}) =>
  writeFileSync(join(dir, 'model.json'), JSON.stringify(serializeCollected({ window, model, prs, facts: { ...baseFacts(model), ...facts } })));
const T = (hours) => new Date(win.weekEnd.getTime() + hours * 3600000);
const existing = (extra = {}) => ({ id: 'SU_9', body: [MARKER, 'Week of 2026-11-30', '', 'old', '', '### Project writes', '- sync: added 0, filled 0, deferred 0, failed 0', ''].join('\n'), startDate: '2026-11-30', createdAt: at(1), ...extra });
function status({ pages = [[]], now = T(6), env = ENV, fakeOver = {}, items = [], prepare = () => {}, model = build([issue(1, ['needs-human-decision'])]) } = {}) {
  const fake = makeRunner({ statusPages: pages, items, ...fakeOver });
  return inTmp((dir) => {
    writeCollected(dir, model);
    prepare(dir);
    let result;
    let error = null;
    try {
      result = withRunner(fake, () => runStatusUpdate({ env, outDir: dir, now }));
    } catch (thrown) {
      error = thrown;
    }
    const files = ['report.md', 'writes.json'].map((name) => (existsSync(join(dir, name)) ? readFileSync(join(dir, name), 'utf8') : ''));
    return { fake, result, error, files, statusMutations: fake.mutations() };
  });
}
const statusInput = (call) => JSON.parse(call.input).variables.input;

test('postingDecision and findThisWeeksUpdate: posting period, 24-hour freeze, three-way match', () => {
  const found = existing();
  assert.equal(postingDecision({ now: T(23.99), window: win, existing: found }), 'update');
  assert.equal(postingDecision({ now: T(24), window: win, existing: found }), 'frozen');
  assert.equal(postingDecision({ now: T(36), window: win, existing: found }), 'frozen');
  assert.equal(postingDecision({ now: T(24 * 7 - 1), window: win, existing: found }), 'frozen');
  assert.equal(postingDecision({ now: T(72), window: win, existing: null }), 'create');
  assert.equal(postingDecision({ now: T(0), window: win, existing: null }), 'create');
  assert.equal(postingDecision({ now: T(24 * 7), window: win, existing: null }), 'outside posting period');
  assert.equal(postingDecision({ now: T(-1), window: win, existing: found }), 'outside posting period');
  assert.equal(findThisWeeksUpdate([found], win), found);
  assert.equal(findThisWeeksUpdate([existing({ body: `${MARKER}\r\nWeek of 2026-11-30\r\nold` })], win).id, 'SU_9');
  assert.equal(findThisWeeksUpdate([existing({ body: [MARKER, 'Week of 2026-11-23', 'old'].join('\n') })], win), undefined, 'line 2 differs');
  assert.equal(findThisWeeksUpdate([existing({ startDate: '2026-11-23' })], win), undefined, 'startDate differs');
  assert.equal(findThisWeeksUpdate([existing({ body: ['Someone wrote this', 'Week of 2026-11-30'].join('\n') })], win), undefined, 'no marker');
});

test('status update: one create, with the project id, no status value and the body on stdin only', () => {
  const run = status({ now: T(6) });
  assert.equal(run.statusMutations.length, 1);
  const [call] = run.statusMutations;
  assert.deepEqual(call.args, ['api', 'graphql', '--input', '-']);
  const input = statusInput(call);
  assert.deepEqual(Object.keys(input).sort(), ['body', 'projectId', 'startDate']);
  assert.equal(input.projectId, 'PVT1');
  assert.equal(input.startDate, '2026-11-30');
  assert.equal(input.body.split('\n')[1], 'Week of 2026-11-30');
  assert.doesNotMatch(JSON.stringify(call.input), /"status"\s*:/);
  assert.equal(run.result.outcome, 'created');
  for (const entry of run.fake.calls) assert.ok(!entry.args.some((arg) => arg.includes('Week of')), 'the body is never in argv');
  assertSafeArgs(run.fake.calls);
  const sent = run.fake.calls.filter((entry) => queryOf(entry).includes('statusUpdates'));
  assert.match(queryOf(sent[0]), /orderBy:\{field:CREATED_AT,direction:DESC\}/);
});

test('status update: the same week updates, within 24 hours of weekEnd only', () => {
  const update = status({ pages: [[existing()]], now: T(23.9) });
  assert.equal(update.statusMutations.length, 1);
  assert.deepEqual(Object.keys(statusInput(update.statusMutations[0])).sort(), ['body', 'statusUpdateId']);
  assert.equal(statusInput(update.statusMutations[0]).statusUpdateId, 'SU_9');
  assert.equal(update.result.outcome, 'updated');
  for (const hours of [24, 36, 24 * 7 - 1]) {
    const frozen = status({ pages: [[existing()]], now: T(hours) });
    assert.equal(frozen.statusMutations.length, 0, `${hours}h`);
    assert.equal(frozen.result.outcome, 'update frozen');
  }
  const late = status({ pages: [[]], now: T(24 * 3) });
  assert.equal(late.statusMutations.length, 1);
  assert.equal(late.result.outcome, 'created');
});

test('status update: outside the posting period nothing is posted, and line 2 comes from the collected week', () => {
  for (const now of [T(24 * 7), T(24 * 14), T(-1)]) {
    const run = status({ now });
    assert.equal(run.statusMutations.length, 0);
    assert.equal(run.result.outcome, 'outside posting period');
  }
  const run = status({ now: T(24 * 3) }); // the clock's week would start a week later than the collected one
  assert.equal(statusInput(run.statusMutations[0]).body.split('\n')[1], 'Week of 2026-11-30');
});

test('status update: a marker update of another week, another startDate, or without the marker is never updated', () => {
  const cases = [
    existing({ body: [MARKER, 'Week of 2026-11-23', 'old'].join('\n') }),
    existing({ startDate: '2026-11-23' }),
    existing({ body: ['Written by the owner', 'Week of 2026-11-30'].join('\n') }),
  ];
  for (const found of cases) {
    const run = status({ pages: [[found]], now: T(6) });
    assert.equal(run.statusMutations.length, 1);
    assert.ok(queryOf(run.statusMutations[0]).includes('createProjectV2StatusUpdate'));
  }
  const crlf = status({ pages: [[existing({ body: `${MARKER}\r\nWeek of 2026-11-30\r\nold\r\n### Project writes\r\n- sync: added 0, filled 0, deferred 0, failed 0` })]], now: T(6) });
  assert.ok(queryOf(crlf.statusMutations[0]).includes('updateProjectV2StatusUpdate'));
});

test('status update: this week\'s update on page 2 is found, and paging stops at the first page older than the week', () => {
  const other = { id: 'SU_8', body: 'x', startDate: '2026-11-16', createdAt: at(2) };
  const run = status({ pages: [[other], [existing({ createdAt: new Date(win.weekStart.getTime() - 3600000).toISOString() })], [existing({ id: 'SU_X' })]], now: T(6) });
  assert.equal(statusInput(run.statusMutations[0]).statusUpdateId, 'SU_9');
  assert.equal(run.fake.calls.filter((call) => queryOf(call).includes('statusUpdates')).length, 2);
});

test('status update: a failed or partial statusUpdates read fails the step and posts nothing', () => {
  for (const statusFail of ['throw', 'errors', 'nocursor']) {
    const run = status({ fakeOver: { statusFail }, now: T(6) });
    assert.ok(run.error instanceof PlanningError, statusFail);
    assert.doesNotMatch(run.error.message, /SECRET/, statusFail);
    assert.equal(run.statusMutations.length, 0, statusFail);
  }
});

test('status update: an API error is not retried, and leaks nothing into the files', () => {
  const run = status({ fakeOver: { statusError: 'status required SECRET-BODY #1 Issue 1' }, now: T(6) });
  assert.ok(run.error instanceof PlanningError);
  assert.equal(run.statusMutations.length, 1, 'no second attempt, with or without a value');
  assert.doesNotMatch(run.error.message, /SECRET|#1|Issue 1/);
  for (const text of run.files) assert.doesNotMatch(text, /SECRET|Issue 1/);
  assert.equal(JSON.parse(run.files[1]).status, 'failed');
});

test('status update: a dry run posts nothing and writes the full body to the report', () => {
  const run = status({ env: DRY_ENV, now: T(6) });
  assert.equal(run.statusMutations.length, 0);
  assert.equal(run.result.outcome, 'dry run, nothing written');
  assert.match(run.files[0], /needs-human-decision: #1 Issue 1/);
});

test('live runs, scheduled or manual, print counts only; scheduled runs with the variable unset are dry runs', () => {
  const manualLive = status({ env: ENV, now: T(6) });
  const scheduledLive = status({ env: { ...ENV, EVENT_NAME: 'schedule', VAR_DRY_RUN: 'false' }, now: T(6) });
  const frozen = status({ env: ENV, pages: [[existing()]], now: T(30) });
  for (const run of [manualLive, scheduledLive, frozen]) {
    for (const text of [run.result.summary, ...run.files]) assert.doesNotMatch(text, /Issue 1|#1 /);
  }
  assert.match(frozen.result.summary, /update frozen/);
  const scheduledDry = status({ env: { ...ENV, EVENT_NAME: 'schedule', VAR_DRY_RUN: '' }, now: T(6) });
  assert.match(scheduledDry.files[0], /needs-human-decision: #1 Issue 1/);
});

test('a live run puts its per-item fills only in the private status body', () => {
  const issues = [rawIssue(12, { labels: rawLabels('priority:should') })];
  const fake = makeRunner({ issues, items: [projectItem(12)] });
  inTmp((dir) => {
    withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
    writeCollected(dir, build([issue(1)]));
    const sent = makeRunner({ items: [projectItem(12, { Priority: 'should' })] });
    const result = withRunner(sent, () => runStatusUpdate({ env: ENV, outDir: dir, now: T(6) }));
    const body = statusInput(sent.mutations()[0]).body;
    assert.match(body, /### Project writes\n- sync: added 0, filled 1, deferred 0 writes for 0 issues, failed 0\n- #12 Priority=should/);
    for (const name of ['report.md', 'writes.json']) assert.doesNotMatch(readFileSync(join(dir, name), 'utf8'), /Priority=should|#12/);
    assert.doesNotMatch(result.summary, /Priority=should|#12/);
    assert.deepEqual(UPLOAD_PATHS, ['report.md', 'writes.json']);
  });
});

test('an item added in this run is not listed as Status drift', () => {
  const model = build([issue(5), issue(6)]);
  const run = status({
    env: DRY_ENV,
    model,
    items: [projectItem(5), projectItem(6)],
    prepare: (dir) => writeFileSync(join(dir, 'sync-items.json'), JSON.stringify({ lines: ['#5 added'], added: [5] })),
  });
  assert.match(run.files[0], /- #6 expected Todo, is empty/);
  assert.doesNotMatch(run.files[0], /#5 expected/);
});

test('the mutation allowlist: exactly four mutation strings exist, and every mutation sent is one of them', () => {
  assert.equal(MUTATIONS.length, 4);
  const source = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '..', 'issue-planning.mjs'), 'utf8');
  // Any string literal that starts a GraphQL mutation counts, with or without variables: `mutation(`, `mutation {`,
  // `mutation{`, `mutation Name`.
  assert.equal((source.match(/['"`]\s*mutation[\s({]/g) ?? []).length, 4);
  const run = status({ now: T(6) });
  const fake = makeRunner({ issues: [rawIssue(1), rawIssue(5, { labels: rawLabels('priority:should') })], items: [projectItem(5)] });
  inTmp((dir) => withRunner(fake, () => runSync({ env: ENV, outDir: dir })));
  for (const query of [...mutationQueries(run.fake.calls), ...mutationQueries(fake.calls)]) assert.ok(MUTATIONS.includes(query));
});

test('a leaked error text never reaches the sync results of a live run', () => {
  const known = [rawIssue(12, { labels: rawLabels('priority:should') })];
  const fake = makeRunner({ issues: known, items: [projectItem(12)], failSet: () => true });
  inTmp((dir) => {
    withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
    assert.doesNotMatch(readFileSync(join(dir, 'writes.json'), 'utf8'), /SECRET|#12|Priority/);
  });
});

// ---- step 5b: collect access layer ----

function restRunner(routes) {
  const calls = [];
  const runner = (args, options = {}) => {
    calls.push({ args: [...args], input: options.input ?? null });
    const path = args.at(-1);
    const route = Object.entries(routes).find(([needle]) => path.includes(needle));
    if (!route) throw new Error(`unexpected ${args.join(' ')}`);
    const value = typeof route[1] === 'function' ? route[1](args) : route[1];
    return JSON.stringify(value);
  };
  return { runner, calls };
}
const asRest = (fake, run) => withRunner({ runner: fake.runner }, run);

test('listOwnerIssues reads open issues, and closed ones only when closed inside the window; PRs stay flagged', () => {
  const fake = restRunner({
    'state=open': [[rawIssue(1), rawIssue(2, { pull_request: {} })], [rawIssue(3)]],
    'state=closed': [[rawIssue(4, { state: 'closed', closed_at: at(-30), state_reason: 'completed' }), rawIssue(5, { state: 'closed', closed_at: at(-24 * 9) })]],
  });
  const issues = asRest(fake, () => listOwnerIssues({ repository: 'octo/repo', owner: OWNER, window: win }));
  assert.deepEqual(issues.map((entry) => [entry.number, entry.isPullRequest]), [[1, false], [2, true], [3, false], [4, false]]);
  assert.equal(issues.find((entry) => entry.number === 4).stateReason, 'completed');
  const paths = fake.calls.map((call) => call.args.at(-1));
  assert.ok(paths.every((path) => path.includes('creator=octo-owner')));
  assert.ok(paths.some((path) => path.includes('state=closed') && path.includes('since=2026-11-30T00:00:00Z')));
  assert.equal(asRest(restRunner({ 'state=open': [[rawIssue(1)]] }), () => listOwnerIssues({ repository: 'octo/repo', owner: OWNER })).length, 1);
});

test('listEventsInWindow reads every page and keeps only closed and unlabeled events inside the window', () => {
  const event = (name, hours, extra = {}) => ({ event: name, created_at: at(hours), actor: { login: 'github-actions' }, ...extra });
  const fake = restRunner({
    '/events': [
      [event('closed', -30), event('labeled', -30, { label: { name: 'x' } })],
      [event('unlabeled', -20, { label: { name: 'blocked:external' } }), event('closed', -24 * 9), event('unlabeled', 3, { label: { name: 'y' } })],
    ],
  });
  const events = asRest(fake, () => listEventsInWindow({ repository: 'octo/repo', number: 7, window: win }));
  assert.deepEqual(events, [
    { event: 'closed', label: undefined, actor: 'github-actions', at: at(-30) },
    { event: 'unlabeled', label: 'blocked:external', actor: 'github-actions', at: at(-20) },
  ]);
});

test('listClosingComments keeps author, time and the first line only', () => {
  const fake = restRunner({ '/comments': [[{ user: { login: 'a' }, created_at: at(-1), body: `${MARKER}\nSECRET rest` }]] });
  const comments = asRest(fake, () => listClosingComments({ repository: 'octo/repo', number: 7 }));
  assert.deepEqual(comments, [{ author: 'a', at: at(-1), body: MARKER }]);
});

test('listOwnerPrs maps raw pulls to the gh pr list shape, fails closed on cross-repository, and stops at old closed pulls', () => {
  const pull = (number, extra = {}) => ({
    number,
    title: `PR ${number}`,
    state: 'open',
    draft: true,
    merged_at: null,
    updated_at: at(-1),
    user: { login: 'Octo-Owner' },
    body: 'Fixes #1',
    head: { ref: `ci/${number}-x`, repo: { full_name: 'octo/repo' } },
    base: { repo: { full_name: 'octo/repo' } },
    ...extra,
  });
  const fake = restRunner({
    'state=open': [[pull(1), pull(2, { head: { ref: 'x', repo: null } })]],
    'state=closed': (args) => (args.at(-1).includes('page=1') ? [pull(3, { state: 'closed', merged_at: at(-5) }), pull(4, { state: 'closed', updated_at: at(-24 * 9) })] : [pull(5, { state: 'closed' })]),
  });
  const prs = asRest(fake, () => listOwnerPrs({ repository: 'octo/repo', window: win }));
  assert.deepEqual(prs.map((entry) => [entry.number, entry.state, entry.isCrossRepository]), [[1, 'OPEN', false], [2, 'OPEN', true], [3, 'MERGED', false], [4, 'CLOSED', false]]);
  assert.deepEqual(prs[0], { number: 1, title: 'PR 1', state: 'OPEN', author: { login: 'Octo-Owner' }, isDraft: true, isCrossRepository: false, body: 'Fixes #1', headRefName: 'ci/1-x', mergedAt: null });
  assert.equal(fake.calls.filter((call) => call.args.at(-1).includes('state=closed')).length, 1, 'paging stops at the first page that reaches an old pull');
});

test('findUpstreamRun uses the lock file names, the documented created range, and the week window', () => {
  assert.deepEqual(UPSTREAM_WORKFLOWS, ['issue-housekeeping.lock.yml', 'issue-external-blockers.lock.yml']);
  const run = (id, hours) => ({ id, created_at: at(hours), conclusion: 'success', head_branch: 'main', event: 'schedule' });
  const fake = restRunner({ '/runs': { workflow_runs: [run(1, -40), run(2, 0), run(3, 4), run(4, -24 * 8), run(5, -20)] } });
  const found = asRest(fake, () => findUpstreamRun({ repository: 'octo/repo', workflowFile: UPSTREAM_WORKFLOWS[0], window: win }));
  assert.equal(found.id, 5);
  const path = fake.calls[0].args.at(-1);
  assert.match(path, /^repos\/octo\/repo\/actions\/workflows\/issue-housekeeping\.lock\.yml\/runs\?/);
  assert.match(path, /created=2026-11-30T00:00:00Z\.\.2026-12-07T00:00:00Z/);
  assert.equal(asRest(restRunner({ '/runs': { workflow_runs: [] } }), () => findUpstreamRun({ repository: 'octo/repo', workflowFile: UPSTREAM_WORKFLOWS[1], window: win })), null);
});

test('listRunJobs, listSubIssues and listBlockedBy read the documented shapes', async () => {
  const jobs = asRest(restRunner({ '/jobs': { jobs: [{ name: 'agent', conclusion: 'skipped', id: 1 }, { name: 'x', conclusion: null }] } }), () => listRunJobs({ repository: 'octo/repo', runId: 42 }));
  assert.deepEqual(jobs, [{ name: 'agent', conclusion: 'skipped' }, { name: 'x', conclusion: null }]);
  const answering = restRunner({ '/jobs': { jobs: [] } });
  assert.throws(() => asRest(answering, () => listRunJobs({ repository: 'octo/repo', runId: '42; rm' })), PlanningError);
  assert.equal(answering.calls.length, 0, 'an invalid run id makes no call');
  const subs = asRest(restRunner({ '/sub_issues': [[{ number: 9, state: 'closed', closed_at: at(-3), title: 'x' }]] }), () => listSubIssues({ repository: 'octo/repo', number: 8 }));
  assert.deepEqual(subs, [{ number: 9, state: 'closed', closedAt: at(-3) }]);
  const api = { blockedBy: async (number) => [blocker(number + 1)] };
  assert.deepEqual(await listBlockedBy({ repository: 'octo/repo', number: 3, api }), [blocker(4)]);
});

test('downloadArtifact reads the named file, and an error or a missing file is null, never an empty list', () => {
  inTmp((dir) => {
    const ok = (args) => {
      assert.deepEqual(args.slice(0, 2), ['run', 'download']);
      assert.deepEqual(args.slice(2), ['42', '-R', 'octo/repo', '-n', 'issue-housekeeping-report', '-D', join(dir, 'a')]);
      mkdirSyncFor(join(dir, 'a'));
      writeFileSync(join(dir, 'a', 'report.json'), JSON.stringify({ staleClaims: [] }));
      return '';
    };
    const parsed = withRunner({ runner: ok }, () => downloadArtifact({ repository: 'octo/repo', runId: 42, name: 'issue-housekeeping-report', file: 'report.json', dir: join(dir, 'a') }));
    assert.deepEqual(parsed, { staleClaims: [] });
    const failing = () => {
      throw new Error('Command failed SECRET');
    };
    assert.equal(withRunner({ runner: failing }, () => downloadArtifact({ repository: 'octo/repo', runId: 42, name: 'n', file: 'f.json', dir: join(dir, 'b') })), null);
    assert.equal(withRunner({ runner: () => '' }, () => downloadArtifact({ repository: 'octo/repo', runId: 42, name: 'n', file: 'missing.json', dir: join(dir, 'c') })), null);
  });
});

function mkdirSyncFor(path) {
  mkdirSync(path, { recursive: true });
}

test('unmatched counts a milestone named Wave N that is not an option of the Project, and fills nothing for it', () => {
  const fake = makeRunner({
    issues: [rawIssue(5, { milestone: { title: 'Wave 9' } }), rawIssue(6, { milestone: { title: 'Wave 1' } }), rawIssue(7, { milestone: { title: 'Wave 9' } })],
    items: [projectItem(5), projectItem(6), projectItem(7, { Wave: 'Wave 2' })],
  });
  inTmp((dir) => {
    withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
    assert.equal(readJson(dir, 'writes.json').sync.unmatched, 1, 'an item whose Wave is set is not unmatched');
    assert.deepEqual(MAX_SET(fake).map((call) => argValue(call.args, 'itemId')), ['I_6']);
  });
});

test('a Project read without data stops the sync, and an add without an item id counts as failed and fills nothing', () => {
  for (const response of [{ data: { user: null } }, { data: { user: { projectV2: { id: 'PVT1', url: PROJECT_URL, fields: { nodes: [] } } } } }]) {
    inTmp((dir) => {
      const empty = { runner: () => JSON.stringify(response), calls: [] };
      assert.throws(() => withRunner(empty, () => runSync({ env: ENV, outDir: dir })), PlanningError);
      assert.equal(readJson(dir, 'writes.json').sync.complete, false);
    });
  }
  const base = makeRunner({ issues: [rawIssue(5, { labels: rawLabels('priority:should') })] });
  const noId = { runner: (args, options) => (queryOf({ args, input: options?.input }).includes('addProjectV2ItemById') ? JSON.stringify({ data: {} }) : base.runner(args, options)) };
  inTmp((dir) => {
    withRunner(noId, () => runSync({ env: ENV, outDir: dir }));
    const { sync } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.added, sync.failed, sync.filled, sync.complete], [0, 1, 0, true]);
    assert.equal(MAX_SET(base).length, 0);
  });
});

test('a failed live re-read counts as an attempt and as failed, and the deferral line lists each issue once, ascending', () => {
  const known = Array.from({ length: 60 }, (_, i) => rawIssue(101 + i, { labels: rawLabels('priority:should') }));
  const base = makeRunner({ issues: known, items: known.map((raw) => projectItem(raw.number)) });
  // The item re-read only: the stored status update is read through `node(id:$id)` too, and must stay readable.
  const unreadable = { runner: (args, options) => (queryOf({ args, input: options?.input }).includes('node(id:$id)') && !queryOf({ args, input: options?.input }).includes('statusUpdates') ? (() => { throw new Error('boom'); })() : base.runner(args, options)) };
  inTmp((dir) => {
    withRunner(unreadable, () => runSync({ env: ENV, outDir: dir }));
    const { sync } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.failed, sync.deferred, sync.filled, sync.errorClass], [MAX_PROJECT_WRITES, 60 - MAX_PROJECT_WRITES, 0, 'gh-failed']);
  });
  const many = Array.from({ length: 52 }, (_, i) => rawIssue(i + 1, { labels: rawLabels('priority:should', 'effort:M') }));
  inTmp((dir) => {
    withRunner(makeRunner({ issues: many }), () => runSync({ env: DRY_ENV, outDir: dir }));
    const { sync, writes } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.added, sync.filled, sync.deferred], [MAX_PROJECT_WRITES, 0, 156 - MAX_PROJECT_WRITES]);
    assert.equal(writes.at(-1), `deferred issues: ${Array.from({ length: 52 }, (_, i) => `#${i + 1}`).join(', ')}`);
  });
});

test('collect needs no Project token, writes model.json from live reads, and the status step can read it back', async () => {
  const minutesBefore = (iso, minutes) => new Date(Date.parse(iso) - minutes * 60000).toISOString();
  const fake = restRunner({
    'issues?state=open': [[rawIssue(1, { milestone: { title: 'Wave 1' }, updated_at: at(-1) }), rawIssue(3, { updated_at: at(-24 * 10) }), rawIssue(9, { pull_request: {} })]],
    'issues?state=closed': [[rawIssue(2, { state: 'closed', state_reason: 'completed', closed_at: at(-30), updated_at: at(-30) })]],
    '/issues/2/events': [[{ event: 'closed', created_at: at(-30), actor: { login: 'github-actions' } }]],
    '/issues/1/events': [[]],
    '/issues/2/comments': [[{ user: { login: 'github-actions' }, created_at: minutesBefore(at(-30), 3), body: `${MARKER}\nrest` }]],
    'pulls?state=open': [[]],
    'pulls?state=closed': [],
    '/jobs': { jobs: [{ name: 'agent', conclusion: 'skipped' }] },
    '/runs': { workflow_runs: [{ id: 77, created_at: at(-20), conclusion: 'success', head_branch: 'main', event: 'schedule' }] },
    'issue-housekeeping-report': (args) => {
      mkdirSyncFor(args.at(-1));
      writeFileSync(join(args.at(-1), 'report.json'), JSON.stringify({ dryRun: true, claimTimeUnknown: [1] }));
      return '';
    },
  });
  const env = { EVENT_NAME: 'workflow_dispatch', GITHUB_REPOSITORY: 'octo/repo', REPO_OWNER: 'octo-owner' };
  const blockedBy = [];
  const api = { blockedBy: async (number) => (blockedBy.push(number), []) };
  const dir = mkdtempSync(join(tmpdir(), 'planning-'));
  try {
    setPlanningRunner(fake.runner);
    try {
      await collect({ env, outDir: dir, now: T(6), api });
    } finally {
      setPlanningRunner(null);
    }
    assert.deepEqual(blockedBy, [1, 3], 'native blockers are read for open owner issues only');
    const data = readJson(dir, 'model.json');
    assert.deepEqual(data.nodes.map((node) => node.number), [1, 2, 3]);
    assert.deepEqual(data.facts.done.issues.map((item) => item.number), [2]);
    assert.deepEqual(data.facts.closed.items.map((item) => [item.number, item.class]), [[2, 'completed']]);
    // Both upstream workflows have a run in the week; only the housekeeping artifact could be downloaded.
    assert.deepEqual(data.facts.upstream.housekeeping, { found: true, conclusion: 'success', dryRun: true, line: 'success, dry run' });
    assert.equal(data.facts.upstream.externalBlockers.line, 'success');
    assert.equal(data.facts.upstream.watch, 'no watch matches to check this week');
    assert.deepEqual(data.facts.findings.available, { housekeeping: true, upstream: false, watch: false });
    assert.deepEqual(data.facts.findings.needsOwner.map((entry) => entry.category), ['claim time unknown']);
    const result = withRunner(makeRunner({ items: [] }), () => runStatusUpdate({ env: DRY_ENV, outDir: dir, now: T(6) }));
    assert.match(result.summary, /Done this week 1/);
    assert.throws(() => readPlanningEnv(env), PlanningError, 'the Project commands still need the token');
    await assert.rejects(collect({ env: { ...env, EVENT_NAME: 'push' }, outDir: dir, now: T(6), api }), PlanningError);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('runSync hands per-item lines to the caller for a dry run only', () => {
  const issues = [rawIssue(5, { labels: rawLabels('priority:should') })];
  const dry = inTmp((dir) => withRunner(makeRunner({ issues, items: [projectItem(5)] }), () => runSync({ env: DRY_ENV, outDir: dir })));
  assert.deepEqual(dry.lines, ['#5 would fill Priority=should']);
  const live = inTmp((dir) => withRunner(makeRunner({ issues, items: [projectItem(5)] }), () => runSync({ env: ENV, outDir: dir })));
  assert.deepEqual(live.lines, []);
  assert.equal(live.filled, 1);
});

test('a dry run of an old model.json keeps the collected week on line 2, whatever the clock says', () => {
  const run = status({ env: DRY_ENV, now: T(24 * 8) });
  assert.match(run.files[0], /\nFiled by issue-management workflow\nWeek of 2026-11-30\n/);
});

// ---- #305: planning report accuracy ----

test('#305 proposals leave out epics, in-progress work, open-PR work, not proposable labels and sub-issues of an unscheduled epic', () => {
  const model = build(
    [
      issue(1, [], { milestone: 'Wave 2' }),
      issue(2, ['type:epic']),
      issue(3, ['status:in-progress']),
      issue(4),
      issue(5),
      issue(6, ['type:epic']),
      issue(7),
      issue(8, ['type:epic'], { milestone: 'Wave 3' }),
      issue(9),
      issue(10, ['status:blocked']),
      issue(11),
      issue(12),
    ],
    {},
    { subIssues: { 6: [{ number: 5, state: 'open' }], 8: [{ number: 7, state: 'open' }], 11: [{ number: 12, state: 'open' }] } },
  );
  const prs = [{ number: 40, state: 'OPEN', isCrossRepository: false, author: { login: OWNER }, body: 'Refs #4', headRefName: 'ci/4-x' }];
  assert.deepEqual(proposals(model, prs).waves.map((entry) => entry.issue), [7, 9]);
  assert.deepEqual(proposals(model, []).waves.map((entry) => entry.issue), [4, 7, 9], 'without pull requests only the labels and the epic rules apply');
});

test('#305 an issue with sub-issues is an epic, and so is the exact label type:epic; no other label is', () => {
  assert.equal(normaliseIssue({ number: 1, sub_issues_summary: { total: 3 } }).subIssuesTotal, 3);
  assert.equal(normaliseIssue({ number: 1 }).subIssuesTotal, 0);
  const model = build([issue(1, [], { title: 'Epic', body: '' }), issue(2, ['type:epic'], { body: '' }), issue(3, ['epic', 'type:Epic'], { body: '' })], {}, { subIssues: { 1: [{ number: 9, state: 'open' }] } });
  assert.deepEqual(model.issues.map((node) => node.isEpic), [true, true, false]);
  assert.deepEqual(numbers(needsOwner({ model, prs: [] }).bodiesToRewrite), [3], 'epics stay out of the body list');
});

test('#305 status:blocked without any native blocker is reported under risks', () => {
  const model = build([issue(1, ['status:blocked']), issue(2, ['status:blocked']), issue(3, ['status:blocked']), issue(4, ['status:blocked'], { state: 'closed' })], { 2: [blocker(3)] });
  assert.deepEqual(blockingChains(model).blockedWithoutBlocker, [{ number: 1, title: 'Issue 1' }, { number: 3, title: 'Issue 3' }]);
  assert.match(sectionOf(render(model), 'Risks'), /- blocked label without a native blocker: #1 Issue 1\n- blocked label without a native blocker: #3 Issue 3/);
});

test('#305 more than MAX_PER_CATEGORY blocked issues without a blocker are all counted in Risks', () => {
  const model = build(Array.from({ length: 17 }, (_, i) => issue(i + 1, ['status:blocked'])));
  assert.equal(sectionCounts(render(model)).Risks, 17);
});

test('#305 pull requests are listed by number', () => {
  const model = build([]);
  const pr = (number, extra = {}) => ({ number, title: `PR ${number}`, state: 'MERGED', isCrossRepository: false, author: { login: OWNER }, mergedAt: at(-3), isDraft: true, body: 'Fixes #1', ...extra });
  assert.deepEqual(numbers(doneThisWeek({ model, prs: [pr(9), pr(2), pr(5)], window: win }).prs), [2, 5, 9]);
  assert.deepEqual(numbers(needsOwner({ model, prs: [pr(9), pr(2)] }).pullRequestsWaiting), [2, 9]);
});

test('#305 a dry run says would add and would fill, a live run says added and filled', () => {
  const sync = { state: 'complete', added: 36, filled: 13, deferred: 0, deferredIssues: 0, failed: 0, unmatched: 0 };
  assert.equal(syncLine(sync), 'sync: added 36, filled 13, deferred 0 writes for 0 issues, failed 0');
  assert.equal(syncLine(sync, { dryRun: true }), 'sync: would add 36, would fill 13, deferred 0 writes for 0 issues, failed 0');
  assert.equal(syncLine(sync, { dryRun: 'true' }), 'sync: added 36, filled 13, deferred 0 writes for 0 issues, failed 0');
  assert.match(sectionOf(render(build([]), {}, { sync, lines: [] }, { dryRun: true }), 'Project writes'), /^- sync: would add 36, would fill 13/);
  assert.match(sectionOf(render(build([]), {}, { sync, lines: [] }), 'Project writes'), /^- sync: added 36, filled 13/);
  assert.match(runReport({ dryRun: true, body: render(build([])), sync, outcome: 'dry run, nothing written', writes: [] }).summary, /^sync: would add 36, would fill 13/m);
  assert.match(runReport({ dryRun: false, body: render(build([])), sync, outcome: 'created', writes: [] }).summary, /^sync: added 36, filled 13/m);
});

test('#305 sectionCounts counts items: "and N more" stands for N, and the sync line is no item', () => {
  const model = build(Array.from({ length: 12 }, (_, i) => issue(i + 1, ['needs-human-decision'])));
  const done = { issues: Array.from({ length: 36 }, (_, i) => ({ number: i + 1, title: 't' })), prs: Array.from({ length: 40 }, (_, i) => ({ number: i + 100, title: 'p' })) };
  const counts = sectionCounts(render(model, { done }, { sync: COMPLETE, lines: ['#1 Priority=should'] }));
  assert.equal(counts['Done this week'], 76);
  assert.equal(counts['Needs the owner'], 12);
  assert.equal(counts['Project writes'], 1);
  const tricky = render(build([issue(1, ['needs-human-decision'], { title: 'x: and 3 more' })]));
  assert.equal(sectionCounts(tricky)['Needs the owner'], 1);
});

const upstreamRun = { id: 77, created_at: at(-20), conclusion: 'success', head_branch: 'main', event: 'schedule' };
// Runs `collect` against fake REST routes and returns model.json plus the status body rendered from it.
async function collectWith(routes) {
  const fake = restRunner({
    'issues?state=open': [[rawIssue(1, { updated_at: at(-24 * 10) })]],
    'issues?state=closed': [[]],
    'pulls?state=open': [[]],
    'pulls?state=closed': [],
    'issue-housekeeping.lock.yml/runs': { workflow_runs: [] },
    '/runs/77/artifacts': { artifacts: [] },
    ...routes,
  });
  const env = { EVENT_NAME: 'workflow_dispatch', GITHUB_REPOSITORY: 'octo/repo', REPO_OWNER: 'octo-owner' };
  const dir = mkdtempSync(join(tmpdir(), 'planning-'));
  try {
    setPlanningRunner(fake.runner);
    try {
      await collect({ env, outDir: dir, now: T(6), api: { blockedBy: async () => [] } });
    } finally {
      setPlanningRunner(null);
    }
    const data = readJson(dir, 'model.json');
    return { data, body: renderStatusUpdate(build([]), { ...data.facts, drift: { status: [], wave: [] } }, NO_WRITES, { week: win }) };
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

test('#305 a failed jobs call degrades the watch line to not available and does not abort collect', async () => {
  const { data } = await collectWith({
    'issue-external-blockers.lock.yml/runs': { workflow_runs: [upstreamRun] },
    '/jobs': () => {
      throw new Error('boom');
    },
  });
  assert.equal(data.facts.upstream.externalBlockers.line, 'success');
  assert.equal(data.facts.upstream.watch, 'not available');
});

test('#305 a sub-issue count makes a labelless issue an epic in model.json', async () => {
  const { data } = await collectWith({
    'issues?state=open': [[rawIssue(1, { updated_at: at(-24 * 10), sub_issues_summary: { total: 1 } })]],
    '/issues/1/sub_issues': [[{ number: 9, state: 'open', closed_at: null }]],
    'issue-external-blockers.lock.yml/runs': { workflow_runs: [] },
  });
  assert.equal(data.nodes[0].isEpic, true);
});

test('#305 findUpstreamRun takes only runs of main started by schedule or workflow_dispatch', () => {
  const run = (id, hours, extra = {}) => ({ id, created_at: at(hours), head_branch: 'main', event: 'schedule', ...extra });
  const fake = restRunner({
    '/runs': {
      workflow_runs: [run(1, -30), run(2, -10, { head_branch: 'feature' }), run(3, -9, { event: 'push' }), run(4, -8, { event: 'workflow_dispatch' }), run(5, -7, { head_branch: undefined }), run(6, -6, { event: 'pull_request' })],
    },
  });
  const found = asRest(fake, () => findUpstreamRun({ repository: 'octo/repo', workflowFile: UPSTREAM_WORKFLOWS[0], window: win }));
  assert.equal(found.id, 4);
  const onlyOthers = restRunner({ '/runs': { workflow_runs: [run(2, -10, { head_branch: 'feature' })] } });
  assert.equal(asRest(onlyOthers, () => findUpstreamRun({ repository: 'octo/repo', workflowFile: UPSTREAM_WORKFLOWS[0], window: win })), null);
});

// #316: a dry run of external-blockers is recognised by its marker artifact and never read as the week's result.
const DRY_MARKER = 'external-blockers-dry-run';
const blockersRun = (id, hours) => ({ id, created_at: at(hours), conclusion: 'success', head_branch: 'main', event: 'schedule' });
// Run ids in `dry` carry the marker; ids in `unreadable` make the artifact listing fail.
function blockersRoutes(runs, { dry = [], unreadable = [] } = {}) {
  const listing = (id) => () => {
    if (unreadable.includes(id)) throw new Error('boom');
    return { artifacts: dry.includes(id) ? [{ name: DRY_MARKER }, { name: 'other' }] : [{ name: 'other' }] };
  };
  // One key per run, so a test can replace the answer for one run id.
  return { 'issue-external-blockers.lock.yml/runs': { workflow_runs: runs }, ...Object.fromEntries(runs.map((run) => [`/runs/${run.id}/artifacts`, listing(run.id)])) };
}
const findBlockers = (routes) => {
  const fake = restRunner(routes);
  return { fake, found: asRest(fake, () => findExternalBlockersRun({ repository: 'octo/repo', window: win })) };
};

test('#316 a live run followed by a newer dry run: the live run is picked', () => {
  const { fake, found } = findBlockers(blockersRoutes([blockersRun(1, -30), blockersRun(2, -10)], { dry: [2] }));
  assert.equal(found.run.id, 1);
  assert.deepEqual([found.dryRuns, found.unreadable], [1, 0]);
  const listing = fake.calls.map((call) => call.args.at(-1)).find((path) => path.includes('/runs/2/artifacts'));
  assert.match(listing, new RegExp(`name=${DRY_MARKER}`), 'the marker name is the one the dry-run mode uploads');
});

test('#316 dry runs only: no run is picked and the counts say why', () => {
  const { found } = findBlockers(blockersRoutes([blockersRun(1, -30), blockersRun(2, -10)], { dry: [1, 2] }));
  assert.deepEqual(found, { run: null, dryRuns: 2, unreadable: 0 });
});

test('#316 two live runs and a newer dry run: the newer live run is picked, not the first or the oldest', () => {
  const { found } = findBlockers(blockersRoutes([blockersRun(1, -60), blockersRun(2, -30), blockersRun(3, -10)], { dry: [3] }));
  assert.equal(found.run.id, 2);
  const reversed = findBlockers(blockersRoutes([blockersRun(3, -10), blockersRun(2, -30), blockersRun(1, -60)], { dry: [3] }));
  assert.equal(reversed.found.run.id, 2, 'the API order does not decide');
});

test('#316 a live run only: the live run is picked', () => {
  const { found } = findBlockers(blockersRoutes([blockersRun(1, -30)]));
  assert.deepEqual([found.run.id, found.dryRuns, found.unreadable], [1, 0, 0]);
});

test('#316 an artifact listing that cannot be read is neither live nor dry: the run is not picked and is counted', () => {
  const { found } = findBlockers(blockersRoutes([blockersRun(1, -30), blockersRun(2, -10)], { unreadable: [2] }));
  assert.deepEqual([found.run.id, found.unreadable], [1, 1]);
  assert.deepEqual(findBlockers(blockersRoutes([blockersRun(2, -10)], { unreadable: [2] })).found, { run: null, dryRuns: 0, unreadable: 1 });
});

test('#316 no run in the week is still null with zero counts, and a listing that ignores the name filter is not a marker', () => {
  assert.deepEqual(findBlockers(blockersRoutes([])).found, { run: null, dryRuns: 0, unreadable: 0 });
  const other = { ...blockersRoutes([blockersRun(1, -30)]), '/runs/1/artifacts': { artifacts: [{ name: 'external-blockers-upstream' }] } };
  assert.equal(findBlockers(other).found.run.id, 1);
});

test('#316 upstreamStatus says "only dry runs this week" and never "not run this week" when only dry runs exist', () => {
  assert.equal(upstreamStatus(null, { dryRuns: 2 }).line, 'only dry runs this week');
  assert.equal(upstreamStatus(null, { dryRuns: 1, unreadable: 1 }).line, 'only dry or unreadable runs this week');
  assert.equal(upstreamStatus(null, { unreadable: 1 }).line, 'only unreadable runs this week');
  assert.equal(upstreamStatus(null, { dryRuns: 0, unreadable: 0 }).line, 'not run this week');
  assert.equal(upstreamStatus(null, { dryRuns: 2 }).found, false, 'no run was read, so no "report not available" suffix');
  assert.equal(upstreamStatus({ conclusion: 'success' }, { dryRuns: 2 }).line, 'success');
});

test('#316 upstreamStatus reports unreadable runs also when a run is picked, and only then', () => {
  assert.equal(upstreamStatus({ conclusion: 'success' }, { unreadable: 1 }).line, 'success, 1 run not read (artifact list unreadable)');
  assert.equal(upstreamStatus({ conclusion: 'success' }, { unreadable: 2, dryRun: true }).line, 'success, dry run, 2 runs not read (artifact list unreadable)');
  assert.equal(upstreamStatus({ conclusion: 'success' }, { unreadable: 0 }).line, 'success');
});

test('#316 collect: an older live run is read and the newer run whose artifact list failed is reported as not read', async () => {
  const live = { ...upstreamRun, id: 78, created_at: at(-30) };
  const newer = { ...upstreamRun, id: 79, created_at: at(-10) };
  const { data, body } = await collectWith({
    ...blockersRoutes([live, newer], { unreadable: [79] }),
    '/runs/78/jobs': { jobs: [{ name: 'agent', conclusion: 'skipped' }] },
  });
  assert.equal(data.facts.upstream.externalBlockers.line, 'success, 1 run not read (artifact list unreadable)');
  assert.match(sectionOf(body, 'Upstream runs'), /external blockers: success, 1 run not read/);
});

test('#316 the resolved section says nothing was read whenever no live run was read, also when the events found blockers', () => {
  const model = build([issue(1)]);
  const onlyDry = { found: false, line: 'only dry runs this week' };
  const body = render(model, { resolved: [{ number: 1, title: 'x' }], upstream: { housekeeping: noRun, externalBlockers: onlyDry, watch: 'not available' } });
  const section = sectionOf(body, 'Resolved external blockers');
  assert.match(section, /^- #1/m);
  assert.match(section, /^no run read: only dry runs this week/m);
  assert.equal(sectionCounts(body)['Resolved external blockers'], 1, 'the note is no item');
  const live = render(model, { resolved: [{ number: 1, title: 'x' }], upstream: { housekeeping: noRun, externalBlockers: { found: true, line: 'success' }, watch: 'not available' } });
  assert.doesNotMatch(sectionOf(live, 'Resolved external blockers'), /no run read/);
});

test('#316 collect: a dry run only is reported as such in the upstream line and the resolved section, and nothing is downloaded', async () => {
  const { data, body } = await collectWith({
    ...blockersRoutes([{ ...upstreamRun }], { dry: [77] }),
    'external-blockers-upstream': () => {
      throw new Error('a dry run must not be downloaded');
    },
  });
  assert.equal(data.facts.upstream.externalBlockers.line, 'only dry runs this week');
  assert.equal(data.facts.upstream.watch, 'not available');
  assert.match(sectionOf(body, 'Upstream runs'), /external blockers: only dry runs this week$/m);
  assert.match(sectionOf(body, 'Resolved external blockers'), /only dry runs/);
  assert.equal(sectionCounts(body)['Resolved external blockers'], 0);
});

test('#316 collect: a live run older than a dry run is the one whose result is read', async () => {
  const live = { ...upstreamRun, id: 78, created_at: at(-30) };
  const dry = { ...upstreamRun, id: 79, created_at: at(-10) };
  const { data } = await collectWith({
    ...blockersRoutes([live, dry], { dry: [79] }),
    '/runs/78/jobs': { jobs: [{ name: 'agent', conclusion: 'skipped' }] },
    'external-blockers-upstream': (args) => {
      assert.equal(args[args.indexOf('run') + 2], '78', 'the live run is downloaded, not the dry one');
      mkdirSyncFor(args.at(-1));
      writeFileSync(join(args.at(-1), 'external-blockers-upstream.json'), '{}');
      return '';
    },
  });
  assert.equal(data.facts.upstream.externalBlockers.line, 'success');
});

test('#305 collect: an empty upstream artifact, skipped jobs and no watch artifact give a clean report', async () => {
  const skipped = ['agent', 'detection', 'safe_outputs', 'watch_match', 'conclusion'].map((name) => ({ name, conclusion: 'skipped' }));
  const { data, body } = await collectWith({
    'issue-external-blockers.lock.yml/runs': { workflow_runs: [upstreamRun] },
    '/jobs': { jobs: skipped },
    'external-blockers-upstream': (args) => {
      mkdirSyncFor(args.at(-1));
      writeFileSync(join(args.at(-1), 'external-blockers-upstream.json'), '{}');
      return '';
    },
  });
  assert.equal(data.facts.upstream.externalBlockers.line, 'success');
  assert.equal(data.facts.upstream.watch, 'no watch matches to check this week');
  assert.equal(data.facts.findings.available.upstream, true);
  assert.equal(data.facts.findings.available.watch, false);
  assert.deepEqual([data.facts.findings.needsOwner, data.facts.findings.risks], [[], []]);
  assert.doesNotMatch(body, /report not available/);
});

test('findUpstreamRun refuses a workflow file that is not one of the two upstream workflows', () => {
  assert.throws(() => asRest(restRunner({ '/runs': { workflow_runs: [] } }), () => findUpstreamRun({ repository: 'octo/repo', workflowFile: 'other.yml', window: win })), PlanningError);
});

test('readPlanningEnv rejects a repository that is not owner/name', () => {
  for (const GITHUB_REPOSITORY of ['octo', 'octo/repo/extra', 'octo/re po', '../x', 'octo/..', 'octo/.']) assert.throws(() => readPlanningEnv({ ...ENV, GITHUB_REPOSITORY }), PlanningError);
  assert.equal(readPlanningEnv({ ...ENV, GITHUB_REPOSITORY: 'octo-owner/.github' }).repository, 'octo-owner/.github');
});

test('the status step refuses a model.json that is missing, from another owner, or of another version', () => {
  const model = build([issue(1)]);
  const cases = [
    () => {},
    (dir) => writeFileSync(join(dir, 'model.json'), JSON.stringify({ ...serializeCollected({ window: win, model, prs: [], facts: {} }), owner: 'someone-else' })),
    (dir) => writeFileSync(join(dir, 'model.json'), JSON.stringify({ ...serializeCollected({ window: win, model, prs: [], facts: {} }), version: 2 })),
    (dir) => writeFileSync(join(dir, 'model.json'), JSON.stringify({ ...serializeCollected({ window: win, model, prs: [], facts: {} }), window: { weekStart: 'x', weekEnd: 'y', startDate: 'z' } })),
  ];
  for (const prepare of cases) {
    inTmp((dir) => {
      prepare(dir);
      const fake = makeRunner();
      assert.throws(() => withRunner(fake, () => runStatusUpdate({ env: ENV, outDir: dir, now: T(6) })), PlanningError);
      assert.equal(fake.mutations().length, 0);
    });
  }
});

// ---- #303: the dry run reads the status updates and checks archived items ----

const statusReads = (fake) => fake.calls.filter((call) => queryOf(call).includes('statusUpdates'));
const statusPlanOf = (run) => JSON.parse(run.files[1]).statusPlan;

test('#303 status dry run: reads the statusUpdates like a live run and reports would-create, writing nothing', () => {
  const dry = status({ env: DRY_ENV, now: T(6) });
  const live = status({ env: ENV, now: T(6) });
  assert.equal(dry.statusMutations.length, 0);
  assert.equal(dry.fake.mutations().length, 0);
  assert.deepEqual(statusReads(dry.fake).map(queryOf), statusReads(live.fake).map(queryOf));
  assert.match(queryOf(statusReads(dry.fake)[0]), /orderBy:\{field:CREATED_AT,direction:DESC\}/);
  assert.equal(dry.result.outcome, 'dry run, nothing written');
  assert.equal(dry.result.statusPlan.decision, 'would-create');
  assert.match(dry.result.statusPlan.match, /no update among the 0 read has the marker, "Week of 2026-11-30" and startDate 2026-11-30/);
  assert.match(dry.files[0], /\nstatus update plan: would-create \(no update among the 0 read/);
  assert.deepEqual(statusPlanOf(dry), dry.result.statusPlan);
});

test('#303 status dry run: would-update inside 24 hours and frozen after, with the match that decided it', () => {
  const found = existing();
  const update = status({ env: DRY_ENV, pages: [[found]], now: T(23.9) });
  assert.equal(update.result.statusPlan.decision, 'would-update');
  assert.ok(update.result.statusPlan.match.includes(`created ${found.createdAt}`), update.result.statusPlan.match);
  assert.match(update.result.statusPlan.match, /startDate 2026-11-30/);
  assert.match(update.result.statusPlan.match, /23\.9 hours after the week ended, inside the first 24 hours/);
  const frozen = status({ env: DRY_ENV, pages: [[found]], now: T(30) });
  assert.equal(frozen.result.statusPlan.decision, 'frozen');
  assert.match(frozen.result.statusPlan.match, /30 hours after the week ended, past the first 24 hours/);
  for (const run of [update, frozen]) {
    assert.equal(run.fake.mutations().length, 0);
    assert.match(run.files[0], /\nstatus update plan: (would-update|frozen) \(/);
  }
});

test('#303 status dry run: an update of another week or without the marker does not match, and the plan says so', () => {
  const run = status({ env: DRY_ENV, pages: [[existing({ startDate: '2026-11-23' })]], now: T(6) });
  assert.equal(run.result.statusPlan.decision, 'would-create');
  assert.match(run.result.statusPlan.match, /no update among the 1 read/);
});

test('#303 status dry run: outside the posting period it says so and writes nothing', () => {
  const run = status({ env: DRY_ENV, now: T(24 * 8) });
  assert.equal(run.result.statusPlan.decision, 'outside posting period');
  assert.match(run.result.statusPlan.match, /outside the posting period/);
  assert.equal(run.fake.mutations().length, 0);
});

test('#303 status dry run: a failed or partial read fails the step and posts nothing', () => {
  for (const statusFail of ['throw', 'errors', 'nocursor']) {
    const run = status({ env: DRY_ENV, fakeOver: { statusFail }, now: T(6) });
    assert.ok(run.error instanceof PlanningError, statusFail);
    assert.doesNotMatch(run.error.message, /SECRET/);
    assert.equal(run.fake.mutations().length, 0);
    assert.equal(JSON.parse(run.files[1]).status, 'failed');
  }
});

test('#303 status: a live run reports counts only and never the plan', () => {
  for (const run of [status({ env: ENV, now: T(6) }), status({ env: ENV, pages: [[existing()]], now: T(30) })]) {
    assert.equal(run.result.statusPlan, undefined);
    for (const text of [run.result.summary, ...run.files]) assert.doesNotMatch(text, /status update plan|would-create|would-update|created 20/);
  }
});

test('#303 runReport: only a dry run for certain carries the plan', () => {
  const body = `${MARKER}\nWeek of 2026-11-30\n\n### Risks\n- none`;
  const statusPlan = { decision: 'frozen', match: 'matched the update created X' };
  assert.match(runReport({ dryRun: true, body, sync: null, outcome: 'o', writes: [], statusPlan }).summary, /status update plan: frozen \(matched the update created X\)/);
  for (const dryRun of [false, undefined, 'true', null]) {
    const { summary, report, writesJson } = runReport({ dryRun, body, sync: null, outcome: 'o', writes: [], statusPlan });
    assert.doesNotMatch(`${summary}${report}${JSON.stringify(writesJson)}`, /frozen|matched/);
  }
});

const dryArchived = ({ issues, items = [], archivedFor = {} }) => {
  const fake = makeRunner({ issues, items, archivedFor });
  return inTmp((dir) => {
    const result = withRunner(fake, () => runSync({ env: DRY_ENV, outDir: dir }));
    return { fake, result, writes: readJson(dir, 'writes.json') };
  });
};
const archivedChecks = (fake) => fake.calls.filter((call) => queryOf(call).includes('projectItems'));

test('#303 sync dry run: a would-add that has an archived item in the Project is marked, the others are not', () => {
  const run = dryArchived({ issues: [rawIssue(6), rawIssue(7), rawIssue(8), rawIssue(9)], archivedFor: { N_6: true, N_8: 'PVT9', N_9: 'not-archived' } });
  assert.deepEqual(run.result.lines, ['#6 would add, but an archived item of it exists in the Project (a live add may restore it)', '#7 would add', '#8 would add', '#9 would add']);
  assert.deepEqual(run.result.archivedCheck, { checked: 4, wouldAddMatches: [6], leftAlone: [] });
  assert.deepEqual(run.writes.archivedCheck, run.result.archivedCheck);
  assert.equal(run.writes.sync.added, 4);
  assert.equal(run.fake.mutations().length, 0);
  const checks = archivedChecks(run.fake);
  assert.deepEqual(checks.map((call) => argValue(call.args, 'id')), ['N_6', 'N_7', 'N_8', 'N_9']);
  assert.ok(checks.every((call) => call.token === 'tok' && queryOf(call).startsWith('query') && queryOf(call).includes('includeArchived:true')));
});

test('#303 sync dry run: an archived item the Project read returns is listed as left alone', () => {
  const run = dryArchived({
    issues: [rawIssue(5, { labels: rawLabels('priority:should') }), rawIssue(6)],
    items: [projectItem(5, {}, { isArchived: true })],
  });
  assert.deepEqual(run.result.lines, ['#6 would add', '#5 archived in the Project, left alone']);
  assert.deepEqual(run.result.archivedCheck, { checked: 1, wouldAddMatches: [], leftAlone: [5] });
  assert.equal(run.fake.mutations().length, 0);
});

test('#303 sync dry run: a clean check says zero matches, and nothing to add means nothing to check', () => {
  const clean = dryArchived({ issues: [rawIssue(6)] });
  assert.deepEqual(clean.result.archivedCheck, { checked: 1, wouldAddMatches: [], leftAlone: [] });
  const none = dryArchived({ issues: [rawIssue(5)], items: [projectItem(5)] });
  assert.deepEqual(none.result.archivedCheck, { checked: 0, wouldAddMatches: [], leftAlone: [] });
  assert.equal(archivedChecks(none.fake).length, 0);
});

test('#303 sync dry run: a failed or partial archived check is counted as failed and marked, never read as clean', () => {
  for (const entry of ['fail', 'more']) {
    const run = dryArchived({ issues: [rawIssue(6), rawIssue(7)], archivedFor: { N_6: entry } });
    assert.deepEqual(run.result.lines, ['#6 would add, but the archived check failed', '#7 would add']);
    assert.equal(run.writes.sync.failed, 1, entry);
    assert.equal(run.writes.sync.errorClass, entry === 'fail' ? 'gh-failed' : 'read-failed');
    assert.deepEqual(run.result.archivedCheck, { checked: 2, wouldAddMatches: [], leftAlone: [], failed: [6] });
    assert.doesNotMatch(JSON.stringify(run), /SECRET/);
  }
});

test('#303 sync dry run: only adds inside the 49 budget are checked, a deferred add is not', () => {
  const run = dryArchived({ issues: Array.from({ length: 52 }, (_, i) => rawIssue(i + 1)) });
  assert.equal(archivedChecks(run.fake).length, MAX_PROJECT_WRITES);
  assert.equal(run.result.archivedCheck.checked, MAX_PROJECT_WRITES);
  assert.equal(run.writes.sync.deferred, 3);
});

test('#303 sync live run: no archived check, no archived lines, no archivedCheck in the files', () => {
  // #5 is a live issue and archived on the Project, so the left-alone path is reachable; #6 would be added.
  const items = [projectItem(5, {}, { isArchived: true })];
  const fake = makeRunner({ issues: [rawIssue(5), rawIssue(6)], items, archivedFor: { N_6: true } });
  inTmp((dir) => {
    const result = withRunner(fake, () => runSync({ env: ENV, outDir: dir }));
    assert.equal(archivedChecks(fake).length, 0);
    assert.equal(result.archivedCheck, undefined);
    assert.deepEqual(result.lines, []);
    for (const name of ['writes.json', 'sync-items.json']) assert.doesNotMatch(readFileSync(join(dir, name), 'utf8'), /archived/i, name);
    writeCollected(dir, build([issue(1)]));
    const sent = makeRunner({ items });
    const live = withRunner(sent, () => runStatusUpdate({ env: ENV, outDir: dir, now: T(6) }));
    assert.doesNotMatch(statusInput(sent.mutations()[0]).body, /archived/i);
    for (const text of [live.summary, readFileSync(join(dir, 'report.md'), 'utf8'), readFileSync(join(dir, 'writes.json'), 'utf8')]) assert.doesNotMatch(text, /archived/i);
  });
});

test('#303 dry run end to end makes no Project mutation: sync with archived checks, then the status step', () => {
  const fake = makeRunner({
    issues: [rawIssue(6), rawIssue(7, { labels: rawLabels('priority:should') })],
    items: [projectItem(7)],
    archivedFor: { N_6: true },
    statusPages: [[existing()]],
  });
  inTmp((dir) => {
    writeCollected(dir, build([issue(1)]));
    withRunner(fake, () => runSync({ env: DRY_ENV, outDir: dir }));
    withRunner(fake, () => runStatusUpdate({ env: DRY_ENV, outDir: dir, now: T(6) }));
    assert.equal(fake.mutations().length, 0);
    assert.ok(fake.calls.every((call) => !call.args.includes('--input') && call.input === null), 'no body is ever sent in a dry run');
    assert.deepEqual(readJson(dir, 'writes.json').archivedCheck.wouldAddMatches, [6], 'the status step keeps the sync result');
  });
});

// ---- #306: a second run keeps the Project writes list of the first ----

const LEGACY_WRITES = ['- sync: added 1, filled 2, deferred 0, failed 0', '- #4 Priority=should', '- #5 Effort=S'];
const oldBody = (writes = LEGACY_WRITES) => [MARKER, 'Week of 2026-11-30', '', '### Risks', 'none', '', '### Project writes', ...writes, ''].join('\n');
const writesOf = (body) => sectionOf(body, 'Project writes').split('\n');
const withSync = (dir, lines, sync = { added: 0, filled: 1, deferred: 0, deferredIssues: 0, failed: 0, unmatched: 0, complete: true }) => {
  writeFileSync(join(dir, 'writes.json'), JSON.stringify({ sync }));
  writeFileSync(join(dir, 'sync-items.json'), JSON.stringify({ lines, added: [] }));
};
const SECOND = { sync: COMPLETE, lines: ['#6 Wave=Wave 1'] };
const parseFailed = (error) => error instanceof PlanningError && error.errorClass === 'parse-failed';

test('parseProjectWrites reads the unlabelled list of a first run as run 1, and labelled runs in order', () => {
  assert.deepEqual(parseProjectWrites(oldBody()), [LEGACY_WRITES.map((line) => line.slice(2))]);
  const labelled = oldBody(['#### Run 1', '- sync: a', '- #1 x', '#### Run 2', '- sync: b']);
  assert.deepEqual(parseProjectWrites(labelled), [['sync: a', '#1 x'], ['sync: b']]);
  assert.deepEqual(parseProjectWrites(oldBody().replace(/\n/g, '\r\n')), [LEGACY_WRITES.map((line) => line.slice(2))]);
});

test('parseProjectWrites throws for a body without the exact Project writes heading, rather than reading it as an empty list', () => {
  const body = (heading) => [MARKER, 'Week of 2026-11-30', '', heading, ...LEGACY_WRITES, ''].join('\n');
  const variants = ['### Project writes ', '### Project Writes', '###  Project writes', '## Project writes', '#### Project writes', '### Project writes:'];
  for (const heading of variants) assert.throws(() => parseProjectWrites(body(heading)), parseFailed, heading);
  assert.throws(() => parseProjectWrites([MARKER, 'Week of 2026-11-30', 'old'].join('\n')), parseFailed, 'no section at all');
  assert.throws(() => parseProjectWrites(''), parseFailed, 'empty body');
  assert.doesNotThrow(() => parseProjectWrites(body('### Project writes')));
});

test('parseProjectWrites requires every run to start with its sync line', () => {
  const bad = [
    oldBody(['- #4 Priority=should', '- sync: a']),
    oldBody(['#### Run 1', '- sync: a', '#### Run 2', '- #7 Wave=Wave 1', '- sync: b']),
    oldBody(['#### Run 1', '- #7 Wave=Wave 1']),
  ];
  for (const body of bad) assert.throws(() => parseProjectWrites(body), parseFailed, body);
});

test('parseProjectWrites throws for an unlabelled run followed by labelled runs, rather than guessing how they belong together', () => {
  assert.throws(() => parseProjectWrites(oldBody(['- sync: a', '- #4 x', '#### Run 2', '- sync: b'])), parseFailed);
  assert.throws(() => parseProjectWrites(oldBody(['- sync: a', '#### Run 1', '- sync: b'])), parseFailed);
});

test('status update: a matched update without the exact Project writes heading fails the step and sends nothing', () => {
  const body = [MARKER, 'Week of 2026-11-30', '', '### Project Writes', ...LEGACY_WRITES, ''].join('\n');
  const run = status({ pages: [[existing({ body })]], now: T(6), prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.ok(parseFailed(run.error), String(run.error));
  assert.equal(run.statusMutations.length, 0);
});

test('status update: a dry run never prints an item line of an earlier run, also from a hand-edited body', () => {
  const edited = oldBody(['- #4 Priority=should', '- sync: added 1, filled 2, deferred 0, failed 0', '- #5 Effort=S']);
  const run = status({ pages: [[existing({ body: edited })]], now: T(6), env: DRY_ENV, prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.ok(parseFailed(run.error), String(run.error));
  assert.doesNotMatch(`${run.result?.summary ?? ''}\n${run.files.join('\n')}`, /#4 Priority|#5 Effort/);
});

test('parseProjectWrites throws instead of dropping a list it cannot read', () => {
  const bad = [
    oldBody([...LEGACY_WRITES, 'stray text']),
    oldBody(['#### Run 1', '- sync: a', '#### Run 3', '- sync: b']),
    oldBody(['#### Run 2', '- sync: a']),
    oldBody(['#### Run 1', '- sync: a', '#### Run 1', '- sync: b']),
    `${oldBody()}\n### Another\n- x`,
    `${oldBody()}\n### Project writes\n- sync: again`,
    oldBody(['- sync: a', '#### Run 1', '- b']),
    oldBody(['#### Run 1']),
  ];
  for (const body of bad) assert.throws(() => parseProjectWrites(body), parseFailed, body);
});

test('renderStatusUpdate merges the old list with the new run: labelled in order, nothing dropped, headings unchanged', () => {
  const model = build([]);
  const body = render(model, {}, SECOND, { previous: parseProjectWrites(oldBody()) });
  assert.deepEqual(headingsOf(body), HEADINGS);
  assert.deepEqual(writesOf(body), ['#### Run 1', ...LEGACY_WRITES, '#### Run 2', '- sync: added 0, filled 0, deferred 0 writes for 0 issues, failed 0', '- #6 Wave=Wave 1']);
  assert.equal(body.split('\n')[0], MARKER);
  assert.equal(body.split('\n')[1], 'Week of 2026-11-30');
  const third = render(model, {}, { sync: COMPLETE, lines: [] }, { previous: parseProjectWrites(body) });
  assert.deepEqual(
    writesOf(third).filter((line) => line.startsWith('####')),
    ['#### Run 1', '#### Run 2', '#### Run 3'],
  );
  assert.equal(writesOf(third).filter((line) => line === '- #6 Wave=Wave 1').length, 1);
  assert.equal(sectionCounts(third)['Project writes'], 3, 'items only: the sync lines and run headings are not items');
});

test('#306 with #305: a dry run says would add and would fill in the new run of the merged Project writes section', () => {
  const sync = { ...COMPLETE, added: 2, filled: 3 };
  const previous = parseProjectWrites(oldBody());
  const body = render(build([]), {}, { sync, lines: ['#6 would add'] }, { previous, dryRun: true });
  const lines = writesOf(body);
  assert.ok(lines.includes('- sync: would add 2, would fill 3, deferred 0 writes for 0 issues, failed 0'), lines.join('\n'));
  assert.ok(lines.includes('- sync: added 1, filled 2, deferred 0, failed 0'), 'the stored run keeps its own wording');
  const hidden = render(build([]), {}, { sync, lines: ['#6 would add'] }, { previous, dryRun: true, hideEarlier: true });
  assert.ok(writesOf(hidden).includes('- sync: would add 2, would fill 3, deferred 0 writes for 0 issues, failed 0'));
  const live = render(build([]), {}, { sync, lines: [] }, { previous });
  assert.ok(writesOf(live).includes('- sync: added 2, filled 3, deferred 0 writes for 0 issues, failed 0'));
});

test('#306 with #305: item counts of a merged multi-run body, with the blocked label still counted', () => {
  const model = build([issue(1, ['status:blocked']), issue(3, ['status:blocked'])]);
  const previous = parseProjectWrites(oldBody(['#### Run 1', '- sync: a', '- #4 Priority=should', '- #5 Effort=S', '#### Run 2', '- sync: b', '- #7 Wave=Wave 1']));
  const body = render(model, {}, { sync: COMPLETE, lines: ['#8 Effort=M'] }, { previous });
  const counts = sectionCounts(body);
  assert.equal(counts['Project writes'], 4);
  assert.equal(counts.Risks, 2, 'the blocked label without a native blocker keeps counting as one item per issue');
  const hidden = render(model, {}, { sync: COMPLETE, lines: ['#8 Effort=M'] }, { previous, hideEarlier: true });
  assert.equal(sectionCounts(hidden)['Project writes'], 4, 'a hidden earlier run still counts its items, through its "and N more" line');
  assert.match(writesOf(hidden).join('\n'), /- earlier run: and 2 more\n/);
});

test('renderStatusUpdate lists an item line once: a new run repeating an old line does not add it again', () => {
  const body = render(build([]), {}, { sync: COMPLETE, lines: ['#4 Priority=should', '#9 Effort=M'] }, { previous: parseProjectWrites(oldBody()) });
  const lines = writesOf(body);
  assert.equal(lines.filter((line) => line === '- #4 Priority=should').length, 1);
  assert.equal(lines.filter((line) => line === '- #9 Effort=M').length, 1);
  assert.ok(lines.indexOf('- #9 Effort=M') > lines.indexOf('#### Run 2'));
});

test('renderStatusUpdate with an old list cuts the sections above first and never the Project writes list', () => {
  const model = build(Array.from({ length: 8 }, (_, i) => issue(i + 1, ['needs-human-decision'])));
  const previous = parseProjectWrites(oldBody());
  const full = render(model, {}, SECOND, { previous });
  const body = render(model, {}, SECOND, { previous, max: 600 });
  assert.ok(body.length <= 600, `length ${body.length}`);
  assert.ok(body.split('\n').some((line) => /^and \d+ more$/.test(line)));
  assert.deepEqual(writesOf(body), writesOf(full));
  assert.equal(body.split('\n')[1], 'Week of 2026-11-30');
});

test('renderStatusUpdate throws when the Project writes list alone does not fit, rather than cutting it', () => {
  const previous = parseProjectWrites(oldBody());
  assert.throws(
    () => render(build([]), {}, SECOND, { previous, max: 150 }),
    (error) => error instanceof PlanningError && error.errorClass === 'too-large',
  );
});

test('renderStatusUpdate can hide the old runs\' item lines and keeps their counts', () => {
  const body = render(build([]), {}, SECOND, { previous: parseProjectWrites(oldBody()), hideEarlier: true });
  assert.doesNotMatch(body, /#4 Priority=should|#5 Effort=S/);
  assert.match(body, /- sync: added 1, filled 2, deferred 0, failed 0/);
  assert.match(body, /#6 Wave=Wave 1/);
});

test('status update: a second live run inside 24 hours keeps the first run\'s list and still matches as this week\'s update', () => {
  const run = status({ pages: [[existing({ body: oldBody() })]], now: T(6), prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.equal(run.result.outcome, 'updated');
  const sent = statusInput(run.statusMutations[0]).body;
  assert.deepEqual(writesOf(sent), ['#### Run 1', ...LEGACY_WRITES, '#### Run 2', '- sync: added 0, filled 1, deferred 0 writes for 0 issues, failed 0', '- #6 Wave=Wave 1']);
  assert.equal(findThisWeeksUpdate([{ id: 'SU_9', body: sent, startDate: '2026-11-30' }], win)?.id, 'SU_9');
  assert.ok(sent.length <= MAX_BODY_CHARS);
});

test('status update: an old body that cannot be parsed fails the step, sends nothing and leaves the old update as it is', () => {
  const run = status({ pages: [[existing({ body: oldBody([...LEGACY_WRITES, 'stray text']) })]], now: T(6), prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.ok(parseFailed(run.error), String(run.error));
  assert.equal(run.statusMutations.length, 0);
  assert.match(run.files[0], /status update: failed/);
  assert.doesNotMatch(run.files.join('\n'), /#4 Priority|stray text/);
});

test('status update: a live run prints counts only, and neither the old nor the new item lines reach the report or writes.json', () => {
  const run = status({ pages: [[existing({ body: oldBody() })]], now: T(6), prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.equal(run.result.outcome, 'updated');
  assert.doesNotMatch(`${run.result.summary}\n${run.files.join('\n')}`, /#4 Priority|#5 Effort|#6 Wave/);
});

test('status update: a dry run shows the new run and the old counts, but not the old item lines, and sends nothing', () => {
  const run = status({ pages: [[existing({ body: oldBody() })]], now: T(6), env: DRY_ENV, prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.equal(run.statusMutations.length, 0);
  assert.match(run.files[0], /#6 Wave=Wave 1/);
  assert.match(run.files[0], /sync: added 1, filled 2/);
  assert.doesNotMatch(run.files.join('\n'), /#4 Priority|#5 Effort/);
});

test('status update: a first run, and a frozen update, are unchanged by the merge', () => {
  const first = status({ pages: [[]], now: T(6), prepare: (dir) => withSync(dir, ['#6 Wave=Wave 1']) });
  assert.deepEqual(writesOf(statusInput(first.statusMutations[0]).body), ['- sync: added 0, filled 1, deferred 0 writes for 0 issues, failed 0', '- #6 Wave=Wave 1']);
  const frozen = status({ pages: [[existing({ body: oldBody([...LEGACY_WRITES, 'stray']) })]], now: T(30) });
  assert.equal(frozen.error, null);
  assert.equal(frozen.result.outcome, 'update frozen');
});

// ---- #315: the stored status update is checked before the sync writes ----

const FILLS = Array.from({ length: 60 }, (_, i) => rawIssue(101 + i, { labels: rawLabels('priority:should') }));
const FILL_ITEMS = FILLS.map((raw) => projectItem(raw.number));
// One sync and one status step in the same directory, as the project job runs them. A step that throws is kept.
function runPlanning({ stored, now = T(6), env = ENV, issues = FILLS, items = FILL_ITEMS, fieldDefs }) {
  const fake = makeRunner({ issues, items, statusPages: [stored ? [stored] : []], fieldDefs });
  return inTmp((dir) => {
    writeCollected(dir, build([issue(1, ['needs-human-decision'])]));
    const attempt = (run) => {
      try {
        return { result: withRunner(fake, run), error: null };
      } catch (error) {
        return { result: null, error };
      }
    };
    const sync = attempt(() => runSync({ env, outDir: dir, now }));
    const afterSync = fake.calls.length;
    const statusStep = attempt(() => runStatusUpdate({ env, outDir: dir, now }));
    return { fake, sync, status: statusStep, afterSync, failedSummary: failedCheckSummary(dir), writes: readJson(dir, 'writes.json'), report: readFileSync(join(dir, 'report.md'), 'utf8') };
  });
}
const CASES = {
  'a stray line in the list': oldBody([...LEGACY_WRITES, 'stray text']),
  'no Project writes heading': [MARKER, 'Week of 2026-11-30', '', 'hand edited'].join('\n'),
  'a run that does not start with its sync line': oldBody(['- #4 Priority=should', '- #5 Effort=S']),
  'runs numbered out of order': oldBody(['#### Run 2', '- sync: a']),
};

test('#315 sync: the stored status update is read before the first Project write', () => {
  const run = runPlanning({ stored: existing({ body: oldBody() }) });
  assert.equal(run.sync.error, null);
  const read = run.fake.calls.findIndex((call) => queryOf(call).includes('statusUpdates'));
  const firstWrite = run.fake.calls.findIndex(isMutation);
  assert.ok(read >= 0 && firstWrite >= 0, 'both calls happen');
  assert.ok(read < firstWrite, `the status updates are read (call ${read}) before the first write (call ${firstWrite})`);
  assert.deepEqual(run.writes.validation, { state: 'passed', decision: 'update', runs: 1 });
  assert.equal(run.failedSummary, null, 'a passed check has no failure summary');
});

for (const [name, body] of Object.entries(CASES)) {
  test(`#315 sync: ${name} in the stored update stops the run with zero Project writes, and the status step sends nothing`, () => {
    const run = runPlanning({ stored: existing({ body }) });
    assert.ok(parseFailed(run.sync.error), String(run.sync.error));
    assert.equal(run.fake.mutations().length, 0, 'not one mutation, so no add and no fill');
    assert.equal(run.writes.sync.state, 'incomplete');
    assert.deepEqual([run.writes.sync.added, run.writes.sync.filled], [0, 0]);
    assert.deepEqual(run.writes.validation, { state: 'failed', errorClass: 'parse-failed', decision: 'update' });
    assert.ok(parseFailed(run.status.error), 'the status step fails with the same class');
    assert.equal(run.fake.calls.length, run.afterSync, 'the status step makes no call at all');
    assert.match(run.report, /stored status update check: failed \(parse-failed\)/);
    assert.match(run.report, /status update: failed/);
    assert.doesNotMatch(run.report, /stray text|#4 Priority|hand edited/);
    // The sync step prints this to the step summary when it throws (main), so the failure is visible there too.
    assert.equal(run.failedSummary, '## Weekly planning: Project sync\nstored status update check: failed (parse-failed), the sync made no Project write');
  });
}

test('#315 sync: a stored update that this run would not replace (frozen, or none) is not parsed', () => {
  const broken = existing({ body: oldBody([...LEGACY_WRITES, 'stray text']) });
  for (const [now, stored, decision] of [[T(30), broken, 'frozen'], [T(6), null, 'create']]) {
    const run = runPlanning({ stored, now });
    assert.equal(run.sync.error, null, decision);
    assert.deepEqual(run.writes.validation, { state: 'passed', decision, runs: 0 }, decision);
  }
});

test('#315 sync: a failed read of the status updates also stops the run before any write', () => {
  const fake = makeRunner({ issues: FILLS, items: FILL_ITEMS, statusFail: 'errors' });
  inTmp((dir) => {
    assert.throws(() => withRunner(fake, () => runSync({ env: ENV, outDir: dir, now: T(6) })), (error) => error instanceof PlanningError && error.errorClass === 'api-errors');
    assert.equal(fake.mutations().length, 0);
    assert.deepEqual(readJson(dir, 'writes.json').validation, { state: 'failed', errorClass: 'api-errors' });
  });
});

// A stored list of `count` filler lines after its sync line, as an earlier run of the same week would leave it.
const storedWith = (count, pad = 0) =>
  existing({ body: oldBody(['- sync: added 0, filled 49, deferred 11, failed 0', ...Array.from({ length: count }, (_, i) => `- #${1000 + i} Effort=S`), ...(pad > 0 ? [`- #1 ${'x'.repeat(pad)}`] : [])]) });

test('#315 sync: a merged list that cannot fit stops the run with zero Project writes (too-large)', () => {
  const run = runPlanning({ stored: storedWith(1300) });
  assert.ok(run.sync.error instanceof PlanningError && run.sync.error.errorClass === 'too-large', String(run.sync.error));
  assert.equal(run.fake.mutations().length, 0);
  assert.deepEqual(run.writes.validation, { state: 'failed', errorClass: 'too-large', decision: 'update' });
  assert.equal(run.fake.calls.length, run.afterSync, 'the status step makes no call');
  assert.match(run.report, /stored status update check: failed \(too-large\)/);
});

// Option names that the sanitizer makes longer: `<` becomes `&lt;`, `@` gets a zero-width space, and `closes #5` gets backticks.
const EXPAND_DEFS = { ...FIELD_DEFS, Effort: { id: 'F_E', options: { S: 'O_es', '<<<<<<<': 'O_x1', '@team': 'O_x2', '<1h': 'O_x3', 'closes #5': 'O_x4' } } };
const withItems = (issues) => ({ issues, items: issues.filter((raw) => raw.number > 5).map((raw) => projectItem(raw.number)), fieldDefs: EXPAND_DEFS });
const range = (from, to, make) => Array.from({ length: to - from + 1 }, (_, i) => make(from + i));
// The reviewer's reproduction: 30 Effort fills with the longest sanitized option come first, 49 Priority fills with the longest raw line after them.
const REPRO = withItems([
  ...range(100, 129, (n) => rawIssue(n, { labels: rawLabels('effort:<<<<<<<') })),
  ...range(500, 548, (n) => rawIssue(n, { labels: rawLabels('priority:should') })),
]);
// Mixed line lengths: adds, short and long fills, and every kind of option the sanitizer expands.
const MIXED = withItems([
  ...range(1, 5, (n) => rawIssue(n, { labels: rawLabels('effort:closes #5') })),
  ...range(100, 129, (n) => rawIssue(n, { labels: rawLabels('effort:<<<<<<<') })),
  ...range(200, 209, (n) => rawIssue(n, { labels: rawLabels('priority:should', 'effort:@team') })),
  ...range(300, 309, (n) => rawIssue(n, { labels: rawLabels('effort:<1h') })),
  ...range(400, 419, (n) => rawIssue(n, { labels: rawLabels('effort:S') })),
  ...range(500, 548, (n) => rawIssue(n, { labels: rawLabels('priority:should') })),
]);
// One line at a time: every stored list the check lets through must render and send; the rest must stop with zero writes.
// `pad` makes the last stored line longer by that many characters, so the sweep also moves in steps finer than one line (17 characters).
function sweepBound(plan, from, to, pads = [0, 3, 6, 9, 12, 15]) {
  const passed = [];
  const failed = [];
  for (const [count, pad] of range(from, to, (n) => n).flatMap((n) => pads.map((p) => [n, p]))) {
    const run = runPlanning({ stored: storedWith(count, pad), ...plan });
    if (run.sync.error) {
      failed.push(count);
      assert.equal(run.sync.error.errorClass, 'too-large', String(count));
      assert.equal(run.fake.mutations().length, 0, String(count));
    } else {
      passed.push(count);
      assert.equal(run.status.error, null, `count ${count}: ${run.status.error}`);
      assert.equal(run.status.result.outcome, 'updated', String(count));
      assert.ok(statusInput(run.fake.mutations().at(-1)).body.length <= MAX_BODY_CHARS, String(count));
    }
  }
  assert.ok(passed.length > 0 && failed.length > 0, `the sweep crosses the bound: passed up to ${passed.at(-1)}, failed from ${failed[0]}`);
}

test('#315 sync: whatever the check lets through, the status step can then render and send', () => {
  sweepBound({}, 1060, 1100);
});

test('#315 sync: the same holds with mixed line lengths and options the sanitizer expands, one line at a time', () => {
  sweepBound(MIXED, 1040, 1110);
});

test('#315 sync: reviewer reproduction: sanitized-longer fills that come first are counted by their sanitized length', () => {
  sweepBound(REPRO, 1040, 1110);
});

// At most 49 planned writes, so no `deferred:` line absorbs a difference, and 12 milestones that are no option of the Wave field,
// so the real sync line carries `, unmatched 12`.
const UNMATCHED = withItems([
  ...range(500, 548, (n) => rawIssue(n, { labels: rawLabels('priority:should') })),
  ...range(600, 611, (n) => rawIssue(n, { milestone: { title: 'Wave 99' } })),
]);
test('#315 sync: the sync line of the bound carries the largest parts (incomplete, unmatched), tested with no deferred line to absorb them', () => {
  sweepBound(UNMATCHED, 1040, 1100);
});

test('#315 sync: the bound counts what this run can add, so a plan with one write needs less room than one with sixty', () => {
  const sixty = runPlanning({ stored: storedWith(1120) });
  assert.equal(sixty.sync.error?.errorClass, 'too-large');
  const one = runPlanning({ stored: storedWith(1120), issues: [rawIssue(5, { labels: rawLabels('priority:should') })], items: [projectItem(5)] });
  assert.equal(one.sync.error, null, String(one.sync.error));
});

test('#315 dry run: the check is made and reported, and nothing is written either way', () => {
  const ok = runPlanning({ stored: existing({ body: oldBody() }), env: DRY_ENV });
  assert.equal(ok.fake.mutations().length, 0);
  assert.deepEqual(ok.writes.validation, { state: 'passed', decision: 'update', runs: 1 });
  assert.match(ok.report, /stored status update check: passed \(update, 1 earlier run\)/);
  const bad = runPlanning({ stored: existing({ body: oldBody([...LEGACY_WRITES, 'stray text']) }), env: DRY_ENV });
  assert.ok(parseFailed(bad.sync.error));
  assert.equal(bad.fake.mutations().length, 0);
  assert.match(bad.report, /stored status update check: failed \(parse-failed\)/);
});

test('#315 a live run keeps the check to a class and a count, never a line of the stored list', () => {
  const run = runPlanning({ stored: existing({ body: oldBody() }) });
  assert.equal(run.status.result.outcome, 'updated');
  assert.doesNotMatch(`${run.status.result.summary}\n${run.report}\n${JSON.stringify(run.writes)}`, /#4 Priority|#5 Effort/);
});

// ---- #318: the deferred counters name their unit ----

// 18 issues, each owing an add and two fills (54 writes). Adds come first: all 18 adds, then 31 fills in issue order, so
// issues 1 to 15 are complete and issue 16 gets one of its two fills. Held back: its second fill, and both fills of 17 and 18.
// That is 5 writes for 3 issues.
const OWING = Array.from({ length: 18 }, (_, i) => rawIssue(i + 1, { labels: rawLabels('priority:should', 'effort:M') }));

test('#318 sync: the deferred counters say how many writes are held back and for how many issues', () => {
  for (const env of [ENV, DRY_ENV]) {
    inTmp((dir) => {
      withRunner(makeRunner({ issues: OWING }), () => runSync({ env, outDir: dir }));
      const { sync } = readJson(dir, 'writes.json');
      assert.deepEqual([sync.deferred, sync.deferredIssues], [5, 3], env.INPUT_DRY_RUN);
      assert.equal(syncLine({ ...sync, state: 'complete' }, { dryRun: env === DRY_ENV }), env === DRY_ENV ? 'sync: would add 18, would fill 31, deferred 5 writes for 3 issues, failed 0' : 'sync: added 18, filled 31, deferred 5 writes for 3 issues, failed 0');
    });
  }
});

test('#318 sync: the deferred line lists issues, and a count of writes larger than the list is no contradiction', () => {
  const many = Array.from({ length: 52 }, (_, i) => rawIssue(i + 1, { labels: rawLabels('priority:should', 'effort:M') }));
  inTmp((dir) => {
    withRunner(makeRunner({ issues: many }), () => runSync({ env: DRY_ENV, outDir: dir }));
    const { sync, writes } = readJson(dir, 'writes.json');
    assert.deepEqual([sync.deferred, sync.deferredIssues], [156 - MAX_PROJECT_WRITES, 52]);
    assert.equal(writes.at(-1), `deferred issues: ${Array.from({ length: 52 }, (_, i) => `#${i + 1}`).join(', ')}`);
  });
});

test('#318 syncLine and the risk line use the same two units', () => {
  const sync = { state: 'complete', added: 36, filled: 13, deferred: 5, deferredIssues: 2, failed: 0, unmatched: 0 };
  assert.equal(syncLine(sync), 'sync: added 36, filled 13, deferred 5 writes for 2 issues, failed 0');
  const risks = sectionOf(render(build([]), {}, { sync, lines: [] }), 'Risks');
  assert.match(risks, /^- Project sync deferred 5 writes for 2 issues \(budget of 49 reached\)$/m);
});

test('#318 the Project writes count counts the writes made: not the sync line and not the deferred issues line, old or new', () => {
  const previous = parseProjectWrites(oldBody(['- sync: added 1, filled 1, deferred 3, failed 0', '- #4 Priority=should', '- #5 Effort=S', '- deferred: #7, #8']));
  const sync = { state: 'complete', added: 0, filled: 1, deferred: 5, deferredIssues: 2, failed: 0, unmatched: 0 };
  const body = render(build([]), {}, { sync, lines: ['#6 Wave=Wave 1', 'deferred issues: #9, #10'] }, { previous });
  assert.equal(sectionCounts(body)['Project writes'], 3, 'two items of the stored run and one of this run');
  assert.equal(sectionCounts('### Project writes\n- sync: a\n- #1 x\n- deferred issues: #2\n- deferred: #3\n')['Project writes'], 1);
});

test('#318 a stored list with the old and the new sync line parses, and the next run merges both', () => {
  const stored = oldBody([
    '#### Run 1',
    '- sync: added 1, filled 2, deferred 3, failed 0',
    '- #4 Priority=should',
    '- deferred: #7, #8',
    '#### Run 2',
    '- sync: added 0, filled 1, deferred 5 writes for 2 issues, failed 0',
    '- #6 Wave=Wave 1',
    '- deferred issues: #9, #10',
  ]);
  const runs = parseProjectWrites(stored);
  assert.deepEqual(runs.map((run) => run[0]), ['sync: added 1, filled 2, deferred 3, failed 0', 'sync: added 0, filled 1, deferred 5 writes for 2 issues, failed 0']);
  const next = render(build([]), {}, { sync: { ...COMPLETE, deferredIssues: 0 }, lines: [] }, { previous: runs });
  assert.equal(writesOf(next).filter((line) => line.startsWith('- sync: ')).length, 3);
  assert.ok(writesOf(next).includes('- sync: added 0, filled 0, deferred 0 writes for 0 issues, failed 0'));
  assert.ok(writesOf(next).includes('- deferred: #7, #8') && writesOf(next).includes('- deferred issues: #9, #10'));
});

test('#318 the status step writes the new wording of the sync line and the deferred line into the stored list', () => {
  // 60 planned writes: the `deferred issues:` line exists and the sync line has two-digit counts.
  const run = runPlanning({ stored: existing({ body: oldBody() }) });
  assert.equal(run.sync.error, null);
  assert.deepEqual([run.writes.sync.deferred, run.writes.sync.deferredIssues], [11, 11]);
  const lines = writesOf(statusInput(run.fake.mutations().at(-1)).body);
  assert.ok(lines.some((line) => /^- sync: .*deferred 11 writes for 11 issues/.test(line)), lines.join('\n'));
  assert.ok(lines.some((line) => line.startsWith('- deferred issues: #')), lines.join('\n'));
});

test('#318 dry run: the Project writes count of an earlier run leaves out its deferred line', () => {
  for (const lines of [
    ['- sync: added 0, filled 3, deferred 2 writes for 2 issues, failed 0', '- #7 Priority=must', '- #8 Priority=must', '- #9 Priority=must', '- deferred issues: #10, #11'],
    ['- sync: added 0, filled 3, deferred 2, failed 0', '- #7 Priority=must', '- #8 Priority=must', '- #9 Priority=must', '- deferred: #10, #11'],
  ]) {
    for (const env of [ENV, DRY_ENV]) {
      const run = runPlanning({ stored: existing({ body: oldBody(lines) }), issues: [rawIssue(5, { labels: rawLabels('priority:should') })], items: [projectItem(5)], env });
      assert.match(run.report, /sections: .*Project writes 4\b/, `${env === DRY_ENV ? 'dry' : 'live'} ${lines[0]}`);
    }
  }
});

test('#318 dry run: an archived line is no write and is left out of the Project writes count', () => {
  const sync = { ...COMPLETE, filled: 1 };
  const body = render(build([]), {}, { sync, lines: ['#6 would fill Priority=should', '#9 archived in the Project, left alone'] }, { dryRun: true });
  assert.equal(sectionCounts(body)['Project writes'], 1);
});

// The bound counts every planned line in full, whatever the earlier runs hold: the real run lists a line again unless an earlier run
// holds it word for word, and what it lists can differ from what the bound assumed (the deferred line, cut at 200 characters, names
// the lowest issues first, so an earlier run that deferred the same issues holds the bound's line but not the real one).
const heldBack = (storedLines, count, pad) =>
  existing({ body: oldBody(['- sync: added 0, filled 49, deferred 60 writes for 60 issues, failed 0', ...Array.from({ length: count }, (_, i) => `- #${1000 + i} Effort=S`), ...(pad > 0 ? [`- #1 ${'x'.repeat(pad)}`] : []), ...storedLines]) });

test('#315 sync: an earlier run whose deferred line equals this run\'s bound line still leaves room for the real line', () => {
  const storedLine = `- ${`deferred issues: ${range(101, 160, (n) => `#${n}`).join(', ')}`.slice(0, 200)}`;
  let passed = 0;
  for (const count of range(1060, 1100, (n) => n)) {
    for (const pad of [0, 3, 6, 9, 12, 15]) {
      const run = runPlanning({ stored: heldBack([storedLine], count, pad) });
      if (run.sync.error) {
        assert.equal(run.fake.mutations().length, 0, `${count}/${pad}`);
        continue;
      }
      passed += 1;
      assert.equal(run.status.error, null, `count ${count} pad ${pad}: ${run.status.error}`);
    }
  }
  assert.ok(passed > 0, 'the sweep passes the check somewhere');
});

// The invariant over more shapes: whatever the check lets through renders and sends within the limit. Six-digit issue numbers, a
// plan of 60 fills, earlier runs in the old and the new wording (one run, and three labelled runs), each holding a deferred line
// that starts with this run's own lowest issues.
test('#315 sync: a count that passes the check always renders and sends, for long issue numbers and several earlier runs in both wordings', () => {
  const plans = {
    short: { issues: FILLS, items: FILL_ITEMS, first: 101 },
    long: (() => {
      const issues = Array.from({ length: 60 }, (_, i) => rawIssue(100001 + i, { labels: rawLabels('priority:should') }));
      return { issues, items: issues.map((raw) => projectItem(raw.number)), first: 100001 };
    })(),
  };
  const deferredLine = (first, tag) => `${tag} ${Array.from({ length: 60 }, (_, i) => `#${first + i}`).join(', ')}`.slice(0, 200);
  const bodies = {
    'one run, old wording': (n, pad, first) => ['- sync: added 0, filled 49, deferred 11, failed 0', ...items(n, pad), `- ${deferredLine(first, 'deferred:')}`],
    'one run, new wording': (n, pad, first) => ['- sync: added 0, filled 49, deferred 60 writes for 60 issues, failed 0', ...items(n, pad), `- ${deferredLine(first, 'deferred issues:')}`],
    'three runs, mixed wording': (n, pad, first) => [
      '#### Run 1', '- sync: added 0, filled 49, deferred 11, failed 0', ...items(Math.floor(n / 3), 0), `- ${deferredLine(first, 'deferred:')}`,
      '#### Run 2', '- sync: added 0, filled 49, deferred 60 writes for 60 issues, failed 0', ...items(Math.floor(n / 3), 0), `- ${deferredLine(first, 'deferred issues:')}`,
      '#### Run 3', '- sync: added 0, filled 49, deferred 60 writes for 60 issues, failed 0', ...items(n - 2 * Math.floor(n / 3), pad), `- ${deferredLine(first, 'deferred issues:')}`,
    ],
  };
  const items = (n, pad) => [...Array.from({ length: n }, (_, i) => `- #${1000 + i} Effort=S`), ...(pad > 0 ? [`- #1 ${'x'.repeat(pad)}`] : [])];
  for (const [planName, plan] of Object.entries(plans)) {
    for (const [bodyName, make] of Object.entries(bodies)) {
      let passed = 0;
      for (const count of range(900, 1150, (n) => n).filter((n) => n % 2 === 0)) {
        for (const pad of [0, 5, 11]) {
          const run = runPlanning({ stored: existing({ body: oldBody(make(count, pad, plan.first)) }), issues: plan.issues, items: plan.items });
          if (run.sync.error) continue;
          passed += 1;
          assert.equal(run.status.error, null, `${planName} / ${bodyName} / count ${count} pad ${pad}: ${run.status.error}`);
        }
      }
      assert.ok(passed > 0, `${planName} / ${bodyName}: the sweep passes the check somewhere`);
    }
  }
});

// An earlier run holds the 49 fill lines word for word; 30 short adds come first, so the real run prints other lines than the bound's 49 longest.
test('#315 sync: the bound counts item lines in full when the real run prints other lines than the bound picked', () => {
  const adds = range(200, 229, (n) => rawIssue(n, { labels: [] }));
  const fills = range(101, 149, (n) => rawIssue(n, { labels: rawLabels('priority:should') }));
  const stored = (count, pad) => existing({ body: oldBody(['- sync: added 0, filled 49, deferred 0 writes for 0 issues, failed 0', ...range(101, 149, (n) => `- #${n} Priority=should`), ...Array.from({ length: count }, (_, i) => `- #${1000 + i} Effort=S`), ...(pad > 0 ? [`- #1 ${'x'.repeat(pad)}`] : [])]) });
  let passed = 0;
  for (let count = 980; count <= 1120; count += 1) for (const pad of [0, 4, 8, 12, 16]) {
    const run = runPlanning({ stored: stored(count, pad), issues: [...adds, ...fills], items: fills.map((raw) => projectItem(raw.number)) });
    if (run.sync.error) continue;
    passed += 1;
    assert.equal(run.status.error, null, `count ${count} pad ${pad}: ${run.status.error}`);
    assert.ok(statusInput(run.fake.mutations().at(-1)).body.length <= MAX_BODY_CHARS);
  }
  assert.ok(passed > 0);
});

test('#315 sync: the same holds when an earlier run holds the planned item lines word for word', () => {
  const held = range(101, 160, (n) => `- #${n} Priority=should`);
  let passed = 0;
  for (const count of range(960, 1100, (n) => n)) {
    for (const pad of [0, 3, 6, 9, 12, 15]) {
      const run = runPlanning({ stored: heldBack(held, count, pad) });
      if (run.sync.error) continue;
      passed += 1;
      assert.equal(run.status.error, null, `count ${count} pad ${pad}: ${run.status.error}`);
    }
  }
  assert.ok(passed > 0);
});

// ---- #485: the rejected and skipped counts on the external-blockers watch line ----

const jobsOf = (...entries) => entries.map(([name, conclusion]) => ({ name, conclusion }));
// The agent ran, detection ended with success, and watch_match was skipped because no item was accepted.
const SKIPPED_WATCH = jobsOf(['agent', 'success'], ['detection', 'success'], ['watch_match', 'skipped'], ['watch_rejected', 'success']);
const READABLE = (rejected) => ({ rejected, readable: true });
const UNREADABLE = { rejected: null, readable: false };

test('#485 watchCounts takes rejected from one source, the rejected report first, and never adds the two', () => {
  assert.equal(planning.watchCounts({ watch: { rejected: 2 }, rejectedReport: READABLE(3) }).rejected, 3, 'the stricter report wins');
  assert.equal(planning.watchCounts({ watch: { rejected: 2 }, rejectedReport: null }).rejected, 2);
  assert.equal(planning.watchCounts({ watch: { rejected: 2 }, rejectedReport: UNREADABLE }).rejected, 2, 'an unreadable report gives way to the watch artifact');
  assert.equal(planning.watchCounts({ watch: { rejected: 2 }, rejectedReport: READABLE(0) }).rejected, 0, 'a readable zero is a count');
  assert.equal(planning.watchCounts({ watch: null, rejectedReport: null }).rejected, null);
  assert.equal(planning.watchCounts({ watch: { rejected: -1 }, rejectedReport: { rejected: 1.5, readable: true } }).rejected, null);
  assert.equal(planning.watchCounts({ watch: { rejected: 'many' }, rejectedReport: null }).rejected, null);
});

test('#485 watchCounts counts skipped entries by their label, unknown texts as other, a non-array as 0', () => {
  const skipped = [{ issue: 5, reason: REASON.duplicateMatch }, { issue: 6, reason: REASON.notEligible }, { issue: null, reason: REASON.notEligible }, { issue: 7, reason: 'text nobody wrote' }];
  assert.deepEqual(planning.watchCounts({ watch: { skipped }, rejectedReport: null }).skipped, { total: 4, byLabel: { 'duplicate match': 1, 'not eligible': 2, other: 1 } });
  for (const bad of [undefined, null, 'x', { length: 3 }]) assert.deepEqual(planning.watchCounts({ watch: { skipped: bad }, rejectedReport: null }).skipped, { total: 0, byLabel: {} });
});

test('#485 the watch line with both counts at 0 is exactly what it was, and the counts show only above 0, rejected first', () => {
  const ran = jobsOf(['agent', 'success'], ['watch_match', 'success']);
  const line = (watch, rejectedReport = null, jobs = ran) => planning.watchLine({ jobs, watch, rejectedReport });
  assert.equal(line({ skipped: [], rejected: 0 }), 'available');
  assert.equal(line({}), 'available');
  assert.equal(line({ rejected: 2 }), 'available, rejected by validation: 2');
  const skipped = [{ issue: 5, reason: REASON.duplicateMatch }, { issue: 6, reason: REASON.notEligible }, { issue: 7, reason: REASON.notEligible }];
  assert.equal(line({ skipped }), 'available, skipped: 3 (duplicate match 1; not eligible 2)');
  assert.equal(line({ skipped, rejected: 1 }), 'available, rejected by validation: 1, skipped: 3 (duplicate match 1; not eligible 2)');
  assert.equal(line({ skipped: [], rejected: 0 }, READABLE(0)), 'available');
  assert.equal(line({ rejected: 4 }, READABLE(1)), 'available, rejected by validation: 1', 'one source, not 4 + 1');
});

test('#485 a maximal suffix is still one sanitized line', () => {
  const skipped = [REASON.invalidIssueNumber, REASON.duplicateMatch, REASON.notEligible, 'text nobody wrote'].flatMap((reason) => Array.from({ length: 100 }, () => ({ issue: 1, reason })));
  const text = planning.watchLine({ jobs: jobsOf(['agent', 'success']), watch: { skipped, rejected: 100 }, rejectedReport: null });
  assert.doesNotMatch(text, /[\r\n]/);
  assert.match(text, /^available, rejected by validation: 100, skipped: 400 \(duplicate match 100; invalid issue number 100; not eligible 100; other 100\)$/);
  assert.ok(text.length < 160, String(text.length));
});

test('#485 a week where the agent ran and watch_match was skipped reads "no watch match reported", also at zero (the owner exception)', () => {
  assert.equal(watchState({ jobs: SKIPPED_WATCH, watchAvailable: false, rejectedReport: READABLE(0) }), 'no watch match reported', 'a plain noop week');
  assert.equal(planning.watchLine({ jobs: SKIPPED_WATCH, watch: null, rejectedReport: READABLE(0) }), 'no watch match reported');
  assert.equal(planning.watchLine({ jobs: SKIPPED_WATCH, watch: null, rejectedReport: READABLE(3) }), 'no watch match reported, rejected by validation: 3', 'the all-rejected week');
  assert.equal(planning.watchLine({ jobs: SKIPPED_WATCH.filter((j) => j.name !== 'watch_rejected'), watch: null, rejectedReport: null }), 'no watch match reported', 'a flagged verdict: no report, no count (the accepted blind spot)');
});

test('#485 guard 1: a detection job that did not conclude success keeps the line at "not available"', () => {
  for (const conclusion of ['failure', 'skipped', 'cancelled', null, undefined]) {
    const jobs = jobsOf(['agent', 'success'], ['detection', conclusion], ['watch_match', 'skipped']);
    assert.equal(watchState({ jobs, watchAvailable: false, rejectedReport: READABLE(0) }), 'not available', String(conclusion));
  }
  assert.equal(watchState({ jobs: jobsOf(['agent', 'success'], ['watch_match', 'skipped']), watchAvailable: false, rejectedReport: READABLE(0) }), 'not available', 'no detection job in the list');
});

test('#485 guard 2: an unreadable agent output keeps the line at "not available"', () => {
  for (const report of [UNREADABLE, { rejected: null }, { rejected: 2 }, { rejected: -1, readable: true }, 'x']) {
    assert.equal(watchState({ jobs: SKIPPED_WATCH, watchAvailable: false, rejectedReport: report }), 'not available', JSON.stringify(report));
  }
});

test('#485 watchState keeps its other states: agent skipped, watch_match not skipped, no agent, no jobs', () => {
  assert.equal(watchState({ jobs: jobsOf(['agent', 'skipped']), watchAvailable: false, rejectedReport: READABLE(0) }), 'no watch matches to check this week');
  assert.equal(watchState({ jobs: jobsOf(['agent', 'success'], ['detection', 'success'], ['watch_match', 'failure']), watchAvailable: false, rejectedReport: READABLE(0) }), 'not available');
  assert.equal(watchState({ jobs: jobsOf(['agent', 'success'], ['detection', 'success'], ['watch_match', 'success']), watchAvailable: true }), 'available');
  assert.equal(watchState({ jobs: jobsOf(['agent', 'success'], ['detection', 'success'], ['watch_match', 'success']), watchAvailable: true, rejectedReport: UNREADABLE }), 'available', 'the guards apply to a skipped watch_match only');
  assert.equal(watchState({ jobs: null, watchAvailable: false, rejectedReport: READABLE(0) }), 'not available');
  assert.equal(planning.watchLine({ jobs: jobsOf(['agent', 'skipped']), watch: null, rejectedReport: READABLE(5) }), 'no watch matches to check this week', 'no suffix outside the two states');
  assert.equal(planning.watchLine({ jobs: null, watch: { rejected: 2 }, rejectedReport: null }), 'not available');
});

test('#485 the skipped numbers are counted only: they do not pass through issueEntry, so dropped stays as it was', () => {
  const model = findingsModel();
  const watch = { skipped: [{ issue: 99, reason: REASON.notEligible }, { issue: 1, reason: REASON.duplicateMatch }, { issue: null, reason: REASON.invalidIssueNumber }] };
  const result = upstreamFindings({ model, livePrs: [], housekeepingReport: null, upstream: null, watch });
  assert.equal(result.dropped, 0);
  assert.deepEqual([result.needsOwner, result.risks], [[], []]);
});

test('#485 collect: the rejected report of a live run is downloaded and the all-rejected week reads as such', async () => {
  const { data, body } = await collectWith({
    ...blockersRoutes([{ ...upstreamRun, id: 78 }], {}),
    '/runs/78/jobs': { jobs: SKIPPED_WATCH },
    'external-blockers-upstream': (args) => {
      mkdirSyncFor(args.at(-1));
      writeFileSync(join(args.at(-1), 'external-blockers-upstream.json'), '{}');
      return '';
    },
    'external-blockers-rejected': (args) => {
      mkdirSyncFor(args.at(-1));
      writeFileSync(join(args.at(-1), 'external-blockers-rejected.json'), JSON.stringify({ rejected: 3, readable: true }));
      return '';
    },
  });
  assert.equal(data.facts.upstream.watch, 'no watch match reported, rejected by validation: 3');
  assert.match(sectionOf(body, 'Upstream runs'), /^- external blockers watch: no watch match reported, rejected by validation: 3$/m);
});

test('#485 collect: a failed download of the rejected report is a missing report, never a crash', async () => {
  const { data } = await collectWith({
    ...blockersRoutes([{ ...upstreamRun, id: 78 }], {}),
    '/runs/78/jobs': { jobs: SKIPPED_WATCH },
    'external-blockers-rejected': () => {
      throw new Error('404');
    },
  });
  assert.equal(data.facts.upstream.watch, 'no watch match reported');
});

test('#485 collect: with no live external run the watch line is "not available" and nothing extra is downloaded', async () => {
  const { data } = await collectWith({
    ...blockersRoutes([{ ...upstreamRun }], { dry: [77] }),
    '/runs/77/jobs': { jobs: SKIPPED_WATCH },
    'external-blockers-rejected': () => {
      throw new Error('a dry run must not be downloaded');
    },
  });
  assert.equal(data.facts.upstream.watch, 'not available');
});
