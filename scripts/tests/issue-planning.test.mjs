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
  needsOwner,
  nextPerWave,
  proposals,
  waveOf,
} from '../issue-planning.mjs';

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
  const model = build([issue(1, [], { body: 'nothing' }), issue(2, [], { body: '### Context\nonly' }), issue(3), issue(4, [], { body: 'x', state: 'closed' })]);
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
