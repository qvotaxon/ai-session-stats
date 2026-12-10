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

// Any `environment:` key at job level counts as a reference. Its value is the plain scalar (a trailing comment is
// dropped) or the `name:` line of the mapping form. Any other shape, such as an expression, gets UNKNOWN, which
// matches no allowed environment, so the checks below fail closed.
const UNKNOWN = '<unrecognised environment>';
const plainName = (raw) => {
  const value = raw.replace(/\s+#.*$/, '').trim();
  return /^[A-Za-z0-9_-]+$/.test(value) ? value : UNKNOWN;
};

function parseJobs(text) {
  const jobs = new Map();
  let current = null;
  let inJobs = false;
  let inEnvironmentMapping = false;
  for (const line of text.split(/\r?\n/)) {
    // A key at column 0 starts a new top-level section; a comment or blank line does not end `jobs:`.
    if (/^[^\s#]/.test(line)) {
      inJobs = line.trimEnd() === 'jobs:';
      current = null;
      inEnvironmentMapping = false;
      continue;
    }
    if (!inJobs) continue;
    const header = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (header) {
      current = { name: header[1], environment: null, tokenLines: 0 };
      jobs.set(current.name, current);
      inEnvironmentMapping = false;
      continue;
    }
    if (!current) continue;
    const env = /^ {4}environment:(.*)$/.exec(line);
    if (env) {
      const rest = env[1].replace(/\s+#.*$/, '').trim();
      current.environment = rest === '' ? UNKNOWN : plainName(rest);
      inEnvironmentMapping = rest === '';
    } else if (/^ {4}\S/.test(line)) {
      inEnvironmentMapping = false;
    } else if (inEnvironmentMapping) {
      const name = /^ {6}name:(.*)$/.exec(line);
      if (name) current.environment = plainName(name[1]);
    }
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

test('the parser reads every spelling of an environment and fails closed on the rest', () => {
  const job = (...lines) => parseJobs(['jobs:', '  a:', ...lines, '  b:', '    runs-on: x'].join('\n')).get('a').environment;
  assert.equal(job('    environment: project-planning'), ENVIRONMENT);
  assert.equal(job('    environment: project-planning # note'), ENVIRONMENT);
  assert.equal(job('    environment:', '      name: project-planning'), ENVIRONMENT);
  assert.equal(job('    environment:', '      name: project-planning # note', '      url: https://x'), ENVIRONMENT);
  assert.equal(job('    environment: ${{ vars.E }}'), UNKNOWN);
  assert.equal(job('    environment:', '      name: ${{ vars.E }}'), UNKNOWN);
  assert.equal(job('    environment:', '      url: https://x'), UNKNOWN);
  assert.equal(job('    runs-on: x'), null);
});

test('a comment at column 0 does not end the jobs scan', () => {
  const jobs = parseJobs(['jobs:', '  a:', '    runs-on: x', '# note', '  b:', '    environment: e'].join('\n'));
  assert.deepEqual([...jobs.keys()], ['a', 'b']);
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

// ADR-0018 (issue 391): gh-aw 1.4 gives the compiler-managed activation and conclusion jobs `id-token: write`,
// and no other job; the owner accepted that (the ADR amendment is tracked in issue 389). Where it appears is
// listed per job, so a later gh-aw version that spreads it fails here. A line outside `jobs:` (a workflow-level
// permission, in block or flow form) is reported as TOP_LEVEL.
const ID_TOKEN_JOBS = ['activation', 'conclusion'];
const TOP_LEVEL = '<workflow level>';
const WORKFLOWS = ['issue-triage', 'issue-housekeeping', 'issue-external-blockers'];

function idTokenWriters(text) {
  const writers = [];
  let inJobs = false;
  let current = TOP_LEVEL;
  for (const line of text.split(/\r?\n/)) {
    if (/^[^\s#]/.test(line)) {
      inJobs = line.trimEnd() === 'jobs:';
      current = TOP_LEVEL;
    } else {
      const header = inJobs ? /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line) : null;
      if (header) current = header[1];
    }
    // Not inside a comment. The flow form `permissions: { id-token: write }` and `permissions: write-all` count
    // too, also on a line at column 0 (a workflow-level permission).
    if (/^[^#]*(\bid-token:\s*["']?write\b|\bpermissions:\s*["']?write-all\b)/.test(line)) writers.push(current);
  }
  return writers;
}

test('the id-token parser reports the job of each id-token write', () => {
  const sample = [
    'permissions:',
    '  id-token: write',
    'jobs:',
    '  activation:',
    '    permissions:',
    '      id-token: write # note',
    '  agent:',
    '    permissions:',
    '      id-token: none',
    '  detection:',
    '    permissions:',
    '      id-token: write',
    '  safe_outputs:',
    "    permissions: { contents: read, id-token: 'write' }",
    '  other:',
    '    permissions:',
    '      # id-token: write',
    '      id-token: read',
    '  all:',
    '    permissions: write-all',
    'permissions: { id-token: write }',
  ].join('\n');
  assert.deepEqual(idTokenWriters(sample), [TOP_LEVEL, 'activation', 'detection', 'safe_outputs', 'all', TOP_LEVEL]);
});

for (const name of WORKFLOWS) {
  test(`${name}: id-token write is on the activation and conclusion jobs only`, () => {
    const text = readFileSync(new URL(`../../.github/workflows/${name}.lock.yml`, import.meta.url), 'utf8');
    assert.deepEqual(idTokenWriters(text).sort(), [...ID_TOKEN_JOBS].sort());
  });
}
