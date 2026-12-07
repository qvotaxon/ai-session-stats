import assert from 'node:assert/strict';
import { test } from 'node:test';
import { MARKER, parseDependsOn, planMigration, planUnblock, runMigration, unblock } from '../issue-dependencies.mjs';
import { dryRunReason, resolveDryRun } from '../unblock-issues.mjs';

const REPO = 'octo/repo';
const OWNER = 'octo';

const issue = (labels, extra = {}) => ({ number: 10, state: 'open', author: OWNER, labels, ...extra });
const blocker = (number, state, stateReason = null) => ({ number, state, stateReason, ref: `#${number}` });
const plan = (labels, blockers, extra, reopened = false) =>
  planUnblock({ issue: issue(labels, extra), blockers, owner: OWNER, reopened });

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
  // The label comes first, so a failure between the two writes never repeats the comment.
  assert.deepEqual(actions, [
    { type: 'add-label', label: 'needs-human-decision' },
    { type: 'comment', body: `${MARKER}\ndependency #2 was closed but not completed; this needs an owner decision.` },
  ]);
});

test('a reopened blocker adds status:blocked, once', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'open'), blocker(2, 'closed', 'completed')], {}, true).actions, [
    { type: 'add-label', label: 'status:blocked' },
  ]);
  assert.deepEqual(plan(['agent-ready', 'status:blocked'], [blocker(1, 'open')], {}, true).actions, []);
});

test('an open blocker alone never adds status:blocked on a closed or manual run', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'open'), blocker(2, 'closed', 'completed')]).actions, []);
});

