import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  CLEAN_DETECTION,
  MARKER,
  MAX_CANDIDATES,
  MAX_PROJECT_WRITES,
  agentReadyCandidate,
  backlogProjectUrl,
  decideTriage,
  eligibleForProject,
  eligibleForTriage,
  familyOf,
  gateFromEvents,
  missingSections,
  planLabels,
  planProjectFields,
  resolveDryRun,
  sanitizeText,
  selectCandidates,
} from '../issue-triage.mjs';

const OWNER = 'octo-owner';
const allowed = new Set([
  'type:task',
  'type:bug',
  'area:ci',
  'area:docs',
  'priority:must',
  'priority:should',
  'priority:could',
  'effort:S',
  'effort:M',
]);

const issue = (over = {}) => ({
  number: 10,
  title: 'A title',
  body: '**Context**\nx\n\n**Acceptance criteria**\n- [ ] one',
  labels: [],
  author: OWNER,
  state: 'open',
  isPullRequest: false,
  ...over,
});
const emptyGate = { removed: new Set(), held: new Set() };
const candidate = (over = {}) => ({
  number: 10,
  title: 'A title',
  labels: [],
  held: [],
  removed: [],
  ...over,
});
const request = (over = {}) => ({ issue: '10', ...over });

test('familyOf names the four planning families only', () => {
  assert.equal(familyOf('type:task'), 'type');
  assert.equal(familyOf('area:ci'), 'area');
  assert.equal(familyOf('priority:must'), 'priority');
  assert.equal(familyOf('effort:XS'), 'effort');
  assert.equal(familyOf('agent-ready'), null);
  assert.equal(familyOf('status:blocked'), null);
  assert.equal(familyOf('needs-human-decision'), null);
});

test('dry run: manual runs follow the input, other runs are dry unless the variable is exactly false', () => {
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: 'true', varDryRun: 'false' }), true);
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: '', varDryRun: 'false' }), true);
  assert.equal(resolveDryRun({ eventName: 'workflow_dispatch', inputDryRun: 'false', varDryRun: '' }), false);
  assert.equal(resolveDryRun({ eventName: 'issues', inputDryRun: '', varDryRun: 'false' }), false);
  for (const value of [undefined, '', 'False', 'no', '0', 'true']) {
    assert.equal(resolveDryRun({ eventName: 'issues', inputDryRun: '', varDryRun: value }), true, String(value));
  }
});

test('eligibility: only open, owner-authored issues; epics get no label triage but stay in the Project', () => {
  assert.equal(eligibleForTriage(issue(), OWNER), true);
  assert.equal(eligibleForTriage(issue({ author: 'someone' }), OWNER), false);
  assert.equal(eligibleForTriage(issue({ state: 'closed' }), OWNER), false);
  assert.equal(eligibleForTriage(issue({ isPullRequest: true }), OWNER), false);
  assert.equal(eligibleForTriage(issue({ labels: ['type:epic'] }), OWNER), false);
  assert.equal(eligibleForProject(issue({ labels: ['type:epic'] }), OWNER), true);
  assert.equal(eligibleForProject(issue({ author: 'someone' }), OWNER), false);
  assert.equal(eligibleForProject(issue({ isPullRequest: true }), OWNER), false);
});

test('gate 3: a label the owner removes before any workflow write is never re-added, and its family is not held', () => {
  const gate = gateFromEvents(
    [
      { event: 'labeled', actor: OWNER, label: 'priority:could', at: '2026-01-01T00:00:00Z' },
      { event: 'unlabeled', actor: OWNER, label: 'priority:could', at: '2026-01-01T00:00:05Z' },
      { event: 'labeled', actor: OWNER, label: 'priority:should', at: '2026-01-01T00:00:06Z' },
    ],
    OWNER,
  );
  assert.deepEqual([...gate.removed], ['priority:could']);
  assert.equal(gate.held.size, 0);
});

test('gate 3: an owner change after a workflow write in the family holds it, whether it adds or removes', () => {
  for (const event of ['labeled', 'unlabeled']) {
    const gate = gateFromEvents(
      [
        { event: 'labeled', actor: 'github-actions[bot]', label: 'priority:should', at: '2026-01-01T00:00:00Z' },
        { event, actor: OWNER, label: 'priority:must', at: '2026-01-02T00:00:00Z' },
      ],
      OWNER,
    );
    assert.deepEqual([...gate.held], ['priority'], event);
  }
});

test('gate 3: the own removal of the workflow does not hold the family but records that it wrote there', () => {
  const gate = gateFromEvents(
    [
      { event: 'unlabeled', actor: 'github-actions[bot]', label: 'effort:S', at: '2026-01-02T00:00:00Z' },
      { event: 'labeled', actor: 'github-actions[bot]', label: 'effort:M', at: '2026-01-02T00:00:01Z' },
    ],
    OWNER,
  );
  assert.equal(gate.held.size, 0);
  assert.deepEqual([...gate.written], ['effort']);
  assert.deepEqual([...gate.removed], ['effort:S']);
});

test('planLabels: a label swapped by the owner at filing can still be corrected once', () => {
  const swapped = candidate({ labels: ['priority:should'], removed: ['priority:could'], held: [], written: [] });
  const plan = planLabels({ candidate: swapped, request: request({ priority_label: 'priority:must', correction_reason: 'The body says it blocks the release.' }), allowed });
  assert.equal(plan.correction.next, 'priority:must');
  const back = planLabels({ candidate: swapped, request: request({ priority_label: 'priority:could', correction_reason: 'x' }), allowed });
  assert.deepEqual(back.adds, [], 'the removed label is not re-added');
});

// Whatever login the Actions token writes as, any actor that is not the owner counts as a workflow write.
for (const actor of ['some-app[bot]', 'app/github-actions', null, undefined]) {
  test(`gate 3 fails closed: a label write by ${String(actor)} then an owner change holds the family`, () => {
    for (const event of ['labeled', 'unlabeled']) {
      const gate = gateFromEvents(
        [
          { event: 'labeled', actor, label: 'priority:should', at: '2026-01-01T00:00:00Z' },
          { event, actor: OWNER, label: 'priority:must', at: '2026-01-02T00:00:00Z' },
        ],
        OWNER,
      );
      assert.deepEqual([...gate.held], ['priority'], event);
      assert.deepEqual([...gate.written], ['priority']);
    }
  });

  test(`gate 3 fails closed: from events through the candidate to the plan, no second correction after a write by ${String(actor)}`, () => {
    const events = [
      { event: 'unlabeled', actor, label: 'priority:could', at: '2026-01-02T00:00:00Z' },
      { event: 'labeled', actor, label: 'priority:should', at: '2026-01-02T00:00:01Z' },
    ];
    const issues = [issue({ labels: ['priority:should'] })];
    const { candidates } = selectCandidates({ issues, gates: { 10: gateFromEvents(events, OWNER) }, owner: OWNER, limit: 5 });
    const plan = planLabels({ candidate: candidates[0], request: request({ priority_label: 'priority:must', correction_reason: 'Because.' }), allowed });
    assert.deepEqual(plan.adds, []);
    assert.equal(plan.correction, null);
  });
}

