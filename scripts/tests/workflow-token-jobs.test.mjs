import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

// Static check for ADR-0018 (amendment, issue 301): the Project token is read only by the jobs that write to the
// Project, and the agent never sees it. It reads the compiled lock without a YAML parser: gh-aw writes each job as
// a two-space-indented key under `jobs:` and its properties at four spaces.

const TOKEN = 'GH_AW_PROJECT_GITHUB_TOKEN';
const ENVIRONMENT = 'project-planning';
const LOCK = new URL('../../.github/workflows/issue-triage.lock.yml', import.meta.url);

// Jobs that read the token.
const READERS = ['project', 'issue_triage_decide'];
// Jobs that reference the environment without reading the secret: gh-aw applies safe-outputs.environment to them.
const ENVIRONMENT_ONLY = ['conclusion', 'pre_activation', 'safe_outputs'];
// Jobs that run or judge the agent and must never see the token or the environment.
const NEVER = ['activation', 'agent', 'detection'];

function parseJobs(text) {
  const jobs = new Map();
  let current = null;
  let inJobs = false;
  for (const line of text.split(/\r?\n/)) {
    if (/^\S/.test(line)) {
      inJobs = line.trimEnd() === 'jobs:';
      current = null;
      continue;
    }
    if (!inJobs) continue;
    const header = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (header) {
      current = { name: header[1], environment: null, tokenLines: 0 };
      jobs.set(current.name, current);
      continue;
    }
    if (!current) continue;
    const env = /^ {4}environment:\s*(\S+)\s*$/.exec(line);
    if (env) current.environment = env[1];
    if (line.includes(TOKEN)) current.tokenLines += 1;
  }
  return jobs;
}

const lock = parseJobs(readFileSync(LOCK, 'utf8'));

test('the parser finds the jobs, their environment and their token reads', () => {
  const sample = [
    'name: x',
    'jobs:',
    '  agent:',
    '    runs-on: ubuntu',
    '  project:',
    '    environment: project-planning',
    '    steps:',
    `      - run: echo \${{ secrets.${TOKEN} }}`,
    'other:',
    '  agent2:',
  ].join('\n');
  const jobs = parseJobs(sample);
  assert.deepEqual([...jobs.keys()], ['agent', 'project']);
  assert.equal(jobs.get('project').environment, ENVIRONMENT);
  assert.equal(jobs.get('project').tokenLines, 1);
  assert.equal(jobs.get('agent').tokenLines, 0);
  assert.equal(jobs.get('agent').environment, null);
});

test('only the jobs that write to the Project read the token', () => {
  const readers = [...lock.values()].filter((job) => job.tokenLines > 0).map((job) => job.name);
  assert.deepEqual(readers.sort(), [...READERS].sort());
});

test('the jobs that read the token run in the project-planning environment', () => {
  for (const name of READERS) {
    assert.equal(lock.get(name)?.environment, ENVIRONMENT, `${name} must reference the environment`);
  }
});

test('the agent, activation and detection jobs have no environment and no token', () => {
  for (const name of NEVER) {
    const job = lock.get(name);
    assert.ok(job, `${name} job is missing from the lock`);
    assert.equal(job.environment, null, `${name} must not reference an environment`);
    assert.equal(job.tokenLines, 0, `${name} must not read the token`);
  }
});

test('exactly the expected set of jobs references the environment', () => {
  const inEnvironment = [...lock.values()].filter((job) => job.environment !== null);
  assert.ok(inEnvironment.every((job) => job.environment === ENVIRONMENT));
  assert.deepEqual(
    inEnvironment.map((job) => job.name).sort(),
    [...READERS, ...ENVIRONMENT_ONLY].sort(),
  );
});
