import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import { EVERY_JOB_FILES, GROUPS, decide, readChangedFiles } from '../ci-changes.mjs';

// Issue 501. `ci-changes.mjs` decides which CI job groups a change needs. This file also runs inside the `changes`
// job itself, before the decision step, so a broken mapping or a broken `ci.yml` shape cannot switch off the job
// that would have caught it.

const needed = (files, options) => {
  const { needed: groups } = decide(files, options);
  return GROUPS.filter((group) => groups[group]);
};

test('the groups are the three gated jobs', () => {
  assert.deepEqual([...GROUPS], ['backend', 'frontend', 'scripts']);
});

// [label, files, expected groups]
const decideRows = [
  ['docs only', ['docs/adr/0001-x.md', 'docs/design-system/README.md'], []],
  ['an empty readable list (the empty first commit of a draft) needs nothing', [], []],
  ['a backend source file', ['apps/backend/src/Web/Program.cs'], ['backend', 'scripts']],
  ['a backend test file', ['apps/backend/tests/Web.Tests/SecurityMiddlewareTests.cs'], ['backend']],
  ['the launcher is part of the solution', ['apps/launcher/src/Program.cs'], ['backend']],
  ['the solution file', ['SessionInsights.slnx'], ['backend']],
  ['Directory.Build.props', ['Directory.Build.props'], ['backend']],
  ['Directory.Packages.props', ['Directory.Packages.props'], ['backend']],
  ['the test summary script', ['scripts/write-test-summary.ps1'], ['backend', 'scripts']],
  ['the backend reads the update vectors', ['scripts/tests/update-version-vectors.json'], ['backend', 'scripts']],
  ['the launcher tests read the launcher vectors', ['scripts/tests/fixtures/launcher-vectors.json'], ['backend', 'scripts']],
  ['the launcher tests read the tray script', ['scripts/tray.ps1'], ['backend', 'scripts']],
  ['the launcher tests read the start script', ['scripts/start-session-insights.ps1'], ['backend', 'scripts']],
  ['a frontend source file', ['apps/frontend/src/App.tsx'], ['frontend']],
  ['the startup page is read by a scripts test', ['apps/frontend/public/starting.html'], ['frontend', 'scripts']],
  ['the root package.json', ['package.json'], ['frontend', 'scripts']],
  ['the lock file', ['pnpm-lock.yaml'], ['frontend', 'scripts']],
  ['pnpm-workspace.yaml is read by both installs', ['pnpm-workspace.yaml'], ['frontend', 'scripts']],
  ['the Node version', ['.node-version'], ['frontend', 'scripts']],
  ['the changelog is read by the frontend and by a scripts test', ['CHANGELOG.md'], ['frontend', 'scripts']],
  ['the metric definitions are read by the frontend tests', ['docs/metrics.md'], ['frontend']],
  ['the release manifest is read by the frontend and by a scripts test', ['.release-please-manifest.json'], ['frontend', 'scripts']],
  ['a script', ['scripts/update.ps1'], ['scripts']],
  ['a script test', ['scripts/tests/issue-triage.test.mjs'], ['scripts']],
  ['a workflow', ['.github/workflows/release.yml'], ['scripts']],
  ['dependabot configuration', ['.github/dependabot.yml'], ['scripts']],
  ['the README', ['README.md'], ['scripts']],
  ['release-please configuration', ['release-please-config.json'], ['scripts']],
  ['AGENTS.md is read by a scripts test', ['AGENTS.md'], ['scripts']],
  ['CONTRIBUTING.md is read by a scripts test', ['CONTRIBUTING.md'], ['scripts']],
  ['the third-party notices are read by release-readiness', ['THIRD-PARTY-NOTICES.md'], ['scripts']],
  ['global.json is read by the backend build and by release-readiness', ['global.json'], ['backend', 'scripts']],
  ['the statusline script is read by a scripts test', ['apps/backend/src/Web/claude-statusline.ps1'], ['backend', 'scripts']],
  ['readme-facts reads a checker source file', ['apps/backend/src/Infrastructure/Claude/ClaudeStatusLineChecker.cs'], ['backend', 'scripts']],
  ['readme-facts reads the skill analyzer', ['apps/backend/src/Infrastructure/Sessions/SkillAnalyzer.cs'], ['backend', 'scripts']],
  ['readme-facts reads the digest builder', ['apps/backend/src/Infrastructure/Reports/CopilotReportDigestBuilder.cs'], ['backend', 'scripts']],
  ['tray-toast reads the notification state file reader', ['apps/backend/src/Infrastructure/Notifications/WindowsNotificationStateFileReader.cs'], ['backend', 'scripts']],
  ['release-packaging reads the launcher project file', ['apps/launcher/src/SessionInsights.Open.csproj'], ['backend', 'scripts']],
  ['readme-facts reads Program.cs',['apps/backend/src/Web/Program.cs'], ['backend', 'scripts']],
  ['a release-please pull request', ['CHANGELOG.md', '.release-please-manifest.json', 'README.md'], ['frontend', 'scripts']],
  ['a backslash path is normalised', ['apps\\frontend\\src\\App.tsx'], ['frontend']],
  ['a ./ prefix is normalised', ['./apps/frontend/src/App.tsx'], ['frontend']],
  ['a lookalike path is not a match', ['apps/frontend-notes/readme.txt', 'docs/apps/backend/x.md'], []],
  ['two groups together', ['apps/frontend/src/App.tsx', 'apps/launcher/src/Program.cs'], ['backend', 'frontend']],
];

