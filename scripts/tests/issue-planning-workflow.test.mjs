// Static checks of .github/workflows/issue-planning.yml. The file is read as text (no YAML package) and its shape is
// pinned: who may hold the Project token, which triggers exist, which files are uploaded. A change that moves one of
// these has to change this test too, and is therefore visible in review.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = (...parts) => readFileSync(join(root, ...parts), 'utf8');
const WORKFLOW = read('.github', 'workflows', 'issue-planning.yml');
// Comments are documentation, not configuration.
// The CI runner checks files out with CRLF on Windows.
const lines = WORKFLOW.split(/\r?\n/).filter((line) => line.trim() !== '' && !/^\s*#/.test(line));
const TOKEN = 'GH_AW_PROJECT_GITHUB_TOKEN';

function topBlock(name) {
  const start = lines.findIndex((line) => line === `${name}:`);
  assert.ok(start >= 0, `${name}: exists`);
  const end = lines.findIndex((line, index) => index > start && /^\S/.test(line));
  return lines.slice(start + 1, end === -1 ? undefined : end);
}
function jobBlock(name) {
  const jobs = topBlock('jobs');
  const start = jobs.findIndex((line) => line === `  ${name}:`);
  assert.ok(start >= 0, `job ${name} exists`);
  const end = jobs.findIndex((line, index) => index > start && /^ {2}\S/.test(line));
  return jobs.slice(start + 1, end === -1 ? undefined : end);
}
function stepsOf(job) {
  const start = job.findIndex((line) => line === '    steps:');
  const steps = [];
  for (const line of job.slice(start + 1)) {
    if (line.startsWith('      - ')) steps.push([line]);
    else steps.at(-1).push(line);
  }
  return steps;
}
const stepId = (step) => step.map((line) => /^ {8}id: (.+)$/.exec(line)?.[1]).find(Boolean);
const stepById = (job, id) => stepsOf(jobBlock(job)).find((step) => stepId(step) === id);
// The `env:` entries of a step, key to value.
function stepEnv(step) {
  const start = step.findIndex((line) => line === '        env:');
  if (start === -1) return {};
  const env = {};
  for (const line of step.slice(start + 1)) {
    const match = /^ {10}([A-Z_]+): (.*)$/.exec(line);
    if (!match) break;
    env[match[1]] = match[2];
  }
  return env;
}
const scriptSteps = () => ['collect', 'project'].flatMap((job) => stepsOf(jobBlock(job))).filter((step) => step.some((line) => line.includes('node scripts/issue-planning.mjs')));
const DRY_RUN_ENV = { EVENT_NAME: '${{ github.event_name }}', INPUT_DRY_RUN: '${{ inputs.dry_run }}', VAR_DRY_RUN: '${{ vars.WEEKLY_PLANNING_DRY_RUN }}' };

test('triggers: exactly schedule and workflow_dispatch, cron Monday 06:00 UTC, dry_run is a boolean defaulting to true', () => {
  const on = topBlock('on');
  assert.deepEqual(on.filter((line) => /^ {2}\S/.test(line)), ['  schedule:', '  workflow_dispatch:']);
  assert.deepEqual(on.filter((line) => line.includes('cron:')), ["    - cron: '0 6 * * 1'"]);
  const input = on.slice(on.indexOf('      dry_run:'));
  assert.ok(input.includes('        type: boolean'));
  assert.ok(input.includes('        default: true'));
});

test('jobs: collect and project, each with exactly its condition, and no write permission anywhere', () => {
  assert.deepEqual(topBlock('jobs').filter((line) => /^ {2}\S/.test(line)), ['  collect:', '  project:']);
  assert.deepEqual(jobBlock('collect').filter((line) => line.startsWith('    if:')), ["    if: github.event_name == 'workflow_dispatch' || vars.ISSUE_MANAGEMENT_ENABLED == 'true'"]);
  assert.deepEqual(jobBlock('project').filter((line) => line.startsWith('    if:')), [
    "    if: (github.event_name == 'workflow_dispatch' || vars.ISSUE_MANAGEMENT_ENABLED == 'true') && github.ref == 'refs/heads/main'",
  ]);
  assert.equal(lines.filter((line) => /:\s*write\b/.test(line)).length, 0);
  assert.deepEqual(topBlock('permissions'), ['  contents: read']);
  assert.deepEqual(topBlock('concurrency'), ['  group: issue-planning', '  cancel-in-progress: false']);
});

test('every action is pinned to a 40-hex SHA, and every checkout is sparse, without credentials', () => {
  const uses = lines.filter((line) => /^\s*(- )?uses:/.test(line));
  assert.ok(uses.length >= 6);
  for (const line of uses) assert.match(line, /uses: [\w./-]+@[0-9a-f]{40} # v\d/);
  for (const job of ['collect', 'project']) {
    const checkout = stepsOf(jobBlock(job)).find((step) => step[0].includes('actions/checkout@'));
    assert.ok(checkout.includes('          persist-credentials: false'), job);
    assert.ok(checkout.includes('          sparse-checkout: scripts'), job);
  }
  assert.equal(lines.filter((line) => line.includes('sparse-checkout-cone-mode')).length, 0);
});

test('the Project token appears exactly twice, in the step env of sync and status in job project, and nowhere else', () => {
  assert.equal(lines.filter((line) => line.includes(TOKEN)).length, 2);
  assert.equal(jobBlock('collect').filter((line) => line.includes(TOKEN) || line.includes('secrets.') || line.includes('environment:')).length, 0);
  const project = jobBlock('project');
  assert.equal(project.filter((line) => line === '    env:').length, 0, 'no job-level env in project');
  for (const id of ['sync', 'status']) {
    const step = stepById('project', id);
    assert.equal(stepEnv(step).GH_PROJECT_TOKEN, `\${{ secrets.${TOKEN} }}`, id);
    assert.equal(step.filter((line) => line.includes(TOKEN)).length, 1, id);
  }
  assert.equal(project.filter((line) => line.includes(TOKEN)).length, 2);
  assert.deepEqual(project.filter((line) => line.startsWith('    environment:')), ['    environment: project-planning']);
  assert.equal(lines.filter((line) => line.includes('environment:')).length, 1);
});

test('the sync and status steps pass the same four settings, and no issue number', () => {
  for (const id of ['sync', 'status']) {
    const env = stepEnv(stepById('project', id));
    assert.equal(env.REPO_OWNER, '${{ github.repository_owner }}', id);
    assert.equal(env.PROJECT_NUMBER, '"2"', id);
    assert.equal(env.GH_TOKEN, '${{ github.token }}', id);
    assert.ok(env.GH_PROJECT_TOKEN, id);
    assert.equal('ISSUE_NUMBER' in env, false, id);
  }
});

test('#315 the sync step runs before the status step in the same job, and no third step holds the Project token', () => {
  const steps = stepsOf(jobBlock('project'));
  const at = (id) => steps.findIndex((step) => stepId(step) === id);
  assert.ok(at('sync') >= 0 && at('sync') < at('status'));
  assert.equal(lines.filter((line) => line.includes('issue-planning.mjs sync')).length, 1, 'the check is part of the sync command, not a step of its own');
  assert.equal(lines.filter((line) => line.includes(TOKEN)).length, 2);
});

test('every script step passes EVENT_NAME, INPUT_DRY_RUN and WEEKLY_PLANNING_DRY_RUN, and the old variable name exists nowhere', () => {
  const steps = scriptSteps();
  assert.equal(steps.length, 3);
  for (const step of steps) {
    const env = stepEnv(step);
    for (const [key, value] of Object.entries(DRY_RUN_ENV)) assert.equal(env[key], value, `${stepId(step)} ${key}`);
  }
  const old = ['ISSUE_PLANNING', 'DRY_RUN'].join('_');
  for (const text of [WORKFLOW, read('scripts', 'issue-planning.mjs'), read('scripts', 'tests', 'issue-planning.test.mjs')]) assert.equal(text.includes(old), false);
  assert.equal(WORKFLOW.includes('issue-triage.mjs'), false, 'triage is not invoked');
});

test('status runs unless cancelled, continue-on-error is only on sync, and the last step fails visibly', () => {
  assert.ok(stepById('project', 'status').includes('        if: ${{ !cancelled() }}'));
  const withContinue = lines.filter((line) => line.includes('continue-on-error'));
  assert.deepEqual(withContinue, ['        continue-on-error: true']);
  assert.ok(stepById('project', 'sync').includes('        continue-on-error: true'));
  const steps = stepsOf(jobBlock('project'));
  const fail = steps.at(-1);
  const condition = fail.find((line) => line.startsWith('        if:'));
  assert.match(condition, /^ {8}if: always\(\) && \(.*steps\.sync\.outcome == 'failure'.*steps\.status\.outcome == 'failure'.*\)$/);
  assert.ok(fail.some((line) => line.includes('exit 1')));
  assert.ok(steps.indexOf(fail) > steps.indexOf(stepById('project', 'status')));
});

test('the artifact upload names exactly report.md and writes.json, with always() and 3 days of retention', () => {
  const upload = stepsOf(jobBlock('project')).find((step) => step[0].includes('actions/upload-artifact@'));
  assert.ok(upload.includes('        if: always()'));
  const at = upload.indexOf('          path: |');
  // The whole block: every line of the `path:` value, up to the next key, and nothing else.
  const rest = upload.slice(at + 1);
  const end = rest.findIndex((line) => !line.startsWith('            '));
  const paths = rest.slice(0, end === -1 ? undefined : end);
  assert.deepEqual(paths, ['            ${{ runner.temp }}/planning/report.md', '            ${{ runner.temp }}/planning/writes.json']);
  assert.equal(rest[paths.length], '          retention-days: 3', 'the line after the last path is the retention');
  assert.equal(upload.filter((line) => line.includes('path:')).length, 1);
  assert.equal(upload.some((line) => line.includes('sync-items.json') || line.includes('model.json')), false);
  const collected = stepsOf(jobBlock('collect')).find((step) => step[0].includes('actions/upload-artifact@'));
  assert.ok(collected.includes('          path: ${{ runner.temp }}/planning/model.json'));
  assert.ok(collected.includes('          retention-days: 1'));
});

test('ci.yml runs the planning tests and this workflow test', () => {
  const ci = read('.github', 'workflows', 'ci.yml');
  assert.match(ci, /node --test scripts\/tests\/issue-planning\.test\.mjs scripts\/tests\/issue-planning-workflow\.test\.mjs/);
});
