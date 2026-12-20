// Decides which CI job groups a change needs (issues 501 and 502). The `changes` job in .github/workflows/ci.yml runs
// this file and passes its answer to `backend`, `frontend`, `scripts`, `automation` and `statusline-package-proof` as job outputs.
//
// One file on purpose: every file the `changes` job executes belongs in EVERY_JOB_FILES, and
// scripts/tests/ci-changes.test.mjs checks that. Any doubt (an unreadable file list, an event it does not know) runs
// every job and says so, never fewer.

import { execFile } from 'node:child_process';
import { appendFileSync, readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { promisify } from 'node:util';

export const GROUPS = ['backend', 'frontend', 'scripts', 'automation', 'statusline-package-proof'];

// A change to one of these runs every job. The mapping script is one of them, so a broken mapping cannot switch off
// the jobs that would catch it.
export const EVERY_JOB_FILES = ['.github/workflows/ci.yml', '.editorconfig', '.gitattributes', 'scripts/ci-changes.mjs'];

// A rule that ends in `/` is a folder prefix; a rule of the form `<folder>/**/*.<ext>` is every file with that ending
// under the folder, at any depth (the only glob there is, so a new script is never missed); any other rule is one file.
// Besides the paths a job builds, each group lists every file its tests read from outside those paths (the read
// inventory in the pull requests of issues 501 and 502).
//
// `scripts` runs the PowerShell tests on Windows, `automation` the Node tests on Linux. A file under scripts/ that no
// rule names (not a *.ps1, *.mjs, installer or tools file) runs neither on purpose: no test reads it.
const RULES = {
  backend: [
    'apps/backend/',
    'apps/launcher/',
    'apps/desktop/',
    'apps/app/',
    'apps/statusline/',
    'SessionInsights.slnx',
    'Directory.Build.props',
    'Directory.Packages.props',
    'global.json',
    'scripts/write-test-summary.ps1',
    // Read by the backend and launcher tests.
    'scripts/tests/update-version-vectors.json',
    'scripts/tests/fixtures/launcher-vectors.json',
    // ... and by the status line executable tests (from step 2 of issue 537; the PowerShell status line test reads it today).
    'scripts/tests/fixtures/statusline-vectors.json',
    'scripts/tray.ps1',
  ],
  frontend: [
    'apps/frontend/',
    'package.json',
    'pnpm-lock.yaml',
    'pnpm-workspace.yaml',
    '.node-version',
    // Read by the frontend tests and its build.
    'CHANGELOG.md',
    'docs/metrics.md',
    '.release-please-manifest.json',
    // The startup page test runs in this job; the page it reads is under apps/frontend/.
    'scripts/tests/startup-page.test.mjs',
    // ... and it reads how long the Start Menu launcher waits for the server, which is a constant in this file.
    'apps/app/src/StartPath.cs',
  ],
  scripts: [
    'scripts/**/*.ps1',
    'scripts/installer/',
    'scripts/tools/',
    // Read by the PowerShell tests this job runs (ci.yml itself runs every job).
    '.github/workflows/release.yml',
    '.github/workflows/package-release.yml',
    'scripts/tests/update-version-vectors.json',
    'scripts/tests/fixtures/launcher-vectors.json',
    // Read by the PowerShell status line test (the script it runs against is listed further down).
    'scripts/tests/fixtures/statusline-vectors.json',
    // Read by the release pin test: what every released updater and Setup relies on.
    'scripts/tests/fixtures/release-pin.json',
    'THIRD-PARTY-NOTICES.md',
    'global.json',
    'apps/backend/src/Web/claude-statusline.ps1',
    'apps/backend/src/Infrastructure/Notifications/WindowsNotificationStateFileReader.cs',
    'apps/launcher/src/SessionInsights.Open.csproj',
    // Read by the release packaging test: how the executable is built and published.
    'apps/app/src/SessionInsights.App.csproj',
    // ... and the bill-of-materials guard reads what the executable and the shared library depend on.
    'apps/desktop/src/SessionInsights.Desktop.csproj',
    'apps/desktop/src/packages.lock.json',
    'apps/app/src/packages.lock.json',
    // The status line executable (issue 537): the release packaging test reads its project file, and the bill-of-materials
    // guard its lock file, from step 3b.
    'apps/statusline/src/SessionInsights.StatusLine.csproj',
    'apps/statusline/src/packages.lock.json',
  ],
  // The packaging proof of the status line executable (issue 537): it publishes the executable and the server on Linux, as
  // package-release.yml does, and checks that the stamp in the server is the hash of the shipped file. It is slow and needs
  // the runtime packs, so it runs only for what can change that result: the executable's own source and project files (not
  // its tests, which the backend job runs), the server's project file that holds the stamp target and its lock file, what
  // every build reads, and the workflow it mirrors. A change to ci.yml or ci-changes.mjs runs every job, this one included.
  'statusline-package-proof': [
    'apps/statusline/src/',
    'apps/backend/src/Web/SessionInsights.Web.csproj',
    'apps/backend/src/Web/packages.lock.json',
    'Directory.Build.props',
    'Directory.Packages.props',
    'global.json',
    '.github/workflows/package-release.yml',
  ],
  automation: [
    'scripts/**/*.mjs',
    '.github/',
    'README.md',
    'package.json',
    'pnpm-lock.yaml',
    // The release-please install (`pnpm install --filter`) reads the workspace file.
    'pnpm-workspace.yaml',
    '.node-version',
    'release-please-config.json',
    '.release-please-manifest.json',
    // Read by the Node tests this job runs.
    'AGENTS.md',
    'CONTRIBUTING.md',
    'CHANGELOG.md',
    'scripts/installer/SessionInsights.iss',
    'apps/backend/src/Web/Program.cs',
    'apps/backend/src/Infrastructure/Claude/ClaudeStatusLineChecker.cs',
    'apps/backend/src/Infrastructure/Sessions/SkillAnalyzer.cs',
    'apps/backend/src/Infrastructure/Reports/CopilotReportDigestBuilder.cs',
  ],
};

const normalise = (file) => String(file).replace(/\\/g, '/').replace(/^\.\//, '');
const EXTENSION_RULE = /^(.+\/)\*\*\/\*(\.[A-Za-z0-9]+)$/;
function matches(rule, file) {
  const extension = EXTENSION_RULE.exec(rule);
  if (extension) return file.startsWith(extension[1]) && file.endsWith(extension[2]) && file.length > extension[1].length + extension[2].length;
  return rule.endsWith('/') ? file.startsWith(rule) : file === rule;
}

// Pure. `files` is the list of changed paths; `unreadable` (or a null list) runs every job. An empty readable list
// needs no job: the empty first commit of a draft pull request only runs `changes`.
export function decide(files, { unreadable = false } = {}) {
  const needed = {};
  const reasons = {};
  if (unreadable || !Array.isArray(files)) {
    for (const group of GROUPS) {
      needed[group] = true;
      reasons[group] = 'the list of changed files was unreadable, so every job runs';
    }
    return { needed, reasons };
  }
  const paths = files.map(normalise);
  for (const group of GROUPS) {
    const every = paths.find((file) => EVERY_JOB_FILES.includes(file));
    const own = paths.find((file) => RULES[group].some((rule) => matches(rule, file)));
    needed[group] = every !== undefined || own !== undefined;
    reasons[group] =
      every !== undefined
        ? `${every} runs every job`
        : own !== undefined
          ? `${own} matches ${RULES[group].find((rule) => matches(rule, own))}`
          : 'no changed file matches this group';
  }
  return { needed, reasons };
}

const PAGE_SIZE = 100;
// The pull request files endpoint returns at most 3000 files.
const FILES_CAP = 3000;
const COMMIT_ID = /^[0-9a-f]{40}$/;
const NO_COMMIT = /^0+$/;

const fallback = (reason) => ({ files: null, source: 'fallback', reason });

// I/O is injected: `fetchPage(page)` returns one page of the pull request files, `gitDiff(before, after)` returns the
// `git diff --name-only` output. Returns { files, source, reason }; `files` is null whenever the list is not
// trustworthy, so a failed read can never look like an empty change.
export async function readChangedFiles({ event, payload, fetchPage, gitDiff }) {
  if (event === 'pull_request') return readPullRequest(payload, fetchPage);
  if (event === 'push') return readPush(payload, gitDiff);
  return fallback(`the event ${event ?? '(none)'} has no change list, so every job runs`);
}

async function readPullRequest(payload, fetchPage) {
  const expected = payload?.pull_request?.changed_files;
  if (!Number.isInteger(expected)) return fallback('the event payload has no changed_files count');
  if (expected >= FILES_CAP) return fallback(`the pull request has ${expected} files, the endpoint stops at ${FILES_CAP}`);
  const files = [];
  let count = 0;
  try {
    for (let page = 1; ; page += 1) {
      const entries = await fetchPage(page);
      for (const entry of entries) {
        files.push(entry.filename);
        if (entry.previous_filename) files.push(entry.previous_filename);
      }
      count += entries.length;
      if (count >= FILES_CAP) return fallback(`read ${count} files, the endpoint stops at ${FILES_CAP}`);
      if (entries.length < PAGE_SIZE) break;
    }
  } catch (error) {
    return fallback(`the pull request files could not be read: ${error.message}`);
  }
  if (count !== expected) return fallback(`read ${count} files but the pull request has ${expected}`);
  return { files, source: 'api', reason: `read ${count} files of the pull request` };
}

async function readPush(payload, gitDiff) {
  const before = payload?.before;
  const after = payload?.after;
  if (typeof before === 'string' && NO_COMMIT.test(before)) return fallback('the push has no before commit (a new branch)');
  if (!COMMIT_ID.test(before ?? '') || !COMMIT_ID.test(after ?? '')) return fallback('the push has no usable before and after commit');
  try {
    const output = await gitDiff(before, after);
    const files = output.split(/\r?\n/).filter((line) => line !== '');
    return { files, source: 'git', reason: `git diff of ${before.slice(0, 7)}..${after.slice(0, 7)} lists ${files.length} files` };
  } catch (error) {
    return fallback(`git diff failed: ${error.message}`);
  }
}

const run = promisify(execFile);

function realFetchPage(repository, number, token) {
  return async (page) => {
    const response = await fetch(`https://api.github.com/repos/${repository}/pulls/${number}/files?per_page=${PAGE_SIZE}&page=${page}`, {
      headers: {
        Accept: 'application/vnd.github+json',
        'X-GitHub-Api-Version': '2022-11-28',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
    });
    if (!response.ok) throw new Error(`HTTP ${response.status} from the pull request files endpoint`);
    return response.json();
  };
}

// `before` is not in the shallow checkout, so fetch that one commit; the diff then needs only the two trees.
async function realGitDiff(before, after) {
  await run('git', ['fetch', '--no-tags', '--depth=1', 'origin', before]);
  const { stdout } = await run('git', ['diff', '--name-only', '--no-renames', before, after], { maxBuffer: 64 * 1024 * 1024 });
  return stdout;
}

export function summary({ source, reason, files, needed, reasons }) {
  const lines = [
    '## Changed files and the jobs they need',
    '',
    `- Source: \`${source}\` (${reason})`,
    `- Files read: ${files === null ? 'none (unreadable)' : files.length}`,
    '',
    '| Job | Runs | Decided by |',
    '| --- | --- | --- |',
    ...GROUPS.map((group) => `| ${group} | ${needed[group]} | ${reasons[group]} |`),
    '',
  ];
  return lines.join('\n');
}

async function main() {
  const event = process.env.GITHUB_EVENT_NAME;
  const payload = JSON.parse(readFileSync(process.env.GITHUB_EVENT_PATH, 'utf8'));
  const repository = process.env.GITHUB_REPOSITORY;
  const result = await readChangedFiles({
    event,
    payload,
    fetchPage: realFetchPage(repository, payload?.pull_request?.number, process.env.GITHUB_TOKEN),
    gitDiff: realGitDiff,
  });
  const { needed, reasons } = decide(result.files, { unreadable: result.files === null });
  const text = summary({ ...result, needed, reasons });
  console.log(text);
  if (result.source === 'fallback') console.log(`::warning title=changes fell back to running every job::${result.reason.replace(/[\r\n]+/g, ' ')}`);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  const outputs = GROUPS.map((group) => `${group}=${needed[group]}`).join('\n');
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${outputs}\n`);
  else console.log(outputs);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((error) => {
    console.error(error);
    process.exitCode = 1;
  });
}
