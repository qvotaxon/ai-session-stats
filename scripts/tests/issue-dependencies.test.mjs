import assert from 'node:assert/strict';
import { test } from 'node:test';
import { MARKER, parseDependsOn, planMigration, planUnblock, unblock } from '../issue-dependencies.mjs';

const REPO = 'octo/repo';
const OWNER = 'octo';

const issue = (labels, extra = {}) => ({ number: 10, state: 'open', author: OWNER, labels, ...extra });
const blocker = (number, state, stateReason = null) => ({ number, state, stateReason, ref: `#${number}` });
const plan = (labels, blockers, extra) => planUnblock({ issue: issue(labels, extra), blockers, owner: OWNER });

test('parseDependsOn reads the header line, the heading section, URLs and other repositories', () => {
  const body = [
    'Context',
    '**Depends on:** #3, octo/repo#4, other/repo#5',
    '### Depends on',
    '',
    '#6 and https://github.com/octo/repo/issues/7',
    '### Next',
    'mentions #99',
  ].join('\n');
  assert.deepEqual(parseDependsOn(body, REPO), { same: [3, 4, 6, 7], other: ['other/repo#5'] });
});

test('parseDependsOn ignores None, code fences, quotes and plain mentions', () => {
  const body = ['See #1', '> Depends on: #2', '```', 'Depends on: #3', '```', '### Depends on', 'None'].join('\n');
  assert.deepEqual(parseDependsOn(body, REPO), { same: [], other: [] });
});

test('all blockers completed removes status:blocked', () => {
  assert.deepEqual(plan(['agent-ready', 'status:blocked'], [blocker(1, 'closed', 'completed')]).actions, [
    { type: 'remove-label', label: 'status:blocked' },
  ]);
});

test('all blockers completed and not blocked changes nothing', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'closed', 'completed')]).actions, []);
});

test('a blocker closed as not planned comments with the marker and adds needs-human-decision', () => {
  const { actions } = plan(['agent-ready', 'status:blocked'], [blocker(2, 'closed', 'not_planned'), blocker(1, 'closed', 'completed')]);
  assert.deepEqual(actions, [
    { type: 'comment', body: `${MARKER}\ndependency #2 was closed but not completed; this needs an owner decision.` },
    { type: 'add-label', label: 'needs-human-decision' },
  ]);
});

test('a reopened (open) blocker adds status:blocked, once', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'open'), blocker(2, 'closed', 'completed')]).actions, [
    { type: 'add-label', label: 'status:blocked' },
  ]);
  assert.deepEqual(plan(['agent-ready', 'status:blocked'], [blocker(1, 'open')]).actions, []);
});

test('an open blocker wins over a blocker closed for another reason', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'open'), blocker(2, 'closed', 'not_planned')]).actions, [
    { type: 'add-label', label: 'status:blocked' },
  ]);
});

test('skips cross-repo, needs-human-decision, not agent-ready, closed, foreign author and no blockers', () => {
  const one = [blocker(1, 'closed', 'completed')];
  assert.match(plan(['agent-ready', 'cross-repo'], one).skip, /cross-repo/);
  assert.match(plan(['agent-ready', 'needs-human-decision'], one).skip, /needs-human-decision/);
  assert.match(plan([], one).skip, /agent-ready/);
  assert.match(plan(['agent-ready'], one, { state: 'closed' }).skip, /not open/);
  assert.match(plan(['agent-ready'], one, { author: 'someone' }).skip, /owner/);
  assert.match(plan(['agent-ready'], []).skip, /no native blockers/);
});

test('an issue that carries the "Filed by local agent" marker is not skipped (ADR-0018 scopes agent-filed issues in)', () => {
  assert.deepEqual(plan(['agent-ready', 'status:blocked'], [blocker(1, 'closed', 'completed')], { body: 'Filed by local agent' }).actions, [
    { type: 'remove-label', label: 'status:blocked' },
  ]);
});

function fakeApi(issues, edges) {
  const writes = [];
  return {
    writes,
    getIssue: async (n) => issues[n] ?? null,
    blocking: async (n) => Object.keys(edges).map(Number).filter((k) => edges[k].some((b) => b.number === n) && issues[k]?.state === 'open'),
    blockedBy: async (n) => edges[n] ?? [],
    listReadyIssues: async () => Object.keys(issues).map(Number),
    apply: async (n, action) => writes.push([n, action]),
  };
}

test('unblock on an event evaluates the issues the changed issue blocks, and a dry run writes nothing', async () => {
  const issues = {
    10: issue(['agent-ready', 'status:blocked'], { number: 10 }),
    11: issue(['agent-ready', 'status:blocked'], { number: 11 }),
  };
  const edges = { 10: [blocker(1, 'closed', 'completed')], 11: [blocker(1, 'closed', 'completed'), blocker(2, 'open')] };
  const lines = [];
  const dry = fakeApi(issues, edges);
  await unblock({ api: dry, repository: REPO, owner: OWNER, issueNumber: 1, dryRun: true, log: (l) => lines.push(l) });
  assert.deepEqual(dry.writes, []);
  assert.deepEqual(lines, ['#10: would remove-label status:blocked', '#11: no change']);

  const live = fakeApi(issues, edges);
  await unblock({ api: live, repository: REPO, owner: OWNER, issueNumber: 1, dryRun: false, log: () => {} });
  assert.deepEqual(live.writes, [[10, { type: 'remove-label', label: 'status:blocked' }]]);
});

test('planMigration adds missing relations only, skips other repositories and itself', async () => {
  const api = {
    blockedBy: async (n) => (n === 20 ? [{ number: 1 }] : []),
    getIssue: async (n) => (n === 404 ? null : { id: n * 1000 }),
  };
  const issues = [
    { number: 20, body: '**Depends on:** #1, #2, #20, #404, x/y#3' },
    { number: 21, body: 'no dependencies here' },
  ];
  assert.deepEqual(await planMigration({ api, repository: REPO, issues }), [
    {
      number: 20,
      add: [{ ref: '#2', id: 2000 }],
      present: ['#1'],
      skipped: [
        { ref: '#20', reason: 'refers to itself' },
        { ref: '#404', reason: 'issue not found' },
        { ref: 'x/y#3', reason: 'other repository; cross-repository dependencies are not verified' },
      ],
    },
  ]);
});
