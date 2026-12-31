// Issue 948. Which Release runs scripts/cancel-waiting-releases.mjs cancels, and what its job in release.yml may do.

import assert from 'node:assert/strict';
import test from 'node:test';

import { APPROVAL_JOB, cancelWaitingReleases, WORKFLOW } from '../cancel-waiting-releases.mjs';
import { isComment, readWorkflow } from './read-workflow.mjs';

const sha = (n) => String(n).padStart(40, '0');
const ME = 50;
const ENV = { GITHUB_RUN_ID: String(1000 + ME), GITHUB_RUN_NUMBER: String(ME), GITHUB_SHA: sha(ME), VAR_DRY_RUN: 'false' };

const run = (number, more = {}) => ({
  id: 1000 + number,
  run_number: number,
  head_sha: sha(number),
  path: WORKFLOW,
  event: 'push',
  head_branch: 'main',
  status: 'waiting',
  head_commit: { message: `docs: change ${number} (#${number})` },
  ...more,
});
const pull = (number, more = {}) => ({
  head: { ref: `docs/${number}` },
  base: { ref: 'main' },
  labels: [],
  merged_at: '2026-12-31T10:00:00Z',
  merge_commit_sha: sha(number),
  ...more,
});
const done = (name) => ({ name, status: 'completed' });
const waitingAt = (name) => [done('release-authorization'), done('release-validation'), { name, status: 'waiting' }];

// A fake GitHub. `now`, `jobs`, `pulls` and `compare` replace the answer for one run number; an Error is thrown.
function fake({ runs = [], now = {}, jobs = {}, pulls = {}, compare = {}, cancel = {}, list } = {}) {
  const cancelled = [];
  const give = (value) => {
    if (value instanceof Error) throw value;
    return value;
  };
  const numberOf = (commit) => Number(commit);
  return {
    cancelled,
    waitingRuns: () => give(list ?? runs),
    run: (id) => give(now[id - 1000] ?? runs.find((one) => one.id === id)),
    jobs(id) {
      const value = give(jobs[id - 1000] ?? waitingAt(APPROVAL_JOB));
      return Array.isArray(value) ? { total_count: value.length, jobs: value } : value;
    },
    pulls: (commit) => give(pulls[numberOf(commit)] ?? [pull(numberOf(commit))]),
    compare: (older) => give(compare[numberOf(older)] ?? 'ahead'),
    cancel(id) {
      give(cancel[id - 1000]);
      cancelled.push(id - 1000);
    },
  };
}

function start(options, env = {}) {
  const api = fake(options);
  const lines = [];
  let summary = '';
  const { exitCode, results } = cancelWaitingReleases({
    env: { ...ENV, ...env },
    api,
    log: (line) => lines.push(line),
    writeSummary: (text) => (summary += text),
  });
  return { exitCode, results, cancelled: api.cancelled, text: lines.join('\n'), summary };
}

test('older runs that wait for release-please are cancelled, this run is not', () => {
  const { exitCode, cancelled, text, summary } = start({ runs: [run(ME), run(49), run(48)] });
  assert.equal(exitCode, 0);
  assert.deepEqual(cancelled, [49, 48]);
  assert.match(text, /Run 49, commit 0000000: cancelled/);
  assert.equal(summary.trim(), text.trim());
});

test('the run of a release merge stays, by its branch, by its label and by its title', () => {
  const byBranch = [pull(47, { head: { ref: 'release-please--branches--main' } })];
  const byLabel = [pull(48, { labels: [{ name: 'autorelease: pending' }] })];
  const byTitle = run(49, { head_commit: { message: 'chore(main): release 1.13.1 (#919)' } });
  const { cancelled, results } = start({ runs: [byTitle, run(48), run(47), run(46)], pulls: { 47: byBranch, 48: byLabel } });
  assert.deepEqual(cancelled, [46]);
  assert.deepEqual(results.filter(({ reason }) => reason === 'the run of a release merge').map(({ number }) => number), [49, 48, 47]);
});

test('a run that waits at a later approval, or that also works, stays', () => {
  const jobs = {
    49: waitingAt('release / sign'),
    48: waitingAt('release / publish'),
    47: [{ name: APPROVAL_JOB, status: 'waiting' }, { name: 'release-validation', status: 'in_progress' }],
    46: [done(APPROVAL_JOB)],
    45: { total_count: 120, jobs: waitingAt(APPROVAL_JOB) },
    44: { total_count: 1 },
    // Approved between the read of the run and the read of its jobs.
    43: [{ name: APPROVAL_JOB, status: 'queued' }],
    42: [{ name: APPROVAL_JOB, status: 'in_progress' }],
  };
  assert.deepEqual(start({ runs: [49, 48, 47, 46, 45, 44, 43, 42].map((n) => run(n)), jobs }).cancelled, []);
});

test('a run that was approved after the list was read stays', () => {
  for (const status of ['in_progress', 'queued', 'completed']) {
    assert.deepEqual(start({ runs: [run(49)], now: { 49: run(49, { status }) } }).cancelled, [], status);
  }
});