for (const [label, files, expected] of decideRows) {
  test(`decide: ${label}`, () => {
    assert.deepEqual(needed(files), expected);
  });
}

test('decide: the files every job needs run every job', () => {
  assert.deepEqual(
    [...EVERY_JOB_FILES].sort(),
    ['.editorconfig', '.gitattributes', '.github/workflows/ci.yml', 'scripts/ci-changes.mjs'],
  );
  for (const file of EVERY_JOB_FILES) {
    assert.deepEqual(needed([file]), [...GROUPS], file);
  }
  assert.deepEqual(needed(['docs/x.md', '.editorconfig']), [...GROUPS]);
});

test('decide: an unreadable list runs every job, whatever the files say', () => {
  assert.deepEqual(needed([], { unreadable: true }), [...GROUPS]);
  assert.deepEqual(needed(['docs/x.md'], { unreadable: true }), [...GROUPS]);
  assert.deepEqual(needed(null, { unreadable: true }), [...GROUPS]);
});

test('decide: names the rule that decided each group', () => {
  const { reasons } = decide(['apps/frontend/src/App.tsx', 'docs/x.md']);
  assert.match(reasons.frontend, /apps\/frontend\/src\/App\.tsx/);
  assert.match(reasons.backend, /no changed file/);
  assert.match(decide(['.editorconfig']).reasons.backend, /\.editorconfig/);
  assert.match(decide([], { unreadable: true }).reasons.scripts, /unreadable/);
});

// ---- the wrapper, with injected I/O ----

const ZEROS = '0'.repeat(40);
const BEFORE = 'a'.repeat(40);
const AFTER = 'b'.repeat(40);

const entries = (count, prefix = 'f') => Array.from({ length: count }, (_, index) => ({ filename: `${prefix}${index}.txt` }));

// A fake pull request files endpoint; `pages` is one array per page, an Error entry throws. Records every call.
function fakeApi(pages) {
  const api = { calls: [] };
  api.fetchPage = async (page) => {
    api.calls.push(page);
    const next = pages[page - 1] ?? [];
    if (next instanceof Error) throw next;
    return next;
  };
  return api;
}

const pullRequest = (changedFiles) => ({ pull_request: { number: 7, changed_files: changedFiles } });

test('wrapper: three pages of 100, 100 and 7 files read 207 files and stop after the short page', async () => {
  const api = fakeApi([entries(100, 'a'), entries(100, 'b'), entries(7, 'c')]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(207), fetchPage: api.fetchPage });
  assert.equal(result.source, 'api');
  assert.equal(result.files.length, 207);
  assert.deepEqual(api.calls, [1, 2, 3]);
});

test('wrapper: a full last page asks for one more page and stops on the empty one', async () => {
  const api = fakeApi([entries(100, 'a'), entries(100, 'b'), []]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(200), fetchPage: api.fetchPage });
  assert.equal(result.source, 'api');
  assert.equal(result.files.length, 200);
  assert.deepEqual(api.calls, [1, 2, 3]);
});