test('gate 3: owner-only events before any write hold nothing, from events through the candidate to the plan', () => {
  const events = [
    { event: 'unlabeled', actor: OWNER, label: 'priority:could', at: '2026-01-01T00:00:00Z' },
    { event: 'labeled', actor: OWNER, label: 'priority:should', at: '2026-01-01T00:00:01Z' },
  ];
  const issues = [issue({ labels: ['priority:should'] })];
  const { candidates } = selectCandidates({ issues, gates: { 10: gateFromEvents(events, OWNER) }, owner: OWNER, limit: 5 });
  const plan = planLabels({ candidate: candidates[0], request: request({ priority_label: 'priority:must', correction_reason: 'Because.' }), allowed });
  assert.equal(plan.correction.next, 'priority:must');
});

test('planLabels: no correction in a family the workflow already wrote in', () => {
  const written = candidate({ labels: ['priority:should'], written: ['priority'] });
  const plan = planLabels({ candidate: written, request: request({ priority_label: 'priority:must', correction_reason: 'Because.' }), allowed });
  assert.deepEqual(plan.adds, []);
  assert.equal(plan.correction, null);
});

test('gate 3: the owner adding a label after the workflow wrote one in that family holds the family', () => {
  const gate = gateFromEvents(
    [
      { event: 'labeled', actor: 'github-actions[bot]', label: 'priority:should', at: '2026-01-01T00:00:00Z' },
      { event: 'labeled', actor: OWNER, label: 'area:ci', at: '2026-01-01T00:00:01Z' },
      { event: 'labeled', actor: OWNER, label: 'priority:must', at: '2026-01-02T00:00:00Z' },
    ],
    OWNER,
  );
  assert.deepEqual([...gate.held], ['priority']);
});

test('gate 3: labels the owner set when filing, before any workflow write, are not held', () => {
  const gate = gateFromEvents(
    [
      { event: 'labeled', actor: OWNER, label: 'priority:must', at: '2026-01-01T00:00:00Z' },
      { event: 'labeled', actor: 'github-actions[bot]', label: 'effort:S', at: '2026-01-02T00:00:00Z' },
    ],
    OWNER,
  );
  assert.equal(gate.held.size, 0);
  assert.equal(gate.removed.size, 0);
});

test('selectCandidates skips other authors, epics and complete issues, honours held families and the cap', () => {
  const issues = [
    issue({ number: 1, labels: ['type:task', 'area:ci', 'priority:must', 'effort:S'] }),
    issue({ number: 2, labels: ['type:task'] }),
    issue({ number: 3, author: 'someone' }),
    issue({ number: 4, labels: ['type:epic'] }),
    issue({ number: 5, labels: ['type:task', 'area:ci', 'priority:must'] }),
    issue({ number: 6, labels: [] }),
  ];
  const gates = { 5: { removed: new Set(), held: new Set(['effort']) } };
  const result = selectCandidates({ issues, owner: OWNER, gates, limit: 10 });
  assert.deepEqual(result.candidates.map((c) => c.number), [2, 6]);
  assert.deepEqual(result.candidates[0].missing, ['area', 'priority', 'effort']);
  const capped = selectCandidates({ issues, owner: OWNER, gates, limit: 1 });
  assert.deepEqual(capped.candidates.map((c) => c.number), [2]);
  assert.equal(capped.remaining, 1);
});

test('planLabels adds a label to an empty family and never one outside the allowed set', () => {
  const plan = planLabels({ candidate: candidate(), request: request({ type_label: 'type:bug', priority_label: 'agent-ready', effort_label: 'effort:XL' }), allowed });
  assert.deepEqual(plan.adds, ['type:bug']);
  assert.equal(plan.rejected.length, 2);
  assert.deepEqual(plan.removes, []);
});

test('planLabels refuses agent-ready, status labels, needs-human-decision and type:epic even when named for a family', () => {
  for (const name of ['agent-ready', 'status:in-progress', 'needs-human-decision', 'type:epic']) {
    const plan = planLabels({ candidate: candidate(), request: request({ type_label: name }), allowed: new Set([...allowed, name]) });
    assert.deepEqual(plan.adds, [], name);
  }
});

test('planLabels puts a label of the wrong family in no family', () => {
  const plan = planLabels({ candidate: candidate(), request: request({ priority_label: 'effort:S' }), allowed });
  assert.deepEqual(plan.adds, []);
});

test('planLabels never re-adds a label that was removed and leaves a held family alone', () => {
  const plan = planLabels({
    candidate: candidate({ removed: ['priority:should'], held: ['effort'] }),
    request: request({ priority_label: 'priority:should', effort_label: 'effort:S' }),
    allowed,
  });
  assert.deepEqual(plan.adds, []);
  assert.deepEqual(plan.removes, []);
});

test('planLabels corrects a single-valued label only with a reason and only once per issue', () => {
  const base = candidate({ labels: ['priority:could', 'effort:M'] });
  const noReason = planLabels({ candidate: base, request: request({ priority_label: 'priority:must' }), allowed });
  assert.deepEqual(noReason.adds, []);
  assert.equal(noReason.correction, null);

  const one = planLabels({
    candidate: base,
    request: request({ priority_label: 'priority:must', effort_label: 'effort:S', correction_reason: 'The body says it blocks the release.' }),
    allowed,
  });
  assert.deepEqual(one.adds, ['priority:must']);
  assert.deepEqual(one.removes, ['priority:could']);
  assert.equal(one.correction.old, 'priority:could');
  assert.equal(one.correction.next, 'priority:must');
  assert.equal(one.rejected.length, 1, 'the second correction is refused');
});

test('planLabels treats area as multi-valued: adds only when the issue has none, at most three', () => {
  const has = planLabels({ candidate: candidate({ labels: ['area:ci'] }), request: request({ area_labels: 'area:docs' }), allowed });
  assert.deepEqual(has.adds, []);
  const none = planLabels({ candidate: candidate(), request: request({ area_labels: 'area:ci, area:docs, area:ci' }), allowed });
  assert.deepEqual(none.adds, ['area:ci', 'area:docs']);
});

