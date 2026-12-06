import assert from 'node:assert/strict';
import { copyFileSync, linkSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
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
  NEXT_PER_WAVE,
  blockingChains,
  buildModel,
  cap,
  closedByWorkflows,
  doneThisWeek,
  epicsWithoutProgress,
  needsOwner,
  nextPerWave,
  pickRun,
  proposals,
  renderStatusUpdate,
  resolvedBlockers,
  runReport,
  sectionCounts,
  statusDrift,
  upstreamFindings,
  upstreamStatus,
  watchState,
  waveOf,
  weekWindow,
} from '../issue-planning.mjs';
import { MARKER } from '../issue-triage.mjs';

const OWNER = 'octo-owner';
const WAVES = ['Wave 0', 'Wave 1', 'Wave 2', 'Wave 3', 'Wave 4', 'Wave 5'];
const GOOD_BODY = '### Context\nwhy\n\n### Acceptance criteria\n- [ ] one';
const READY_LABELS = ['type:task', 'area:ci', 'priority:should', 'effort:S'];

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
  assert.equal(MAX_PROJECT_WRITES, 50);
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
  assert.deepEqual(blockingChains(model), { chains: [], cycles: [], inversions: [], foreignBlockers: [], closedNotCompleted: [] });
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
const render = (model, over = {}, writes = { deferred: 0 }, opts = {}) => renderStatusUpdate(model, baseFacts(model, over), writes, { week: win, ...opts });
const HEADINGS = [
  'Done this week',
  'Closed by the workflows',
  'Resolved external blockers',
  'Needs the owner',
  'Proposed next items per wave',
  'Risks',
  'Status drift',
  'Upstream runs',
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
    { deferred: 4 },
  );
  const drift = sectionOf(body, 'Status drift');
  assert.match(drift, /- #1 expected In Progress, is Todo/);
  assert.match(drift, /- #2 expected Todo, is empty/);
  assert.match(drift, /- Wave differs from milestone: #3/);
  const risks = sectionOf(body, 'Risks');
  assert.match(risks, /cycle: #2, #3/);
  assert.match(risks, /inversion: #2 \(Wave 1\) is blocked by #3 \(Wave 3\)/);
  assert.match(risks, /epic #7: no sub-issues/);
  assert.match(risks, /Project sync deferred 4 writes/);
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

test('renderStatusUpdate stays within max, keeps the first two lines and ends with "and N more"', () => {
  const model = build(Array.from({ length: 8 }, (_, i) => issue(i + 1, ['needs-human-decision'])));
  const body = render(model, {}, { deferred: 0 }, { max: 400 });
  assert.ok(body.length <= 400, `length ${body.length}`);
  const lines = body.split('\n');
  assert.equal(lines[0], MARKER);
  assert.equal(lines[1], 'Week of 2026-11-30');
  assert.match(lines.at(-1), /^and \d+ more$/);
  assert.doesNotMatch(render(model), /\nand \d+ more$/);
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

const SYNC = { added: 2, filled: 3, deferred: 1 };
const ONE_WRITE = [{ issue: 12, field: 'Wave', option: 'Wave 1' }];

test('runReport: a dry run prints the full body, a live run prints counts only (O-4)', () => {
  const model = build([issue(12, ['needs-human-decision'], { title: 'Secret Title' })]);
  const body = render(model);
  const dry = runReport({ dryRun: true, body, sync: SYNC, outcome: 'dry run, nothing written', writes: ONE_WRITE });
  assert.match(dry.summary, /Secret Title/);
  assert.deepEqual(dry.writesJson.writes, ONE_WRITE);
  for (const outcome of ['created', 'updated']) {
    const live = runReport({ dryRun: false, body, sync: SYNC, outcome, writes: ONE_WRITE });
    assert.match(live.summary, /sync: added 2, filled 3, deferred 1/);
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