test('wrapper: an API error on page 2 is a fallback, never a half list and never an empty list', async () => {
  const api = fakeApi([entries(100, 'a'), new Error('HTTP 502')]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(150), fetchPage: api.fetchPage });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
  assert.match(result.reason, /HTTP 502/);
});

test('wrapper: an API error on page 1 is a fallback, not an empty list', async () => {
  const api = fakeApi([new Error('HTTP 403')]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(3), fetchPage: api.fetchPage });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
});

test('wrapper: a renamed file contributes both its old and its new path', async () => {
  const api = fakeApi([[{ filename: 'apps/frontend/new.ts', previous_filename: 'apps/backend/old.cs' }, { filename: 'a.md' }]]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(2), fetchPage: api.fetchPage });
  assert.equal(result.source, 'api');
  assert.deepEqual(result.files.sort(), ['a.md', 'apps/backend/old.cs', 'apps/frontend/new.ts']);
});

test('wrapper: a read count that differs from changed_files is a fallback', async () => {
  for (const changedFiles of [3, 5, undefined]) {
    const api = fakeApi([entries(4)]);
    const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(changedFiles), fetchPage: api.fetchPage });
    assert.equal(result.source, 'fallback', `changed_files ${changedFiles}`);
    assert.equal(result.files, null);
  }
});

test('wrapper: 3000 or more files is a fallback, as the endpoint stops there', async () => {
  const api = fakeApi(Array.from({ length: 30 }, (_, index) => entries(100, `p${index}-`)));
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(3000), fetchPage: api.fetchPage });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
  assert.match(result.reason, /3000/);
});

test('wrapper: an empty pull request is a readable empty list', async () => {
  const api = fakeApi([[]]);
  const result = await readChangedFiles({ event: 'pull_request', payload: pullRequest(0), fetchPage: api.fetchPage });
  assert.equal(result.source, 'api');
  assert.deepEqual(result.files, []);
  assert.deepEqual(api.calls, [1]);
});

test('wrapper: a pull request event without a pull request is a fallback', async () => {
  const api = fakeApi([[]]);
  const result = await readChangedFiles({ event: 'pull_request', payload: {}, fetchPage: api.fetchPage });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
});

test('wrapper: a push diffs before against after with git', async () => {
  const diffs = [];
  const gitDiff = async (before, after) => {
    diffs.push([before, after]);
    return 'apps/frontend/src/App.tsx\ndocs/x.md\n';
  };
  const result = await readChangedFiles({ event: 'push', payload: { before: BEFORE, after: AFTER }, gitDiff });
  assert.equal(result.source, 'git');
  assert.deepEqual(result.files, ['apps/frontend/src/App.tsx', 'docs/x.md']);
  assert.deepEqual(diffs, [[BEFORE, AFTER]]);
});

test('wrapper: a push whose diff is empty is a readable empty list', async () => {
  const result = await readChangedFiles({ event: 'push', payload: { before: BEFORE, after: AFTER }, gitDiff: async () => '' });
  assert.equal(result.source, 'git');
  assert.deepEqual(result.files, []);
});

test('wrapper: a push with an all-zero before is a fallback and never runs git', async () => {
  let called = false;
  const gitDiff = async () => {
    called = true;
    return '';
  };
  const result = await readChangedFiles({ event: 'push', payload: { before: ZEROS, after: AFTER }, gitDiff });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
  assert.equal(called, false);
});

test('wrapper: a push with a missing or malformed before or after is a fallback', async () => {
  const gitDiff = async () => 'x.md\n';
  for (const payload of [{}, { before: BEFORE }, { after: AFTER }, { before: 'main', after: AFTER }, { before: BEFORE, after: '--help' }]) {
    const result = await readChangedFiles({ event: 'push', payload, gitDiff });
    assert.equal(result.source, 'fallback', JSON.stringify(payload));
    assert.equal(result.files, null);
  }
});

test('wrapper: a push whose git diff fails is a fallback', async () => {
  const gitDiff = async () => {
    throw new Error('git exited with status 128');
  };
  const result = await readChangedFiles({ event: 'push', payload: { before: BEFORE, after: AFTER }, gitDiff });
  assert.equal(result.source, 'fallback');
  assert.equal(result.files, null);
  assert.match(result.reason, /status 128/);
});

