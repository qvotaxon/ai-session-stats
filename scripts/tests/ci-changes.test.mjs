import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { EVERY_JOB_FILES, GROUPS, decide, readChangedFiles } from '../ci-changes.mjs';

// Issue 501. `ci-changes.mjs` decides which CI job groups a change needs. This file also runs inside the `changes`
// job itself, before the decision step, so a broken mapping or a broken `ci.yml` shape cannot switch off the job
// that would have caught it.

const needed = (files, options) => {
  const { needed: groups } = decide(files, options);
  return GROUPS.filter((group) => groups[group]);
};

test('the groups are the four gated jobs', () => {
  assert.deepEqual([...GROUPS], ['backend', 'frontend', 'scripts', 'automation', 'statusline-package-proof']);
});

// [label, files, expected groups]
const decideRows = [
  ['docs only', ['docs/adr/0001-x.md', 'docs/design-system/README.md'], []],
  ['an empty readable list (the empty first commit of a draft) needs nothing', [], []],
  ['a backend source file that no Node test reads', ['apps/backend/src/Web/Startup.cs'], ['backend']],
  ['a backend test file', ['apps/backend/tests/Web.Tests/SecurityMiddlewareTests.cs'], ['backend']],
  ['the launcher is part of the solution', ['apps/launcher/src/Program.cs'], ['backend']],
  ['the shared desktop library is part of the solution', ['apps/desktop/src/Native.cs'], ['backend']],
  ['the shared desktop library tests', ['apps/desktop/tests/DllSearchPathTests.cs'], ['backend']],
  ['the solution file', ['SessionInsights.slnx'], ['backend']],
  ['Directory.Build.props is read by every build, so by the packaging proof too', ['Directory.Build.props'], ['backend', 'statusline-package-proof']],
  ['Directory.Packages.props is read by every build, so by the packaging proof too', ['Directory.Packages.props'], ['backend', 'statusline-package-proof']],
  ['the test summary script', ['scripts/write-test-summary.ps1'], ['backend', 'scripts']],
  ['the backend reads the update vectors', ['scripts/tests/update-version-vectors.json'], ['backend', 'scripts']],
  ['the launcher tests read the launcher vectors', ['scripts/tests/fixtures/launcher-vectors.json'], ['backend', 'scripts']],
  ['the status line vectors are read by the PowerShell status line test and the status line executable tests', ['scripts/tests/fixtures/statusline-vectors.json'], ['backend', 'scripts']],
  ['the launcher tests read the tray script', ['scripts/tray.ps1'], ['backend', 'scripts']],
  ['the app executable is part of the solution', ['apps/app/src/Verbs.cs'], ['backend']],
  ['the app executable tests', ['apps/app/tests/VerbTests.cs'], ['backend']],
  ['the startup page test reads the wait constant in the start path, so frontend runs too', ['apps/app/src/StartPath.cs'], ['backend', 'frontend']],
  ['the release packaging test reads the app project file', ['apps/app/src/SessionInsights.App.csproj'], ['backend', 'scripts']],
  ['the bill-of-materials guard reads the shared library project file', ['apps/desktop/src/SessionInsights.Desktop.csproj'], ['backend', 'scripts']],
  ['the bill-of-materials guard reads the shared library lock file', ['apps/desktop/src/packages.lock.json'], ['backend', 'scripts']],
  ['the bill-of-materials guard reads the app executable lock file', ['apps/app/src/packages.lock.json'], ['backend', 'scripts']],
  ['the status line executable source is part of the solution and of the packaging proof', ['apps/statusline/src/HookHost.cs'], ['backend', 'statusline-package-proof']],
  ['the status line executable tests are a backend file only: the packaging proof publishes the source', ['apps/statusline/tests/VectorTests.cs'], ['backend']],
  ['the release packaging test reads the status line project file', ['apps/statusline/src/SessionInsights.StatusLine.csproj'], ['backend', 'scripts', 'statusline-package-proof']],
  ['the bill-of-materials guard reads the status line executable lock file', ['apps/statusline/src/packages.lock.json'], ['backend', 'scripts', 'statusline-package-proof']],
  ['the status line executable test lock file is a backend file only', ['apps/statusline/tests/packages.lock.json'], ['backend']],
  ['the server project file holds the stamp target, so the packaging proof runs', ['apps/backend/src/Web/SessionInsights.Web.csproj'], ['backend', 'statusline-package-proof']],
  ['the server lock file is restored by the packaging proof', ['apps/backend/src/Web/packages.lock.json'], ['backend', 'statusline-package-proof']],
  ['a backend file the stamp does not depend on does not run the packaging proof', ['apps/backend/src/Application/Common/ClaudeAllowance.cs', 'apps/backend/src/Infrastructure/Claude/ClaudeProtection.cs', 'apps/backend/tests/Web.Tests/SecurityMiddlewareTests.cs'], ['backend']],
  ['another server file does not run the packaging proof', ['apps/backend/src/Web/Program.cs'], ['backend', 'automation']],
  ['a frontend-only change does not run the packaging proof', ['apps/frontend/src/App.tsx', 'apps/frontend/package.json'], ['frontend']],
  ['a docs-only change does not run the packaging proof', ['docs/metrics-notes.md', 'docs/adr/0030-x.md'], []],
  ['the launcher and the app executable do not run the packaging proof', ['apps/launcher/src/Program.cs', 'apps/app/src/Verbs.cs'], ['backend']],
  ['the start script is a forwarder only the PowerShell tests read; no backend test reads it now', ['scripts/start-session-insights.ps1'], ['scripts']],
  ['a frontend source file', ['apps/frontend/src/App.tsx'], ['frontend']],
  ['the startup page is read by the startup page test, which runs in frontend', ['apps/frontend/public/starting.html'], ['frontend']],
  ['the startup page test runs in frontend and, as a script under scripts/, in automation', ['scripts/tests/startup-page.test.mjs'], ['frontend', 'automation']],
  ['the root package.json', ['package.json'], ['frontend', 'automation']],
  ['the lock file', ['pnpm-lock.yaml'], ['frontend', 'automation']],
  ['pnpm-workspace.yaml is read by the frontend install and by the release-please install', ['pnpm-workspace.yaml'], ['frontend', 'automation']],
  ['the Node version', ['.node-version'], ['frontend', 'automation']],
  ['the changelog is read by the frontend and by the release-please test', ['CHANGELOG.md'], ['frontend', 'automation']],
  ['the metric definitions are read by the frontend tests', ['docs/metrics.md'], ['frontend']],
  ['the release manifest is read by the frontend and by readme-facts', ['.release-please-manifest.json'], ['frontend', 'automation']],
  ['a PowerShell script', ['scripts/update.ps1'], ['scripts']],
  ['the status line publish script of a source install is a PowerShell script', ['scripts/publish-statusline-exe.ps1'], ['scripts']],
  ['the release pin test reads its data file', ['scripts/tests/fixtures/release-pin.json'], ['scripts']],
  ['a PowerShell test', ['scripts/tests/tray-poll.tests.ps1'], ['scripts']],
  ['a Node script', ['scripts/issue-planning.mjs'], ['automation']],
  ['a Node test', ['scripts/tests/issue-triage.test.mjs'], ['automation']],
  ['a workflow that only Node tests read', ['.github/workflows/issue-planning.yml'], ['automation']],
  ['release.yml is read by a PowerShell test and by a Node test', ['.github/workflows/release.yml'], ['scripts', 'automation']],
  ['package-release.yml is read by PowerShell tests and by .github/, and the packaging proof mirrors it', ['.github/workflows/package-release.yml'], ['scripts', 'automation', 'statusline-package-proof']],
  ['dependabot configuration', ['.github/dependabot.yml'], ['automation']],
  ['the README', ['README.md'], ['automation']],
  ['release-please configuration', ['release-please-config.json'], ['automation']],
  ['AGENTS.md is read by a Node test', ['AGENTS.md'], ['automation']],
  ['CONTRIBUTING.md is read by a Node test', ['CONTRIBUTING.md'], ['automation']],
  ['the third-party notices are read by release-readiness', ['THIRD-PARTY-NOTICES.md'], ['scripts']],
  ['global.json is read by the backend build, by release-readiness and by the packaging proof', ['global.json'], ['backend', 'scripts', 'statusline-package-proof']],
  ['the statusline script is read by a scripts test', ['apps/backend/src/Web/claude-statusline.ps1'], ['backend', 'scripts']],
  ['the installer script is read by PowerShell tests and by readme-facts', ['scripts/installer/SessionInsights.iss'], ['scripts', 'automation']],
  ['the pinned gh tools are read by PowerShell tests', ['scripts/tools/gh-pin.json'], ['scripts']],
  ['a file under scripts/ that no job reads', ['scripts/notes.txt'], []],
  ['readme-facts reads a checker source file', ['apps/backend/src/Infrastructure/Claude/ClaudeStatusLineChecker.cs'], ['backend', 'automation']],
  ['readme-facts reads the skill analyzer', ['apps/backend/src/Infrastructure/Sessions/SkillAnalyzer.cs'], ['backend', 'automation']],
  ['readme-facts reads the digest builder', ['apps/backend/src/Infrastructure/Reports/CopilotReportDigestBuilder.cs'], ['backend', 'automation']],
  ['tray-toast reads the notification state file reader', ['apps/backend/src/Infrastructure/Notifications/WindowsNotificationStateFileReader.cs'], ['backend', 'scripts']],
  ['release-packaging reads the launcher project file', ['apps/launcher/src/SessionInsights.Open.csproj'], ['backend', 'scripts']],
  ['readme-facts reads Program.cs', ['apps/backend/src/Web/Program.cs'], ['backend', 'automation']],
  ['a release-please pull request', ['CHANGELOG.md', '.release-please-manifest.json', 'README.md'], ['frontend', 'automation']],
  ['a *.mjs lookalike outside scripts/ is not a match', ['scriptsx/a.mjs', 'docs/scripts/a.mjs', 'scripts-old/a.mjs'], []],
  ['a *.ps1 lookalike outside scripts/ is not a match', ['scriptsx/a.ps1', 'docs/scripts/a.ps1', 'scripts-old/a.ps1'], []],
  ['the extension must be the whole ending', ['scripts/a.mjs.bak', 'scripts/a.ps1.txt', 'scripts/a.mjsx'], []],
  ['a PowerShell file in a nested folder of scripts/', ['scripts/installer/deep/x.ps1'], ['scripts']],
  ['a Node file in a nested folder of scripts/', ['scripts/tests/fixtures/x.mjs'], ['automation']],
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

// Issue 502. The Node tests run on Linux in `automation`; `scripts` keeps the PowerShell tests on Windows.
const nodeSteps = (job) => job.steps.filter((step) => /^node --test /.test(step.run ?? ''));
const testFilesOf = (step) => step.run.split(/\s+/).filter((word) => /^scripts\/tests\/[\w.-]+\.test\.mjs$/.test(word));

test('ci.yml: automation runs on Linux with read-only contents, scripts stays on Windows', () => {
  const automation = workflow.jobs.get('automation');
  assert.equal(automation.keys.get('runs-on'), 'ubuntu-24.04');
  assert.ok(automation.lines.some((line) => line === '      contents: read'), 'automation has contents: read');
  assert.equal(workflow.jobs.get('scripts').keys.get('runs-on'), 'windows-2025');
});

test('ci.yml: the scripts job keeps only PowerShell tests, no Node step', () => {
  const scripts = workflow.jobs.get('scripts');
  const runs = scripts.steps.map((step) => step.run).filter(Boolean);
  assert.ok(runs.length >= 15, 'the steps of scripts were read');
  assert.deepEqual(runs.filter((run) => !/^\.\/scripts\/tests\/[\w-]+\.tests\.ps1$/i.test(run)), []);
  assert.ok(runs.includes('./scripts/tests/write-test-summary.tests.ps1'), 'the test summary test stays in scripts');
});

test('ci.yml: automation installs release-please and runs the changelog test after the other Node tests', () => {
  const runs = workflow.jobs.get('automation').steps.map((step) => step.run);
  const install = runs.indexOf('pnpm install --frozen-lockfile --filter ai-session-stats');
  const changelog = runs.indexOf('node --test scripts/tests/release-please.test.mjs');
  assert.ok(install >= 0, 'automation installs release-please');
  assert.equal(changelog, install + 1, 'the changelog test follows the install');
  const setup = workflow.jobs.get('automation').steps.map((step) => step.text.join('\n'));
  assert.ok(setup.some((text) => /uses: actions\/setup-node@/.test(text)), 'automation sets up Node');
  assert.ok(setup.some((text) => /uses: pnpm\/action-setup@/.test(text)), 'automation sets up pnpm');
});

test('ci.yml: the startup page test runs in frontend', () => {
  const files = nodeSteps(workflow.jobs.get('frontend')).flatMap(testFilesOf);
  assert.deepEqual(files, ['scripts/tests/startup-page.test.mjs']);
});

// These two Node tests run in their own workflows, not in `ci.yml`; the mapping test runs in `changes`.
const OWN_WORKFLOW = {
  'check-adr-headings.test.mjs': 'adr-headings.yml',
  'check-pr-privacy.test.mjs': 'pr-privacy.yml',
};

test('ci.yml: every Node test file of scripts/tests runs in exactly one job step', () => {
  const elsewhere = new Set(Object.keys(OWN_WORKFLOW));
  const onDisk = readdirSync(new URL('./', import.meta.url)).filter((name) => name.endsWith('.test.mjs') && !elsewhere.has(name));
  const run = [...workflow.jobs.values()].flatMap((job) => nodeSteps(job).flatMap(testFilesOf)).map((file) => file.split('/').pop());
  assert.deepEqual([...run].sort(), [...onDisk].sort());
  assert.equal(new Set(run).size, run.length, 'no test file runs twice');
  assert.equal(workflow.jobs.get('changes').steps.some((step) => step.run === 'node --test scripts/tests/ci-changes.test.mjs'), true);
});

// ---- issue 526: nothing is left that no job covers ----

const REPOSITORY_ROOT = fileURLToPath(new URL('../../', import.meta.url));
const trackedUnderScripts = () =>
  execFileSync('git', ['ls-files', '-z', '--', 'scripts'], { cwd: REPOSITORY_ROOT, encoding: 'utf8' }).split('\0').filter(Boolean);

// Tracked files under scripts/ that deliberately start no job, each with the reason no test reads it. Empty today:
// every tracked file under scripts/ starts a group. A new file that starts no job fails the test below until someone
// decides to cover it (a rule in RULES) or to list it here with a reason.
const NO_JOB_FILES = {};

const startsNoJob = (file) => !Object.values(decide([file]).needed).some(Boolean);
const uncovered = (files) => files.filter((file) => startsNoJob(file) && !Object.hasOwn(NO_JOB_FILES, file));

// The matcher compares extensions case-sensitively, but a PowerShell test lists `scripts/*.ps1` with
// `Get-ChildItem -Filter`, which ignores case, so `scripts/Foo.PS1` would be read by the test and start no job. The
// choice (issue 526) is to keep the matcher as it is and to forbid such a file here, the smaller change.
const wrongCaseExtension = (files) => files.filter((file) => /\.(ps1|mjs)$/i.test(file) && !/\.(ps1|mjs)$/.test(file));

// [label, files, expected files that start no job]
const uncoveredRows = [
  ['a PowerShell script is covered', ['scripts/update.ps1'], []],
  ['a Node script is covered', ['scripts/tests/new.test.mjs'], []],
  ['an installer file is covered', ['scripts/installer/new.iss'], []],
  ['a tools file is covered', ['scripts/tools/new.json'], []],
  ['a text file under scripts/ starts no job', ['scripts/notes.txt'], ['scripts/notes.txt']],
  ['a JSON file that no rule names starts no job', ['scripts/tests/data.json'], ['scripts/tests/data.json']],
  ['an upper-case .PS1 starts no job', ['scripts/Foo.PS1'], ['scripts/Foo.PS1']],
  ['an upper-case .MJS starts no job', ['scripts/tests/x.MJS'], ['scripts/tests/x.MJS']],
];

for (const [label, files, expected] of uncoveredRows) {
  test(`uncovered scripts files: ${label}`, () => {
    assert.deepEqual(uncovered(files), expected);
  });
}

test('scripts/: every tracked file starts at least one group, except the named ones', () => {
  const tracked = trackedUnderScripts();
  assert.ok(tracked.length > 20, 'the tracked files under scripts/ were read');
  assert.deepEqual(uncovered(tracked), [], 'these files start no job; add a rule to RULES or name them in NO_JOB_FILES');
  for (const file of Object.keys(NO_JOB_FILES)) {
    assert.ok(tracked.includes(file), `${file} is named in NO_JOB_FILES but is not tracked`);
    assert.ok(startsNoJob(file), `${file} is named in NO_JOB_FILES but starts a job`);
  }
});

// [label, files, expected files with an upper-case extension]
const wrongCaseRows = [
  ['lower-case extensions are fine', ['scripts/a.ps1', 'scripts/a.mjs'], []],
  ['.PS1', ['scripts/Foo.PS1'], ['scripts/Foo.PS1']],
  ['.Ps1', ['scripts/tests/Foo.Ps1'], ['scripts/tests/Foo.Ps1']],
  ['.MJS', ['scripts/tests/x.MJS'], ['scripts/tests/x.MJS']],
  ['another extension is not this rule', ['scripts/a.TXT', 'scripts/a.PS1.txt'], []],
];

for (const [label, files, expected] of wrongCaseRows) {
  test(`scripts/ extension case: ${label}`, () => {
    assert.deepEqual(wrongCaseExtension(files), expected);
  });
}

test('scripts/: no tracked file has an upper-case .ps1 or .mjs extension', () => {
  assert.deepEqual(wrongCaseExtension(trackedUnderScripts()), []);
});

// Case-insensitive on purpose, like the `Get-ChildItem -Filter` of the PowerShell tests and unlike the matcher: a
// `Foo.Tests.ps1` is a PowerShell test file, so it needs its step as well.
const isPowerShellTestFile = (name) => /\.tests\.ps1$/i.test(name);
const powerShellTestOfStep = (run) => /^\.\/scripts\/tests\/([\w-]+\.tests\.ps1)$/i.exec(run ?? '')?.[1];

// [label, name, is a test file, file of the step when the name is run as ./scripts/tests/<name>]
const powerShellNameRows = [
  ['a lower-case test file', 'a-b.tests.ps1', true, 'a-b.tests.ps1'],
  ['a test file with a capital T', 'Foo.Tests.ps1', true, 'Foo.Tests.ps1'],
  ['an all-capital extension', 'Foo.TESTS.PS1', true, 'Foo.TESTS.PS1'],
  ['a helper that is not a test file', 'helper.ps1', false, undefined],
  ['a name that only contains the ending', 'a.tests.ps1.txt', false, undefined],
];

for (const [label, name, isTest, stepFile] of powerShellNameRows) {
  test(`PowerShell test names: ${label}`, () => {
    assert.equal(isPowerShellTestFile(name), isTest);
    assert.equal(powerShellTestOfStep(`./scripts/tests/${name}`), stepFile);
  });
}

test('ci.yml: every PowerShell test file of scripts/tests runs in exactly one job step', () => {
  const onDisk = readdirSync(new URL('./', import.meta.url)).filter(isPowerShellTestFile);
  assert.ok(onDisk.length >= 15, 'the PowerShell test files were read');
  const run = [...workflow.jobs.values()].flatMap((job) => job.steps.map((step) => powerShellTestOfStep(step.run))).filter(Boolean);
  assert.deepEqual([...run].sort(), [...onDisk].sort());
  assert.equal(new Set(run).size, run.length, 'no test file runs twice');
});

// The number of job-level lines `<key>:` of a job (four spaces of indent), for a key that must not be there or only once.
const jobLevelKeyCount = (job, key) => job.lines.filter((line) => new RegExp(`^ {4}${key}:`).test(line)).length;

test('the Node tests that run in their own workflows still run there, in a step and a job that cannot be skipped', () => {
  for (const [file, workflowFile] of Object.entries(OWN_WORKFLOW)) {
    assert.ok(readdirSync(new URL('./', import.meta.url)).includes(file), `${file} exists`);
    const own = parseWorkflow(readFileSync(new URL(`../../.github/workflows/${workflowFile}`, import.meta.url), 'utf8'));
    const holders = [...own.jobs.values()].filter((job) => job.steps.some((step) => step.run === `node --test scripts/tests/${file}`));
    assert.equal(holders.length, 1, `${workflowFile} runs ${file} in exactly one job`);
    const [job] = holders;
    const steps = job.steps.filter((step) => step.run === `node --test scripts/tests/${file}`);
    assert.equal(steps.length, 1, `${workflowFile} runs ${file} in exactly one step`);
    assert.equal(steps[0].condition, false, `the step of ${file} has an if`);
    assert.equal(steps[0].continueOnError, false, `the step of ${file} has continue-on-error`);
    assert.equal(jobLevelKeyCount(job, 'if'), 0, `the job ${job.id} of ${workflowFile}, which runs ${file}, has an if on the job level`);
    assert.equal(jobLevelKeyCount(job, 'continue-on-error'), 0, `the job ${job.id} of ${workflowFile}, which runs ${file}, has continue-on-error on the job level`);
  }
});

test('ci.yml: a gated job has no continue-on-error and exactly one if on the job level', () => {
  for (const id of GATED) {
    const job = workflow.jobs.get(id);
    assert.equal(jobLevelKeyCount(job, 'continue-on-error'), 0, `${id} has continue-on-error`);
    assert.equal(jobLevelKeyCount(job, 'if'), 1, `${id} has not exactly one if`);
  }
});

test('ci.yml: the job-level counts see what the assertion above relies on', () => {
  const sample = [
    'jobs:',
    '  backend:',
    '    needs: changes',
    '    if: needs.changes.outputs.backend == \'true\'',
    '    if: always()',
    '    continue-on-error: true',
    '    steps:',
    '      - run: echo x',
    '        if: true',
    '        continue-on-error: true',
  ].join('\n');
  const job = parseWorkflow(sample).jobs.get('backend');
  assert.equal(jobLevelKeyCount(job, 'if'), 2);
  assert.equal(jobLevelKeyCount(job, 'continue-on-error'), 1);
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
  // The tests of the mapping are in the automation group, which the changes job runs on every run anyway.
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