test('decideTriage refuses everything unless the detection verdict is exactly the clean one', () => {
  assert.equal(CLEAN_DETECTION, 'success');
  for (const verdict of ['warning', 'failure', 'skipped', '', undefined, 'Success', 'success ok']) {
    const actions = decideTriage({
      items: [request({ type_label: 'type:bug' })],
      candidates: [candidate()],
      owner: OWNER,
      allowed,
      dryRun: false,
      detection: verdict,
    });
    assert.equal(actions[0].status, 'rejected', String(verdict));
    assert.deepEqual(actions[0].adds ?? [], []);
  }
  const ok = decideTriage({ items: [request({ type_label: 'type:bug' })], candidates: [candidate()], owner: OWNER, allowed, dryRun: false, detection: ' success\n' });
  assert.equal(ok[0].status, 'apply');
});

test('decideTriage ignores issues that are not candidates and answers one item per issue only', () => {
  const actions = decideTriage({
    items: [request({ issue: '99', type_label: 'type:bug' }), request({ type_label: 'type:bug' }), request({ type_label: 'type:task' }), { issue: 'abc' }],
    candidates: [candidate()],
    owner: OWNER,
    allowed,
    dryRun: false,
    detection: 'success',
  });
  assert.deepEqual(actions.map((a) => a.status), ['rejected', 'apply', 'rejected', 'rejected']);
  assert.deepEqual(actions[1].adds, ['type:bug']);
});

test('decideTriage in dry run writes nothing but still plans', () => {
  const [action] = decideTriage({ items: [request({ type_label: 'type:bug' })], candidates: [candidate()], owner: OWNER, allowed, dryRun: true, detection: 'success' });
  assert.equal(action.status, 'dry-run');
  assert.deepEqual(action.adds, ['type:bug']);
});