test('wrapper: workflow_dispatch and an unknown event are a fallback that runs everything', async () => {
  for (const event of ['workflow_dispatch', 'merge_group', 'schedule', undefined]) {
    const result = await readChangedFiles({ event, payload: {}, fetchPage: fakeApi([[]]).fetchPage, gitDiff: async () => '' });
    assert.equal(result.source, 'fallback', String(event));
    assert.equal(result.files, null);
    assert.match(result.reason, /event/);
  }
});

test('wrapper and decide together: a failed read runs every job, an empty read runs none', async () => {
  const failed = await readChangedFiles({ event: 'push', payload: { before: ZEROS, after: AFTER } });
  assert.deepEqual(needed(failed.files, { unreadable: failed.files === null }), [...GROUPS]);
  const empty = await readChangedFiles({ event: 'push', payload: { before: BEFORE, after: AFTER }, gitDiff: async () => '' });
  assert.deepEqual(needed(empty.files, { unreadable: empty.files === null }), []);
});

// ---- the shape of ci.yml ----

// Reads ci.yml without a YAML parser, as workflow-token-jobs.test.mjs does for the compiled lock: a job is a
// two-space-indented key under `jobs:`, its properties sit at four spaces, its steps start with `- ` at six.
const CI = new URL('../../.github/workflows/ci.yml', import.meta.url);