test('an open blocker wins over a blocker closed for another reason', () => {
  assert.deepEqual(plan(['agent-ready'], [blocker(1, 'open'), blocker(2, 'closed', 'not_planned')], {}, true).actions, [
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

test('an issue whose body starts with "Filed by local agent" is skipped; one with it further down, or without it, is not', () => {
  const done = [blocker(1, 'closed', 'completed')];
  const labels = ['agent-ready', 'status:blocked'];
  assert.match(plan(labels, done, { body: 'Filed by local agent\n\n**Context**' }).skip, /local-agent marker/);
  const remove = [{ type: 'remove-label', label: 'status:blocked' }];
  assert.deepEqual(plan(labels, done, { body: '**Context**\nFiled by local agent' }).actions, remove);
  assert.deepEqual(plan(labels, done, { body: ' Filed by local agent' }).actions, remove);
  assert.deepEqual(plan(labels, done, { body: 'Context only' }).actions, remove);
  assert.deepEqual(plan(labels, done, {}).actions, remove);
});

test('unblock reads the body of the target issue, so the marker skip applies end to end', async () => {
  const issues = { 10: issue(['agent-ready', 'status:blocked'], { body: 'Filed by local agent\nText' }) };
  const api = fakeApi(issues, { 10: [blocker(1, 'closed', 'completed')] });
  const lines = [];
  await unblock({ api, repository: REPO, owner: OWNER, issueNumber: 1, dryRun: false, log: (l) => lines.push(l) });
  assert.deepEqual(api.writes, []);
  assert.deepEqual(lines, ['#10: skipped (body starts with the local-agent marker)']);
});

function fakeApi(issues, edges, events = {}) {
  const writes = [];
  return {
    writes,
    getIssue: async (n) => issues[n] ?? null,
    blocking: async (n) => Object.keys(edges).map(Number).filter((k) => edges[k].some((b) => b.number === n) && issues[k]?.state === 'open'),
    blockedBy: async (n) => edges[n] ?? [],
    labelEvents: async (n) => events[n] ?? [],
    listReadyIssues: async (creator) => Object.keys(issues).map(Number).filter((n) => issues[n].author === creator),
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

test('resolveDryRun: an event run is live only when the variable is exactly "false"', () => {
  const r = (varDryRun, inputDryRun = '') => resolveDryRun({ eventName: 'issues', inputDryRun, varDryRun });
  for (const v of [undefined, '', 'true', 'FALSE', 'False', '0', ' false', 'no']) assert.equal(r(v), true, `variable ${JSON.stringify(v)}`);
  assert.equal(r('false'), false);
  assert.equal(r('false', 'true'), false, 'the input does not apply to an event run');
  assert.equal(resolveDryRun({ eventName: undefined, varDryRun: 'false' }), false, 'an unknown event reads the variable');
  assert.equal(resolveDryRun({ eventName: undefined, varDryRun: undefined }), true);
});

test('resolveDryRun: a manual run is dry only when the input is "true", whatever the variable says', () => {
  const r = (inputDryRun, varDryRun) => resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun, varDryRun });
  assert.equal(r('true', 'false'), true);
  assert.equal(r('true', undefined), true);
  assert.equal(r('false', undefined), false);
  assert.equal(r('false', 'true'), false);
  for (const v of [undefined, '', 'TRUE', '1']) assert.equal(r(v, 'false'), false, `input ${JSON.stringify(v)}`);
});

test('a dry run from an event with the variable unset performs no write and says why; "false" writes', async () => {
  const issues = { 10: issue(['agent-ready', 'status:blocked']) };
  const edges = { 10: [blocker(1, 'closed', 'completed')] };
  const run = async (varDryRun) => {
    const api = fakeApi(issues, edges);
    const lines = [];
    const dryRun = resolveDryRun({ eventName: 'issues', inputDryRun: '', varDryRun });
    await unblock({ api, repository: REPO, owner: OWNER, issueNumber: 1, dryRun, log: (l) => lines.push(l) });
    return { api, lines };
  };
  for (const v of [undefined, '', 'true', 'FALSE']) {
    const { api, lines } = await run(v);
    assert.deepEqual(api.writes, [], `variable ${JSON.stringify(v)}`);
    assert.deepEqual(lines, ['#10: would remove-label status:blocked']);
  }
  const live = await run('false');
  assert.deepEqual(live.api.writes, [[10, { type: 'remove-label', label: 'status:blocked' }]]);
  assert.deepEqual(live.lines, ['#10: remove-label status:blocked']);
});

test('dryRunReason names the manual input or the repository variable', () => {
  assert.match(dryRunReason('workflow_dispatch'), /manual run.*dry_run/);
  assert.match(dryRunReason('issues'), /event run.*ISSUE_UNBLOCK_DRY_RUN.*"false"/);
});

test('a manual run lists only issues authored by the owner', async () => {
  const issues = { 10: issue(['agent-ready', 'status:blocked']), 12: issue(['agent-ready', 'status:blocked'], { number: 12, author: 'someone' }) };
  const edges = { 10: [blocker(1, 'closed', 'completed')], 12: [blocker(1, 'closed', 'completed')] };
  const api = fakeApi(issues, edges);
  await unblock({ api, repository: REPO, owner: OWNER, dryRun: false, log: () => {} });
  assert.deepEqual(api.writes, [[10, { type: 'remove-label', label: 'status:blocked' }]]);
});

const ev = (event, label, actor) => ({ event, label, actor });
const BOT = 'github-actions[bot]';

test('owner removed needs-human-decision after the workflow added it: no label, no second comment', () => {
  const labelEvents = [ev('labeled', 'needs-human-decision', BOT), ev('unlabeled', 'needs-human-decision', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready', 'status:blocked']), blockers: [blocker(2, 'closed', 'not_planned')], owner: OWNER, labelEvents });
  assert.deepEqual(result.actions, []);
  assert.deepEqual(result.held.map((a) => a.type), ['add-label', 'comment']);
});

test('owner removed status:blocked by hand: it is not added again while a blocker is open', () => {
  const labelEvents = [ev('labeled', 'status:blocked', BOT), ev('unlabeled', 'status:blocked', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready']), blockers: [blocker(1, 'open')], owner: OWNER, labelEvents, reopened: true });
  assert.deepEqual(result.actions, []);
  assert.deepEqual(result.held, [{ type: 'add-label', label: 'status:blocked' }]);
});

test('a label the owner set at filing, before any workflow wrote, stays managed and is removed', () => {
  // The shape of the real history of #69, #70 and #76: one owner `labeled` event, nothing else.
  const labelEvents = [ev('labeled', 'status:blocked', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready', 'status:blocked']), blockers: [blocker(1, 'closed', 'completed')], owner: OWNER, labelEvents });
  assert.deepEqual(result.actions, [{ type: 'remove-label', label: 'status:blocked' }]);
  assert.deepEqual(result.held, []);
});

test('the workflow removed status:blocked, then the owner added it again: held', () => {
  const labelEvents = [ev('labeled', 'status:blocked', OWNER), ev('unlabeled', 'status:blocked', BOT), ev('labeled', 'status:blocked', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready', 'status:blocked']), blockers: [blocker(1, 'closed', 'completed')], owner: OWNER, labelEvents });
  assert.deepEqual(result.actions, []);
  assert.deepEqual(result.held, [{ type: 'remove-label', label: 'status:blocked' }]);
});

test('the owner removed status:blocked before any workflow acted: it is never added again', () => {
  const labelEvents = [ev('labeled', 'status:blocked', OWNER), ev('unlabeled', 'status:blocked', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready']), blockers: [blocker(1, 'open')], owner: OWNER, labelEvents, reopened: true });
  assert.deepEqual(result.actions, []);
  assert.deepEqual(result.held, [{ type: 'add-label', label: 'status:blocked' }]);
});

test('labels the workflow set itself are still managed by the workflow', () => {
  const labelEvents = [ev('labeled', 'status:blocked', BOT)];
  const result = planUnblock({ issue: issue(['agent-ready', 'status:blocked']), blockers: [blocker(1, 'closed', 'completed')], owner: OWNER, labelEvents });
  assert.deepEqual(result.actions, [{ type: 'remove-label', label: 'status:blocked' }]);
  assert.deepEqual(result.held, []);
});

test('a label the owner added and removed again is held back (the owner removed it by hand)', () => {
  const labelEvents = [ev('labeled', 'status:blocked', OWNER), ev('unlabeled', 'status:blocked', OWNER)];
  const result = planUnblock({ issue: issue(['agent-ready']), blockers: [blocker(1, 'open')], owner: OWNER, labelEvents, reopened: true });
  assert.deepEqual(result.actions, []);
});

test('unblock reads the label events and logs what it leaves alone; a dry run writes nothing', async () => {
  const issues = { 10: issue(['agent-ready', 'status:blocked']) };
  const edges = { 10: [blocker(1, 'closed', 'completed')] };
  const events = { 10: [ev('labeled', 'status:blocked', BOT), ev('unlabeled', 'status:blocked', BOT), ev('labeled', 'status:blocked', OWNER)] };
  const lines = [];
  const api = fakeApi(issues, edges, events);
  await unblock({ api, repository: REPO, owner: OWNER, issueNumber: 1, dryRun: false, log: (l) => lines.push(l) });
  assert.deepEqual(api.writes, []);
  assert.deepEqual(lines, ['#10: left alone, the owner changed it by hand (remove-label status:blocked)']);
});

test('runMigration continues after a failed write and totals added, present, skipped and failed', async () => {
  const attempted = [];
  const api = {
    addBlockedBy: async (n, id) => {
      attempted.push([n, id]);
      if (id === 2000) throw new Error('boom');
    },
  };
  const report = [
    { number: 20, add: [{ ref: '#2', id: 2000 }, { ref: '#3', id: 3000 }], present: ['#1'], skipped: [{ ref: 'x/y#3', reason: 'other repository' }] },
    { number: 21, add: [{ ref: '#4', id: 4000 }], present: [], skipped: [] },
  ];
  const lines = [];
  const totals = await runMigration({ api, report, apply: true, log: (l) => lines.push(l) });
  assert.deepEqual(attempted, [[20, 2000], [20, 3000], [21, 4000]]);
  assert.deepEqual(totals, { added: 2, present: 1, skipped: 1, failed: 1 });
  assert.equal(lines.at(-1), 'added 2, already present 1, skipped 1, failed 1');

  const dry = await runMigration({ api: {}, report, apply: false, log: () => {} });
  assert.deepEqual(dry, { added: 3, present: 1, skipped: 1, failed: 0 });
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