test('a run never cancels a newer one, or one whose commit is not older', () => {
  assert.deepEqual(start({ runs: [run(51), run(52)] }).cancelled, []);
  for (const status of ['behind', 'identical', 'diverged']) {
    assert.deepEqual(start({ runs: [run(49)], compare: { 49: status } }).cancelled, [], status);
  }
});

test('a run of another workflow, event or branch stays', () => {
  for (const more of [{ path: '.github/workflows/ci.yml' }, { event: 'workflow_dispatch' }, { head_branch: 'other' }]) {
    assert.deepEqual(start({ runs: [run(49, more)] }).cancelled, [], JSON.stringify(more));
  }
});

test('a commit that is not known as the merge of a pull request stays', () => {
  const unknown = [
    [],
    {},
    [pull(49, { merge_commit_sha: sha(1) })],
    [pull(49, { merged_at: null })],
    [pull(49, { base: { ref: 'other' } })],
    [pull(49, { head: null })],
  ];
  for (const pulls of unknown) {
    assert.deepEqual(start({ runs: [run(49)], pulls: { 49: pulls } }).cancelled, [], JSON.stringify(pulls));
  }
});

test('an error keeps that run, handles the others, prints no text of the error and does not fail the job', () => {
  const error = new Error('text from GitHub');
  for (const where of ['now', 'jobs', 'pulls', 'compare', 'cancel']) {
    const { exitCode, cancelled, text } = start({ runs: [run(49), run(48)], [where]: { 49: error } });
    assert.equal(exitCode, 0, where);
    assert.deepEqual(cancelled, [48], where);
    assert.match(text, /::warning::Release run 49 was left alone/, where);
    assert.doesNotMatch(text, /text from GitHub/, where);
  }
});

test('a list that cannot be read cancels nothing and does not fail the job', () => {
  for (const list of [new Error('text from GitHub'), {}]) {
    const { exitCode, cancelled, text } = start({ list });
    assert.equal(exitCode, 0);
    assert.deepEqual(cancelled, []);
    assert.match(text, /::warning::The waiting Release runs could not be read/);
  }
});

test('only the variable with exactly false is live; a dry run lists what it would cancel', () => {
  for (const value of [undefined, '', 'true', 'False', 'FALSE', '0', ' false']) {
    const { cancelled, text } = start({ runs: [run(49)] }, { VAR_DRY_RUN: value });
    assert.deepEqual(cancelled, [], String(value));
    assert.match(text, /dry run: .*\n\n- Run 49, commit 0000000: would be cancelled/, String(value));
  }
});

test('without a usable run id, number or commit nothing is read', () => {
  for (const key of ['GITHUB_RUN_ID', 'GITHUB_RUN_NUMBER', 'GITHUB_SHA']) {
    for (const value of [undefined, '', 'x']) {
      const { exitCode, cancelled } = start({ runs: [run(49)] }, { [key]: value });
      assert.equal(exitCode, 2, key);
      assert.deepEqual(cancelled, []);
    }
  }
});

const { jobs, text } = readWorkflow('release.yml');
const JOB = 'cancel-waiting-releases';

test('workflow: only this job may cancel runs, and it has no environment and no secret', () => {
  const job = jobs.get(JOB);
  assert.deepEqual(job.permissions, { actions: 'write', contents: 'read', 'pull-requests': 'read' });
  assert.equal(job.environment, undefined);
  const code = text.split('\n').filter((line) => !isComment(line));
  assert.equal(code.filter((line) => /actions: write/.test(line)).length, 1);
  const from = code.indexOf(`  ${JOB}:`);
  const lines = code.slice(from, code.findIndex((line, at) => at > from && /^ {2}[\w-]+:$/.test(line)));
  assert.doesNotMatch(lines.join('\n'), /secrets|environment:/);
});

test('workflow: it runs after the owner check, for a push, and no other job waits for it', () => {
  assert.equal(jobs.get(JOB).needs, 'release-authorization');
  assert.equal(jobs.get(JOB).if, "github.event_name == 'push'");
  for (const [id, job] of jobs) assert.doesNotMatch(job.needs ?? '', new RegExp(JOB), id);
});

test('workflow: the last step runs the script with the dry-run variable', () => {
  const step = jobs.get(JOB).steps.at(-1);
  assert.equal(step.run, 'node scripts/cancel-waiting-releases.mjs');
  assert.deepEqual(step.env, { GH_TOKEN: '${{ github.token }}', VAR_DRY_RUN: '${{ vars.RELEASE_RUN_CLEANUP_DRY_RUN }}' });
});

test('workflow: the job that waits for the approval still has the name the script looks for', () => {
  assert.ok(jobs.has(APPROVAL_JOB));
  assert.equal(jobs.get(APPROVAL_JOB).name, undefined);
  assert.equal(jobs.get(APPROVAL_JOB).environment, 'release');
});