test('correction comment starts with the marker, gives old, new and why, and neutralises mentions and closing keywords', () => {
  const [action] = decideTriage({
    items: [request({ priority_label: 'priority:must', correction_reason: 'cc @someone, this fixes #12 <script>' })],
    candidates: [candidate({ labels: ['priority:could'] })],
    owner: OWNER,
    allowed,
    dryRun: false,
    detection: 'success',
  });
  assert.ok(action.comment.startsWith(`${MARKER}\n`));
  assert.match(action.comment, /priority:could/);
  assert.match(action.comment, /priority:must/);
  assert.doesNotMatch(action.comment, /@someone/);
  assert.doesNotMatch(action.comment, /fixes #12/i);
  assert.equal(action.comment.includes('<'), false);
});

test('no comment without a correction', () => {
  const [action] = decideTriage({ items: [request({ type_label: 'type:bug' })], candidates: [candidate()], owner: OWNER, allowed, dryRun: false, detection: 'success' });
  assert.equal(action.comment, null);
});

test('sanitizeText strips controls, mentions, html and closing keywords, and caps the length', () => {
  assert.equal(sanitizeText('a\u0000b'), 'ab');
  assert.doesNotMatch(sanitizeText('ping @owner'), /@owner/);
  assert.equal(sanitizeText('x'.repeat(50), 10).length, 10);
  assert.match(sanitizeText('Resolves #5'), /`#5`/);
});

test('missingSections names Context and Acceptance criteria when absent, and agentReadyCandidate follows them', () => {
  assert.deepEqual(missingSections('**Context**\nx\n**Acceptance criteria**\n- [ ] a'), []);
  assert.deepEqual(missingSections('## Context\nx'), ['Acceptance criteria']);
  assert.deepEqual(missingSections(''), ['Context', 'Acceptance criteria']);
  const labels = ['type:task', 'area:ci', 'priority:must', 'effort:S'];
  assert.equal(agentReadyCandidate(issue({ labels })), true);
  assert.equal(agentReadyCandidate(issue({ labels: [...labels, 'agent-ready'] })), false);
  assert.equal(agentReadyCandidate(issue({ labels: [...labels, 'needs-human-decision'] })), false);
  assert.equal(agentReadyCandidate(issue({ labels: [...labels, 'status:blocked'] })), false);
  assert.equal(agentReadyCandidate(issue({ labels: labels.slice(0, 3) })), false);
  assert.equal(agentReadyCandidate(issue({ labels, body: 'no sections' })), false);
});

const fields = {
  Status: { id: 'F1', options: { Todo: 'o1', 'In Progress': 'o2', Done: 'o3' } },
  Priority: { id: 'F2', options: { must: 'p1', should: 'p2', could: 'p3' } },
  Effort: { id: 'F3', options: { XS: 'e1', S: 'e2', M: 'e3', L: 'e4' } },
  Wave: { id: 'F4', options: { 'Wave 0': 'w0' } },
  Readiness: { id: 'F5', options: { 'agent-ready': 'r1' } },
};

test('gate 4: the field plan fills Priority and Effort when empty and nothing else (no Status, #294)', () => {
  const plan = planProjectFields({ current: {}, labels: ['priority:should', 'effort:M', 'agent-ready'], fields });
  assert.deepEqual(plan.map((w) => [w.field, w.option]), [['Priority', 'should'], ['Effort', 'M']]);
  assert.ok(plan.every((w) => w.fieldId && w.optionId));
});

test('gate 4: a field that has a value is never overwritten, Wave and Readiness are never set', () => {
  const plan = planProjectFields({ current: { Status: 'Done', Priority: 'could', Wave: 'Wave 0', Readiness: 'needs-human-decision' }, labels: ['priority:must', 'effort:L'], fields });
  assert.deepEqual(plan.map((w) => w.field), ['Effort']);
  for (const w of planProjectFields({ current: {}, labels: ['priority:must', 'effort:L', 'agent-ready', 'type:task'], fields })) {
    assert.ok(['Priority', 'Effort'].includes(w.field));
  }
});

test('gate 4: an option the Project does not have is skipped, not invented', () => {
  const plan = planProjectFields({ current: {}, labels: ['priority:urgent', 'effort:XXL'], fields });
  assert.deepEqual(plan, []);
});

test('gate 5: the backlog Project URL is built from the owner and the number and compared exactly', () => {
  assert.equal(backlogProjectUrl(OWNER, '2'), `https://github.com/users/${OWNER}/projects/2`);
  assert.throws(() => backlogProjectUrl(OWNER, '2; rm'));
  assert.throws(() => backlogProjectUrl('bad owner', '2'));
  assert.throws(() => backlogProjectUrl(OWNER, ''));
});

test('hasCorrectionComment recognises this workflow\'s earlier comment about the same correction only', async () => {
  const { hasCorrectionComment } = await import('../issue-triage.mjs');
  const correction = { family: 'priority', old: 'priority:could', next: 'priority:must' };
  const earlier = { body: `${MARKER}\n\nChanged the priority: label from \`priority:could\` to \`priority:must\`.` };
  assert.equal(hasCorrectionComment([earlier], correction), true);
  assert.equal(hasCorrectionComment([{ body: earlier.body.replace(MARKER, 'Filed by local agent') }], correction), false);
  assert.equal(hasCorrectionComment([earlier], { ...correction, next: 'priority:should' }), false);
});

// ---- the commands, with a fake `gh` ----

const { apply, syncProject, setGhRunner } = await import('../issue-triage.mjs');
const { mkdtempSync, readFileSync, writeFileSync } = await import('node:fs');
const { tmpdir } = await import('node:os');
const { join } = await import('node:path');

const PROJECT_URL = `https://github.com/users/${OWNER}/projects/2`;
const queryOf = (args) => (args.find((a) => a.startsWith('query=')) ?? '').slice(6);
const rawIssue = (labels = []) =>
  JSON.stringify({ number: 5, title: 'T', body: '', labels: labels.map((name) => ({ name })), user: { login: OWNER }, state: 'open', node_id: 'N5' });

function fakeGh({ url = PROJECT_URL, items = [], labels = ['priority:should'] } = {}) {
  const calls = [];
  const runner = (args) => {
    calls.push(args);
    const query = queryOf(args);
    if (query.includes('projectV2(number')) {
      const options = (names) => names.map((name) => ({ id: `id-${name}`, name }));
      const fields = [
        { id: 'F-Status', name: 'Status', options: options(['Todo', 'Done']) },
        { id: 'F-Priority', name: 'Priority', options: options(['must', 'should', 'could']) },
        { id: 'F-Effort', name: 'Effort', options: options(['XS', 'S', 'M', 'L']) },
      ];
      const page = { id: 'P1', url, fields: { nodes: fields }, items: { pageInfo: { hasNextPage: false }, nodes: items } };
      return JSON.stringify({ data: { user: { projectV2: page } } });
    }
    if (query.includes('addProjectV2ItemById')) return JSON.stringify({ data: { addProjectV2ItemById: { item: { id: 'I1' } } } });
    if (query.includes('node(id')) return JSON.stringify({ data: { node: { fieldValues: { nodes: [] } } } });
    if (query.includes('updateProjectV2ItemFieldValue')) return '{}';
    if (args[0] === 'api' && String(args[1]).endsWith('/issues/5')) return rawIssue(labels);
    return '';
  };
  return { calls, runner };
}

const existingItem = { id: 'I9', content: { number: 5, repository: { nameWithOwner: 'o/r' } }, fieldValues: { nodes: [] } };
const mutations = (calls) => calls.filter((args) => /addProjectV2ItemById|updateProjectV2ItemFieldValue/.test(queryOf(args)));

function run(env, fn) {
  const saved = { ...process.env };
  Object.assign(process.env, { GITHUB_REPOSITORY: 'o/r', REPO_OWNER: OWNER, ISSUE_NUMBER: '5', GH_PROJECT_TOKEN: 'x', PROJECT_NUMBER: '2', ...env });
  try {
    return fn();
  } finally {
    for (const key of Object.keys(process.env)) if (!(key in saved)) delete process.env[key];
    Object.assign(process.env, saved);
    setGhRunner(null);
    process.exitCode = 0;
  }
}
const live = { EVENT_NAME: 'workflow_dispatch', INPUT_DRY_RUN: 'false' };
const dry = { EVENT_NAME: 'workflow_dispatch', INPUT_DRY_RUN: 'true' };
const tempDir = () => mkdtempSync(join(tmpdir(), 'triage-'));

test('project sync live: adds the missing item, then fills only empty fields', () => {
  const fake = fakeGh({ labels: ['priority:should', 'effort:M'] });
  run(live, () => {
    setGhRunner(fake.runner);
    syncProject(tempDir());
  });
  const queries = mutations(fake.calls).map((args) => queryOf(args));
  assert.equal(queries.filter((q) => q.includes('addProjectV2ItemById')).length, 1);
  assert.equal(queries.filter((q) => q.includes('updateProjectV2ItemFieldValue')).length, 2, 'Priority and Effort, never Status');
});

test('project sync is idempotent: an item with its fields set is not added or changed', () => {
  const values = [{ name: 'Todo', field: { name: 'Status' } }, { name: 'should', field: { name: 'Priority' } }];
  const fake = fakeGh({ items: [{ ...existingItem, fieldValues: { nodes: values } }] });
  run(live, () => {
    setGhRunner(fake.runner);
    syncProject(tempDir());
  });
  assert.equal(mutations(fake.calls).length, 0);
});

test('project sync dry run adds nothing for a missing item', () => {
  const fake = fakeGh();
  run(dry, () => {
    setGhRunner(fake.runner);
    syncProject(tempDir());
  });
  assert.equal(mutations(fake.calls).length, 0);
});

test('project sync dry run sets no field of an existing item but records the plan', () => {
  const fake = fakeGh({ labels: ['priority:should', 'effort:M'], items: [existingItem] });
  const out = tempDir();
  run(dry, () => {
    setGhRunner(fake.runner);
    syncProject(out);
  });
  assert.equal(mutations(fake.calls).length, 0);
  assert.deepEqual(JSON.parse(readFileSync(join(out, 'project.json'), 'utf8')).results[0].set, ['Priority=should', 'Effort=M']);
});

test('gate 5: a Project whose URL is not the backlog URL is never written, and the run fails', () => {
  const fake = fakeGh({ url: `https://github.com/users/${OWNER}/projects/99`, items: [existingItem] });
  const out = tempDir();
  let exitCode;
  run(live, () => {
    setGhRunner(fake.runner);
    syncProject(out);
    exitCode = process.exitCode;
  });
  assert.equal(mutations(fake.calls).length, 0);
  assert.equal(exitCode, 1);
  assert.match(JSON.parse(readFileSync(join(out, 'project.json'), 'utf8')).results[0].error, /not the backlog Project/);
});

// Issue #294: the Project's built-in automations own Status; no triage path writes it.
const STATUS_FIXTURE_LABELS = [[], ['priority:should'], ['priority:must', 'effort:M'], ['agent-ready', 'type:task', 'priority:could', 'effort:L', 'status:blocked']];
const statusValue = [{ name: 'Todo', field: { name: 'Status' } }];
const writesStatus = (args) => args.includes('fieldId=F-Status') || args.some((a) => a.includes('F-Status'));

test('#294: no fixture makes the field plan or the Project sync write Status, on any path', () => {
  for (const labels of STATUS_FIXTURE_LABELS) {
    for (const current of [{}, { Status: 'Todo' }, { Status: 'Done', Priority: 'must' }]) {
      const plan = planProjectFields({ current, labels, fields });
      assert.equal(plan.some((w) => w.field === 'Status'), false, `plan for ${labels} / ${JSON.stringify(current)}`);
    }
    for (const items of [[], [existingItem], [{ ...existingItem, fieldValues: { nodes: statusValue } }]]) {
      for (const env of [live, dry]) {
        const fake = fakeGh({ items, labels });
        const out = tempDir();
        run(env, () => {
          setGhRunner(fake.runner);
          syncProject(out);
        });
        assert.equal(fake.calls.some(writesStatus), false, `sync calls for ${labels}`);
        const results = JSON.parse(readFileSync(join(out, 'project.json'), 'utf8')).results;
        for (const r of results) assert.equal((r.set ?? []).some((entry) => entry.startsWith('Status')), false, `recorded set for ${labels}`);
      }
    }
  }
  for (const env of [live, dry]) {
    assert.equal(applyWith(env).some((args) => args.includes('graphql')), false, 'apply sends no Project mutation');
  }
});

function applyWith(env, detection = 'success') {
  const calls = [];
  const runner = (args) => {
    calls.push(args);
    if (args[0] === 'api' && String(args[1]).endsWith('/issues/5')) return rawIssue([]);
    if (args.join(' ').includes('/labels?')) return `${JSON.stringify({ name: 'type:bug', description: '' })}\n`;
    return '';
  };
  const dir = tempDir();
  const file = join(dir, 'agent_output.json');
  writeFileSync(file, JSON.stringify({ items: [{ type: 'issue_triage_decide', issue: '5', type_label: 'type:bug' }] }));
  const candidates = join(dir, 'candidates.json');
  writeFileSync(candidates, JSON.stringify({ numbers: [5] }));
  run({ ...env, GH_AW_DETECTION_CONCLUSION: detection }, () => {
    setGhRunner(runner);
    apply(file, join(dir, 'out'), candidates);
  });
  return calls;
}
const labelWrites = (calls) => calls.filter((args) => args.includes('POST') && String(args[3]).endsWith('/labels'));

test('apply writes the label when live and detection is clean', () => {
  assert.equal(labelWrites(applyWith(live)).length, 1);
});

test('apply in dry run plans but writes no label', () => {
  assert.equal(labelWrites(applyWith(dry)).length, 0);
});

test('apply writes nothing when the detection verdict is not clean', () => {
  assert.equal(labelWrites(applyWith(live, 'warning')).length, 0);
});

test('workflow shape: the pre-agent Project step runs on every run and cannot fail the job; issue-creating reports are off', () => {
  const root = new URL('../../.github/workflows/', import.meta.url);
  const md = readFileSync(new URL('issue-triage.md', root), 'utf8');
  const lock = readFileSync(new URL('issue-triage.lock.yml', root), 'utf8');
  const project = md.slice(md.indexOf('\n  project:'), md.indexOf('\nsafe-outputs:'));
  assert.doesNotMatch(project, /has_candidates/);
  assert.match(project, /continue-on-error: true/);
  assert.match(md, /report-failed-jobs: false/);
  assert.match(md, /report-as-issue: false/);
  assert.equal(lock.includes('Report failed jobs'), false);
  assert.equal(lock.includes('Log detection run'), false);
  const conclusion = lock.slice(lock.indexOf('\n  conclusion:'), lock.indexOf('\n  detection:'));
  assert.doesNotMatch(conclusion, /issues: write/);
});

// ---- the owner identity in gate 3 ----

test('gate 3: the owner login is compared without regard to case', () => {
  for (const login of ['OCTO-OWNER', 'Octo-Owner']) {
    const gate = gateFromEvents(
      [
        { event: 'labeled', actor: 'some-app[bot]', label: 'priority:should', at: '2026-01-01T00:00:00Z' },
        { event: 'unlabeled', actor: login, label: 'priority:should', at: '2026-01-02T00:00:00Z' },
      ],
      OWNER,
    );
    assert.deepEqual([...gate.held], ['priority'], login);
  }
});

test('gate 3: a look-alike login never counts as the owner', () => {
  for (const actor of ['octo-owner[bot]', ' octo-owner', 'octo-owner ', 'xocto-owner', 'octo-owner-2', 'octo']) {
    const gate = gateFromEvents([{ event: 'labeled', actor, label: 'priority:should', at: '2026-01-01T00:00:00Z' }], OWNER);
    assert.deepEqual([...gate.written], ['priority'], `${actor} is a write by someone else`);
    assert.equal(gate.held.size, 0, actor);
    const after = gateFromEvents(
      [
        { event: 'labeled', actor, label: 'priority:should', at: '2026-01-01T00:00:00Z' },
        { event: 'labeled', actor: OWNER, label: 'priority:must', at: '2026-01-02T00:00:00Z' },
      ],
      OWNER,
    );
    assert.deepEqual([...after.held], ['priority'], `${actor} then the owner`);
  }
});

test('apply reads the label events with the owner: after the owner removed what the workflow added, the family is not written again', () => {
  const events = [
    { event: 'labeled', actor: 'some-app[bot]', label: 'priority:should', at: '2026-01-01T00:00:00Z' },
    { event: 'unlabeled', actor: OWNER, label: 'priority:should', at: '2026-01-02T00:00:00Z' },
  ];
  const catalogue = ['type:bug', 'priority:could'].map((name) => JSON.stringify({ name, description: '' })).join('\n');
  const calls = [];
  const runner = (args) => {
    calls.push(args);
    const text = args.join(' ');
    if (args[0] === 'api' && String(args[1]).endsWith('/issues/5')) return rawIssue([]);
    if (text.includes('/events')) return events.map((e) => JSON.stringify(e)).join('\n');
    if (text.includes('/labels?')) return catalogue;
    return '';
  };
  const dir = tempDir();
  const file = join(dir, 'agent_output.json');
  const item = { type: 'issue_triage_decide', issue: '5', type_label: 'type:bug', priority_label: 'priority:could' };
  writeFileSync(file, JSON.stringify({ items: [item] }));
  const candidates = join(dir, 'candidates.json');
  writeFileSync(candidates, JSON.stringify({ numbers: [5] }));
  run({ ...live, GH_AW_DETECTION_CONCLUSION: 'success' }, () => {
    setGhRunner(runner);
    apply(file, join(dir, 'out'), candidates);
  });
  const written = labelWrites(calls).flatMap((args) => args.filter((a) => a.startsWith('labels[]=')));
  assert.deepEqual(written, ['labels[]=type:bug']);
});

// ---- issue 307: a manual backfill ----

const { collect } = await import('../issue-triage.mjs');

const issueJson = (number, { state = 'open', labels = [], author = OWNER } = {}) =>
  JSON.stringify({ number, title: `T${number}`, body: '', labels: labels.map((name) => ({ name })), user: { login: author }, state, node_id: `N${number}` });
const listLine = (number, labels = []) =>
  JSON.stringify({ number, title: `T${number}`, body: '', labels, author: OWNER, state: 'open', node_id: `N${number}`, isPullRequest: false });
const decision = (issue, over = {}) => ({ type: 'issue_triage_decide', issue: String(issue), type_label: 'type:bug', ...over });

// Runs `apply` the way a manual run with an empty `issue` input does: no ISSUE_NUMBER, so a recomputed window would
// list the owner's issues. `issues` maps a number to its raw JSON; `listed` is what that listing would return.
function applyManual({ numbers, items, issues = {}, listed = [], detection = 'success', candidatesFile = true }) {
  const calls = [];
  const catalogue = ['type:bug', 'priority:could'].map((name) => JSON.stringify({ name, description: '' })).join('\n');
  const runner = (args) => {
    calls.push(args);
    const text = args.join(' ');
    const single = /\/issues\/(\d+)$/.exec(String(args[1]));
    if (args[0] === 'api' && single) return issues[single[1]] ?? issueJson(Number(single[1]));
    if (text.includes('creator=')) return listed.map((entry) => listLine(entry)).join('\n');
    if (text.includes('/labels?')) return catalogue;
    return '';
  };
  const dir = tempDir();
  const file = join(dir, 'agent_output.json');
  writeFileSync(file, JSON.stringify({ items }));
  const candidates = join(dir, 'candidates.json');
  if (candidatesFile) writeFileSync(candidates, JSON.stringify({ numbers }));
  const summary = join(dir, 'summary.md');
  writeFileSync(summary, '');
  let exitCode;
  run({ ...live, ISSUE_NUMBER: '', GH_AW_DETECTION_CONCLUSION: detection, GITHUB_STEP_SUMMARY: summary }, () => {
    setGhRunner(runner);
    apply(file, join(dir, 'out'), candidates);
    exitCode = process.exitCode;
  });
  return { calls, exitCode, summary: readFileSync(summary, 'utf8'), actions: JSON.parse(readFileSync(join(dir, 'out', 'actions.json'), 'utf8')) };
}

test('#307 (a): the safe-output job allows one call per candidate', () => {
  const md = readFileSync(new URL('../../.github/workflows/issue-triage.md', import.meta.url), 'utf8');
  const lock = readFileSync(new URL('../../.github/workflows/issue-triage.lock.yml', import.meta.url), 'utf8');
  assert.equal(MAX_CANDIDATES, 15);
  const job = md.slice(md.indexOf('    issue-triage-decide:'));
  assert.match(job, new RegExp(`^      max: ${MAX_CANDIDATES}$`, 'm'));
  assert.match(lock, new RegExp(`issue-triage-decide[^\\n]*max[^\\n]*${MAX_CANDIDATES}`));
});

test('#307 (b): collect writes the numbers of its candidates for apply', () => {
  const dir = tempDir();
  const runner = (args) => {
    const text = args.join(' ');
    if (text.includes('creator=')) return [3, 4].map((n) => listLine(n)).join('\n');
    if (text.includes('/labels?')) return `${JSON.stringify({ name: 'type:bug', description: '' })}\n`;
    return '';
  };
  run({ ...dry, ISSUE_NUMBER: '' }, () => {
    setGhRunner(runner);
    collect(dir);
  });
  assert.deepEqual(JSON.parse(readFileSync(join(dir, 'candidates.json'), 'utf8')), { numbers: [3, 4] });
});

test('#307 (b): apply works on the numbers of prepare and never recomputes the newest-issues window', () => {
  // Issue 7 was a candidate; newer issues now fill the window that a recomputation would use.
  const result = applyManual({ numbers: [7], items: [decision(7)], listed: [90, 91, 92] });
  assert.equal(result.calls.some((args) => args.join(' ').includes('creator=')), false, 'no listing of the owner issues');
  assert.equal(labelWrites(result.calls).length, 1);
  assert.equal(result.actions.results[0].status, 'applied');
});

test('#307 (b): a request for an issue that was not in the list of prepare is refused', () => {
  const result = applyManual({ numbers: [7], items: [decision(8)] });
  assert.equal(labelWrites(result.calls).length, 0);
  assert.equal(result.actions.results[0].status, 'rejected');
});

test('#307 (b): the gates are read again at apply time: a candidate that closed since is refused', () => {
  const result = applyManual({ numbers: [7], items: [decision(7)], issues: { 7: issueJson(7, { state: 'closed' }) } });
  assert.equal(labelWrites(result.calls).length, 0);
  assert.equal(result.actions.results[0].status, 'rejected');
});

test('#307 (b): without the candidate list of prepare apply writes nothing and fails visibly', () => {
  const result = applyManual({ numbers: [7], items: [decision(7)], candidatesFile: false });
  assert.equal(labelWrites(result.calls).length, 0);
  assert.equal(result.exitCode, 1);
  assert.match(result.summary, /failed/);
});

test('#307 (c): a rejection shows in the step summary and as a count in the report', () => {
  const result = applyManual({ numbers: [7], items: [decision(7), decision(8)] });
  assert.equal(result.actions.counts.requested, 2);
  assert.equal(result.actions.counts.rejected, 1);
  assert.equal(result.actions.counts.applied, 1);
  assert.match(result.summary, /1 of 2 request\(s\) rejected/);
  assert.match(result.summary, /rejected #8/);
  assert.equal(result.exitCode ?? 0, 0, 'one applied request is not a failure');
});

test('#307 (c): a run in which every request was rejected does not look like a clean success', () => {
  const result = applyManual({ numbers: [7], items: [decision(8), decision(9)] });
  assert.equal(result.actions.counts.rejected, 2);
  assert.equal(result.exitCode, 1);
  assert.match(result.summary, /every request was rejected/i);
});

// Runs fn while collecting what the script prints, so the annotations (::error::, ::notice::) can be asserted.
function printed(fn) {
  const lines = [];
  const original = console.log;
  console.log = (...args) => lines.push(args.join(' '));
  try {
    fn();
  } finally {
    console.log = original;
  }
  return lines.join('\n');
}

test('#341: a single request for an issue that closed during the run ends green with a notice', () => {
  let result;
  const out = printed(() => {
    result = applyManual({ numbers: [7], items: [decision(7)], issues: { 7: issueJson(7, { state: 'closed' }) } });
  });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(labelWrites(result.calls).length, 0);
  assert.equal(result.actions.results[0].status, 'rejected');
  assert.match(result.summary, /#7/);
  assert.match(result.summary, /no longer/i);
  assert.match(out, /::notice::/);
  assert.doesNotMatch(out, /::error::/);
});

test('#341: a mixed run, one applied and one closed meanwhile, exits 0 with the rejection counted and listed', () => {
  const result = applyManual({ numbers: [7, 8], items: [decision(7), decision(8)], issues: { 8: issueJson(8, { state: 'closed' }) } });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(result.actions.counts.applied, 1);
  assert.equal(result.actions.counts.rejected, 1);
  assert.match(result.summary, /rejected #8/);
});

test('#341: closed meanwhile together with a request for a number that was never a candidate still fails', () => {
  const result = applyManual({ numbers: [7], items: [decision(7), decision(9)], issues: { 7: issueJson(7, { state: 'closed' }) } });
  assert.equal(result.exitCode, 1);
  assert.match(result.summary, /every request was rejected/i);
});

test('#341: two requests for the same issue that closed meanwhile still exit 1', () => {
  const result = applyManual({ numbers: [7], items: [decision(7), decision(7)], issues: { 7: issueJson(7, { state: 'closed' }) } });
  assert.equal(result.exitCode, 1);
  assert.match(result.summary, /second request for the same issue/);
});

test('#341: a closed-meanwhile request that names an invalid label still exits 1', () => {
  for (const over of [{ type_label: 'type:nonexistent' }, { type_label: 'type:epic' }, { type_label: 'priority:could' }, { type_label: 'type:bug', priority_label: 'bogus' }]) {
    let result;
    const out = printed(() => {
      result = applyManual({ numbers: [7], items: [decision(7, over)], issues: { 7: issueJson(7, { state: 'closed' }) } });
    });
    assert.equal(result.exitCode, 1, JSON.stringify(over));
    assert.match(out, /::error::/);
  }
});

test('#344: a single open candidate whose request names only invalid labels exits 1 with an error', () => {
  for (const over of [{ type_label: 'type:nonexistent' }, { type_label: 'type:epic' }, { type_label: 'agent-ready' }, { type_label: 'priority:could' }, { type_label: 'bogus', priority_label: 'effort:S' }]) {
    let result;
    const out = printed(() => {
      result = applyManual({ numbers: [7], items: [decision(7, over)] });
    });
    assert.equal(result.exitCode, 1, JSON.stringify(over));
    assert.equal(labelWrites(result.calls).length, 0);
    assert.equal(result.actions.results[0].status, 'rejected');
    assert.notEqual(result.actions.results[0].neutral, true);
    assert.match(result.actions.results[0].reason, /every label is invalid/);
    assert.match(result.summary, /refused: .*(type:nonexistent|type:epic|agent-ready|priority:could|bogus)/);
    assert.match(out, /::error::/);
  }
});

test('#344: partial acceptance stays applied, exit 0, with the invalid labels listed', () => {
  const result = applyManual({ numbers: [7], items: [decision(7, { type_label: 'type:bug', priority_label: 'bogus' })] });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(result.actions.results[0].status, 'applied');
  assert.equal(labelWrites(result.calls).length, 1);
  assert.match(result.summary, /refused: bogus/);
});

test('#344: a mixed run, one request applied and one all-invalid, exits 0 with the rejection counted', () => {
  const result = applyManual({ numbers: [7, 8], items: [decision(7), decision(8, { type_label: 'type:nonexistent' })] });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(result.actions.counts.applied, 1);
  assert.equal(result.actions.counts.rejected, 1);
  assert.match(result.summary, /rejected #8/);
});

test('#344: a request that names no label at all is not rejected: applied with nothing added, exit 0', () => {
  const result = applyManual({ numbers: [7], items: [decision(7, { type_label: '' })] });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(result.actions.results[0].status, 'applied');
  assert.equal(labelWrites(result.calls).length, 0);
  const [action] = decideTriage({ items: [request()], candidates: [candidate()], allowed, dryRun: true, detection: 'success' });
  assert.equal(action.status, 'dry-run');
});

test('#344: a dry run rejects an all-invalid request too', () => {
  const [action] = decideTriage({ items: [request({ type_label: 'type:nonexistent' })], candidates: [candidate()], allowed, dryRun: true, detection: 'success' });
  assert.equal(action.status, 'rejected');
});

test('#341: an unclean detection verdict fails even when the issue closed meanwhile', () => {
  const result = applyManual({ numbers: [7], items: [decision(7)], issues: { 7: issueJson(7, { state: 'closed' }) }, detection: 'warning' });
  assert.equal(result.exitCode, 1);
});

test('#307 (c): an unclean detection verdict also fails the job instead of passing as a quiet success', () => {
  const result = applyManual({ numbers: [7], items: [decision(7)], detection: 'warning' });
  assert.equal(result.actions.counts.rejected, 1);
  assert.equal(result.exitCode, 1);
});

test('#307 (c): a run without any request is not a failure', () => {
  const result = applyManual({ numbers: [7], items: [] });
  assert.equal(result.exitCode ?? 0, 0);
  assert.equal(result.actions.counts.requested, 0);
});

// ---- the Project write cap (issue 307, d) ----

// `count` owner issues that all miss their Project item; `failAdds` makes every add fail after the attempt.
function capGh({ count, failAdds = false, labels = ['priority:should'], items = [] }) {
  const base = fakeGh({ labels, items });
  const runner = (args) => {
    if (args.join(' ').includes('creator=')) {
      base.calls.push(args);
      return Array.from({ length: count }, (_, i) => listLine(i + 100, labels)).join('\n');
    }
    if (failAdds && queryOf(args).includes('addProjectV2ItemById')) {
      base.calls.push(args);
      throw new Error('add refused');
    }
    return base.runner(args);
  };
  return { calls: base.calls, runner };
}

// `spent`: undefined is the first pass; null a second pass whose first pass left no file; a number the attempts of the first.
function syncCapped(env, gh, spent) {
  const out = tempDir();
  let spentPath;
  if (spent !== undefined) {
    spentPath = join(out, 'before.json');
    if (spent !== null) writeFileSync(spentPath, JSON.stringify(typeof spent === 'object' ? spent : { writes: { attempts: spent } }));
  }
  run({ ...env, ISSUE_NUMBER: '' }, () => {
    setGhRunner(gh.runner);
    syncProject(out, spentPath);
  });
  return JSON.parse(readFileSync(join(out, 'project.json'), 'utf8'));
}

test('#307 (d): one pass never writes more than the per-run cap, and the rest is reported as deferred', () => {
  assert.equal(MAX_PROJECT_WRITES, 49, 'the same cap as the planning sync');
  const gh = capGh({ count: 60 });
  const project = syncCapped(live, gh);
  assert.equal(mutations(gh.calls).length, MAX_PROJECT_WRITES);
  assert.equal(project.writes.attempts, MAX_PROJECT_WRITES);
  assert.ok(project.writes.deferred > 0);
});

test('#307 (d): the second pass spends only what the first pass left', () => {
  const gh = capGh({ count: 60 });
  const project = syncCapped(live, gh, 47);
  assert.equal(mutations(gh.calls).length, 2);
  assert.equal(project.writes.attempts, 49, 'attempts include those of the first pass');
});

test('#307 (d): a first-pass result without a whole attempt count leaves the second pass no budget', () => {
  for (const spent of [{ writes: {} }, { writes: { attempts: 'x' } }, { writes: { attempts: 1.5 } }, { writes: { attempts: -1 } }, {}]) {
    const gh = capGh({ count: 5 });
    const project = syncCapped(live, gh, spent);
    assert.equal(mutations(gh.calls).length, 0, JSON.stringify(spent));
    assert.match(JSON.stringify(project), /first pass/);
  }
});

test('#307 (b): a malformed candidate list writes nothing and fails visibly', () => {
  for (const numbers of [[7, '8'], [7, 0], [7, 1.5], 'seven']) {
    const result = applyManual({ numbers, items: [decision(7)] });
    assert.equal(labelWrites(result.calls).length, 0, JSON.stringify(numbers));
    assert.equal(result.exitCode, 1);
    assert.match(result.summary, /malformed/);
  }
});

test('#307 (d): a second pass that cannot read the first pass writes nothing', () => {
  const gh = capGh({ count: 5 });
  const project = syncCapped(live, gh, null);
  assert.equal(mutations(gh.calls).length, 0);
  assert.match(JSON.stringify(project), /first pass/);
});

test('#307 (d): a failed attempt counts against the cap', () => {
  const gh = capGh({ count: 60, failAdds: true });
  const project = syncCapped(live, gh);
  assert.equal(mutations(gh.calls).length, MAX_PROJECT_WRITES);
  assert.equal(project.writes.attempts, MAX_PROJECT_WRITES);
});

test('#307 (d): a dry run counts the writes it would make, so it shows the cap', () => {
  const gh = capGh({ count: 60 });
  const project = syncCapped(dry, gh);
  assert.equal(mutations(gh.calls).length, 0);
  assert.equal(project.writes.attempts, MAX_PROJECT_WRITES);
  assert.ok(project.writes.deferred > 0);
});

// Issue 318: the budget runs out in the middle of a list of adds that each owe two field fills. Issue 100 spends the
// last two writes (its add and Priority); its Effort fill is held back. Issues 101 and 102 are held back whole: the add
// and the two fills they would owe. Each issue is flagged once, but the writes held back are counted one by one.
function mixedDeferred(env) {
  const gh = capGh({ count: 3, labels: ['priority:should', 'effort:M'] });
  return syncCapped(env, gh, 47);
}

test('#318: the deferred total counts every write held back, also the fills an unadded issue would owe', () => {
  const project = mixedDeferred(live);
  assert.equal(project.writes.attempts, MAX_PROJECT_WRITES);
  assert.equal(project.writes.deferred, 1 + 3 + 3);
  assert.equal(project.writes.attempts + project.writes.deferred, 47 + 3 * 3, 'spent plus held back is everything the run planned');
});

test('#318: the total of issues held back equals the per-item deferred flags', () => {
  const project = mixedDeferred(live);
  assert.deepEqual(project.results.filter((r) => r.deferred).map((r) => r.issue), [100, 101, 102]);
  assert.equal(project.writes.deferredIssues, project.results.filter((r) => r.deferred).length);
});

test('#318: an issue that exists in the Project and loses both its fills is two writes but one issue', () => {
  const item = { id: 'I9', content: { number: 100, repository: { nameWithOwner: 'o/r' } }, fieldValues: { nodes: [] } };
  const project = syncCapped(live, capGh({ count: 1, labels: ['priority:should', 'effort:M'], items: [item] }), 49);
  assert.deepEqual([project.writes.deferred, project.writes.deferredIssues], [2, 1]);
  assert.deepEqual(project.results.map((r) => [r.issue, r.deferred]), [[100, true]]);
});

test('#318: a dry run counts the same, and a pass that holds nothing back reports zero', () => {
  const dryRun = mixedDeferred(dry);
  assert.deepEqual([dryRun.writes.deferred, dryRun.writes.deferredIssues], [7, 3]);
  const none = syncCapped(live, capGh({ count: 3, labels: ['priority:should', 'effort:M'] }));
  assert.deepEqual([none.writes.deferred, none.writes.deferredIssues], [0, 0]);
});

test('#318: the step summary names writes and issues, matching the result file', () => {
  const gh = capGh({ count: 3, labels: ['priority:should', 'effort:M'] });
  const summary = join(tempDir(), 'summary.md');
  writeFileSync(summary, '');
  run({ ...live, ISSUE_NUMBER: '', GITHUB_STEP_SUMMARY: summary }, () => {
    setGhRunner(gh.runner);
    const out = tempDir();
    const spent = join(out, 'before.json');
    writeFileSync(spent, JSON.stringify({ writes: { attempts: 47 } }));
    syncProject(out, spent);
  });
  assert.match(readFileSync(summary, 'utf8'), /49 of 49 Project writes used in this run \(both passes\); 7 writes held back for 3 issues, they happen in the next run\./);
});

test('#307 (d): under the cap nothing is deferred', () => {
  const gh = capGh({ count: 3 });
  const project = syncCapped(live, gh);
  assert.equal(project.writes.deferred, 0);
  assert.equal(project.writes.attempts, 6);
});

test('#307: the safe-output job reads the candidate list of prepare and the Project result of the first pass', () => {
  const md = readFileSync(new URL('../../.github/workflows/issue-triage.md', import.meta.url), 'utf8');
  const decide = md.slice(md.indexOf('    issue-triage-decide:'));
  assert.match(decide, /download-artifact/);
  assert.match(decide, /apply --agent-output "\$GH_AW_AGENT_OUTPUT" --candidates /);
  assert.match(decide, /project --out "\$RUNNER_TEMP\/triage" --spent-from /);
});
