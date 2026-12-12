import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import {
  CHANGELOG_TYPE,
  linkPullRequests,
  pullRequestNumber,
  pullRequestOutputs,
  PullRequestLinkChangelogNotes,
  register,
  releaseOutputs,
  setOutput,
} from '../release-please.mjs';

const require = createRequire(import.meta.url);
const { getChangelogTypes } = require('release-please');
const { parseConventionalCommits } = require('release-please/build/src/commit.js');

const read = (file) => readFileSync(new URL(`../../${file}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const REPO = 'https://github.com/owner/repo';
const OPTIONS = {
  owner: 'owner',
  repository: 'repo',
  version: '1.9.0',
  previousTag: 'v1.8.4',
  currentTag: 'v1.9.0',
  targetBranch: 'main',
  changelogSections: JSON.parse(read('release-please-config.json'))['changelog-sections'],
};

const commit = (sha, message, pullRequest) => ({
  sha,
  message,
  files: [],
  ...(pullRequest && {
    pullRequest: { number: pullRequest, title: '', body: '', headBranchName: '', baseBranchName: 'main', labels: [], files: [] },
  }),
});

const build = (commits) => new PullRequestLinkChangelogNotes({}).buildNotes(parseConventionalCommits(commits), OPTIONS);

test('the real builder links each pull request to /pull/ and keeps the default format', async () => {
  const notes = await build([
    commit('aaaaaaa1111111', 'feat: add the app shell (#395)', 395),
    commit('bbbbbbb2222222', 'fix(frontend): restyle follow-ups (#407)', 407),
  ]);
  assert.equal(
    notes.replace(/^(## .*) \(\d{4}-\d{2}-\d{2}\)$/m, '$1 (DATE)'),
    [
      `## [1.9.0](${REPO}/compare/v1.8.4...v1.9.0) (DATE)`,
      '',
      '',
      '### Features',
      '',
      `* add the app shell ([#395](${REPO}/pull/395)) ([aaaaaaa](${REPO}/commit/aaaaaaa1111111))`,
      '',
      '',
      '### Bug Fixes',
      '',
      `* **frontend:** restyle follow-ups ([#407](${REPO}/pull/407)) ([bbbbbbb](${REPO}/commit/bbbbbbb2222222))`,
    ].join('\n'),
  );
});

test('the squash title gives the pull request when GitHub associates none', async () => {
  const notes = await build([commit('ccccccc3333333', 'fix: keep the logger (#89)')]);
  assert.match(notes, /\(\[#89\]\(https:\/\/github\.com\/owner\/repo\/pull\/89\)\)/);
  assert.doesNotMatch(notes, /\/issues\//);
});

test('issue references keep /issues/', async () => {
  const notes = await build([commit('ddddddd4444444', 'fix: mention #12 in a fix (#96)\n\ncloses #49', 96)]);
  assert.match(notes, /mention \[#12\]\(https:\/\/github\.com\/owner\/repo\/issues\/12\) in a fix/);
  assert.match(notes, /\(\[#96\]\(https:\/\/github\.com\/owner\/repo\/pull\/96\)\)/);
  assert.match(notes, /refs \[#49\]\(https:\/\/github\.com\/owner\/repo\/issues\/49\)/);
});

test('pullRequestNumber prefers the associated pull request, then the title suffix', () => {
  assert.equal(pullRequestNumber({ message: 'fix: x (#5)', pullRequest: { number: 7 } }), 7);
  assert.equal(pullRequestNumber({ message: 'fix: x (#5)\n\nbody (#6)' }), 5);
  assert.equal(pullRequestNumber({ message: 'fix: x #5' }), undefined);
  assert.equal(pullRequestNumber({}), undefined);
});

test('linkPullRequests leaves other repositories, hosts and mismatched links alone', () => {
  const commits = [{ message: 'fix: x (#5)' }];
  const other = '[#5](https://github.com/other/repo/issues/5)';
  const mismatched = `[#5](${REPO}/issues/6)`;
  assert.equal(linkPullRequests(other, commits, { owner: 'owner', repository: 'repo' }), other);
  assert.equal(linkPullRequests(mismatched, commits, { owner: 'owner', repository: 'repo' }), mismatched);
  assert.equal(
    linkPullRequests('[#5](https://ghe.example/owner/repo/issues/5)', commits, { host: 'https://ghe.example', owner: 'owner', repository: 'repo' }),
    '[#5](https://ghe.example/owner/repo/pull/5)',
  );
});

test('register adds the changelog type the config names', () => {
  register();
  assert.ok(getChangelogTypes().includes(CHANGELOG_TYPE));
  assert.equal(JSON.parse(read('release-please-config.json'))['changelog-type'], CHANGELOG_TYPE);
});

test('outputs match what release.yml reads', () => {
  assert.deepEqual(releaseOutputs([undefined, { path: '.', tagName: 'v1.9.0' }]), { release_created: 'true', tag_name: 'v1.9.0' });
  assert.deepEqual(releaseOutputs([{ path: 'other', tagName: 'other-v1' }]), {});
  assert.deepEqual(releaseOutputs([]), {});
  assert.deepEqual(pullRequestOutputs([undefined]), {});
  assert.deepEqual(pullRequestOutputs([{ number: 394 }]), { pr: { number: 394 } });
});

test('setOutput writes a delimited value that a newline cannot break out of', () => {
  const dir = mkdtempSync(join(tmpdir(), 'release-please-'));
  try {
    const file = join(dir, 'output');
    setOutput({ GITHUB_OUTPUT: file }, 'pr', { number: 394, body: 'a\nb=c' });
    const [first, value, last] = readFileSync(file, 'utf8').trimEnd().split('\n');
    const delimiter = first.slice('pr<<'.length);
    assert.match(delimiter, /^ghadelimiter_[0-9a-f-]{36}$/);
    assert.equal(last, delimiter);
    assert.deepEqual(JSON.parse(value), { number: 394, body: 'a\nb=c' });
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('release.yml runs the script, not release-please-action', () => {
  const workflow = read('.github/workflows/release.yml');
  assert.match(workflow, /run: node scripts\/release-please\.mjs/);
  assert.doesNotMatch(workflow, /uses: googleapis\/release-please-action/);
  assert.equal(JSON.parse(read('package.json')).devDependencies['release-please'], require('release-please').VERSION);
});

test('CHANGELOG.md links every entry to its pull request with /pull/', () => {
  const entryLinks = read('CHANGELOG.md').match(/\(\[#\d+\]\([^)]*\)\) \(\[[0-9a-f]{7}\]/g) ?? [];
  assert.ok(entryLinks.length > 0);
  for (const link of entryLinks) assert.match(link, /\/pull\/\d+\)\)/, link);
});