function parseWorkflow(text) {
  const onLines = [];
  const jobs = new Map();
  let section = null;
  let current = null;
  for (const line of text.split(/\r?\n/)) {
    if (/^[^\s#]/.test(line)) {
      section = line.split(':')[0];
      current = null;
      continue;
    }
    if (section === 'on') onLines.push(line);
    if (section !== 'jobs') continue;
    const header = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (header) {
      current = { id: header[1], lines: [] };
      jobs.set(current.id, current);
      continue;
    }
    if (current) current.lines.push(line);
  }
  for (const job of jobs.values()) {
    job.keys = new Map();
    job.outputs = new Map();
    job.steps = [];
    let block = null;
    let inOutputs = false;
    for (const line of job.lines) {
      const key = /^ {4}([A-Za-z0-9_-]+):(.*)$/.exec(line);
      if (key) {
        job.keys.set(key[1], key[2].trim());
        inOutputs = key[1] === 'outputs';
        block = null;
        continue;
      }
      const output = /^ {6}([A-Za-z0-9_-]+):\s*(.*)$/.exec(line);
      if (inOutputs && output) {
        job.outputs.set(output[1], output[2].trim());
        continue;
      }
      if (/^ {6}- /.test(line)) {
        block = { text: [] };
        job.steps.push(block);
      }
      if (block) block.text.push(line);
    }
    for (const step of job.steps) {
      const text = step.text.join('\n');
      step.id = /^ {6}(?:- |  )id:\s*(\S+)\s*$/m.exec(text)?.[1] ?? null;
      step.run = /^ {6}(?:- |  )run:\s*(.+)$/m.exec(text)?.[1].trim() ?? null;
      step.condition = /^ {6}(?:- |  )if:/m.test(text);
      step.continueOnError = /^ {6}(?:- |  )continue-on-error:/m.test(text);
    }
  }
  return { onLines, jobs };
}

const workflow = parseWorkflow(readFileSync(CI, 'utf8'));
const GATED = GROUPS;

test('ci.yml: the job ids are exactly changes and the gated jobs', () => {
  assert.deepEqual([...workflow.jobs.keys()].sort(), ['changes', ...GATED].sort());
});

test('ci.yml: nothing on changes can skip it, and no job has a name that would change its check', () => {
  const changes = workflow.jobs.get('changes');
  for (const key of ['if', 'needs', 'continue-on-error']) {
    assert.equal(changes.keys.has(key), false, `changes has ${key}`);
  }
  for (const job of workflow.jobs.values()) {
    assert.equal(job.keys.has('name'), false, `${job.id} has a name`);
  }
});

test('ci.yml: no step of changes can be skipped or can fail without failing the job', () => {
  const changes = workflow.jobs.get('changes');
  assert.ok(changes.steps.length >= 4, 'the steps of changes were read');
  for (const step of changes.steps) {
    const label = step.run ?? step.text[0].trim();
    assert.equal(step.condition, false, `the step ${label} has an if`);
    assert.equal(step.continueOnError, false, `the step ${label} has continue-on-error`);
  }
});

test('ci.yml: changes outputs are exactly the groups, each wired to the step that runs the script', () => {
  const changes = workflow.jobs.get('changes');
  assert.deepEqual([...changes.outputs.keys()].sort(), [...GROUPS].sort());
  const decisions = changes.steps.filter((step) => /^node scripts\/ci-changes\.mjs$/.test(step.run ?? ''));
  assert.equal(decisions.length, 1, 'one step runs the script');
  assert.ok(decisions[0].id, 'the decision step has an id');
  for (const group of GROUPS) {
    assert.equal(changes.outputs.get(group), `\${{ steps.${decisions[0].id}.outputs.${group} }}`, group);
  }
});

test('ci.yml: the decision step gets the token and runs after the test of the mapping', () => {
  const changes = workflow.jobs.get('changes');
  const runs = changes.steps.map((step) => step.run);
  const testIndex = runs.indexOf('node --test scripts/tests/ci-changes.test.mjs');
  const decisionIndex = runs.indexOf('node scripts/ci-changes.mjs');
  assert.ok(testIndex >= 0, 'changes runs ci-changes.test.mjs');
  assert.ok(decisionIndex > testIndex, 'the decision step comes after the test');
  const decision = changes.steps[decisionIndex].text.join('\n');
  assert.match(decision, /GITHUB_TOKEN: \$\{\{ github\.token \}\}/);
});

test('ci.yml: every gated job needs changes and has exactly the if of its own group', () => {
  for (const id of GATED) {
    const job = workflow.jobs.get(id);
    assert.equal(job.keys.get('needs'), 'changes', `${id} needs`);
    assert.equal(job.keys.get('if'), `needs.changes.outputs.${id} == 'true'`, `${id} if`);
  }
});

test('ci.yml: no paths or paths-ignore filter on a trigger', () => {
  assert.ok(workflow.onLines.length > 0, 'the on: block was read');
  assert.equal(workflow.onLines.some((line) => /^\s*paths(-ignore)?:/.test(line)), false);
});

test('ci.yml: every script the changes job runs is a file that runs every job', () => {
  const changes = workflow.jobs.get('changes');
  const scriptsRun = changes.steps
    .map((step) => step.run)
    .filter(Boolean)
    .flatMap((run) => run.split(/\s+/))
    .filter((word) => /^scripts\/[\w./-]+$/.test(word));
  assert.ok(scriptsRun.length > 0);
  // The tests of the mapping are in the scripts group, which the changes job runs on every run anyway.
  const allowed = new Set([...EVERY_JOB_FILES, 'scripts/tests/ci-changes.test.mjs']);
  for (const file of scriptsRun) assert.ok(allowed.has(file), `${file} is run by changes but does not run every job`);
});

test('ci.yml: the parser reads a sample the way the assertions above rely on', () => {
  const sample = [
    'on:',
    '  push:',
    '    paths: [x]',
    'jobs:',
    '  changes:',
    '    name: x',
    '    outputs:',
    '      backend: ${{ steps.d.outputs.backend }}',
    '    steps:',
    '      - uses: a/b@1',
    '      - id: d',
    "        if: github.event_name == 'push'",
    '        continue-on-error: true',
    '        run: node scripts/ci-changes.mjs',
    '      - if: always()',
    '        run: echo x',
    '      - run: echo y',
  ].join('\n');
  const parsed = parseWorkflow(sample);
  const job = parsed.jobs.get('changes');
  assert.equal(job.keys.get('name'), 'x');
  assert.equal(job.outputs.get('backend'), '${{ steps.d.outputs.backend }}');
  assert.equal(job.steps.length, 4);
  assert.equal(job.steps[1].id, 'd');
  assert.equal(job.steps[1].run, 'node scripts/ci-changes.mjs');
  assert.deepEqual(job.steps.map((step) => step.condition), [false, true, true, false]);
  assert.deepEqual(job.steps.map((step) => step.continueOnError), [false, true, false, false]);
  assert.equal(parsed.onLines.some((line) => /^\s*paths(-ignore)?:/.test(line)), true);
});
