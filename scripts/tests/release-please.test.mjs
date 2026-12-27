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
import { VALID_EXAMPLES } from './fixtures/changelog-text-examples.mjs';

const require = createRequire(import.meta.url);
const { getChangelogTypes, Manifest } = require('release-please');
const { parseConventionalCommits } = require('release-please/build/src/commit.js');
const { DefaultVersioningStrategy } = require('release-please/build/src/versioning-strategies/default.js');
const { Version } = require('release-please/build/src/version.js');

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

// The run after the release pull request is merged: release-please reads the version and the notes back from
// that pull request and releases them. Only GitHub is faked.
test('a merged release pull request gives its tag and its full notes', async () => {
  const notes = await build([commit('9999999ccccccc', 'fix: keep `<name>` in the list (#130)', 130)]);
  assert.match(notes, /`<name>`/);
  const merged = {
    number: 131,
    title: 'chore(main): release 1.9.0',
    body: [
      ':robot: I have created a release *beep* *boop*',
      '---',
      '',
      '',
      notes,
      '',
      '---',
      'This PR was generated with [Release Please](https://github.com/googleapis/release-please).',
    ].join('\n'),
    labels: ['autorelease: pending'],
    headBranchName: 'release-please--branches--main',
    baseBranchName: 'main',
    sha: '8888888ddddddd',
    files: [],
  };
  const github = {
    repository: { owner: 'owner', repo: 'repo', defaultBranch: 'main' },
    async *pullRequestIterator() {
      yield merged;
    },
  };
  const config = JSON.parse(read('release-please-config.json'));
  const packages = {
    '.': { releaseType: config['release-type'], includeComponentInTag: config['include-component-in-tag'] },
  };

  const releases = await new Manifest(github, 'main', packages, {}).buildReleases();

  assert.equal(releases.length, 1);
  assert.equal(releases[0].tag.toString(), 'v1.9.0');
  assert.equal(releases[0].notes, notes.trim());
});

// The changelog text in a pull request body (issue 794). check-pr-changelog.mjs accepts a form; these tests run
// the same examples through the real parser and builder, so the two cannot drift apart.

// The squash commit of a merged pull request: its title as the subject, and the body release-please reads.
const squashed = (sha, title, number, body) => {
  const result = commit(sha, `${title} (#${number})`, number);
  result.pullRequest.body = body;
  return result;
};
const changelogLines = (notes) => notes.split('\n').filter((line) => line.startsWith('* '));
const lineStart = (text, number) => `* ${text} ([#${number}](${REPO}/pull/${number}))`;
const override = (...entries) => `BEGIN_COMMIT_OVERRIDE\n${entries.join('\n\n')}\nEND_COMMIT_OVERRIDE\n`;

for (const example of VALID_EXAMPLES) {
  test(`changelog text: ${example.name} gives exactly its lines`, async () => {
    const notes = await build([squashed('eeeeeee5555555', example.title, example.number, example.body)]);
    // A breaking change is listed once more, above the sections.
    const listed = [...example.entries.filter((entry) => entry.breaking), ...example.entries];
    const expected = listed.map((entry) => lineStart(entry.text, example.number));
    const lines = changelogLines(notes).map((line) => line.replace(/ \(\[eeeeeee\]\([^)]*\)\)$/, ''));
    assert.deepEqual(lines.sort(), expected.sort());
  });
}

test('changelog text: no block and an empty block give the title', async () => {
  for (const body of ['Summary.', 'BEGIN_COMMIT_OVERRIDE\n\nEND_COMMIT_OVERRIDE\n', '']) {
    const notes = await build([squashed('fffffff6666666', 'fix: keep the filter', 12, body)]);
    const lines = changelogLines(notes);
    assert.equal(lines.length, 1, body);
    assert.ok(lines[0].startsWith(lineStart('keep the filter', 12)), lines[0]);
  }
});

const FIRST = squashed('1111111aaaaaaa', 'feat: show points', 123, override('feat: Show delivered points (#123)'));
const LATER = squashed('2222222bbbbbbb', 'feat: points per sprint', 124, override('chore: changelog text is in #123 (#124)'));

test('changelog text: a feat plus a hidden line give one line and a minor bump, in both orders', async () => {
  for (const commits of [
    [FIRST, LATER],
    [LATER, FIRST],
  ]) {
    const lines = changelogLines(await build(commits));
    assert.equal(lines.length, 1);
    assert.ok(lines[0].startsWith(lineStart('Show delivered points', 123)), lines[0]);
    const next = new DefaultVersioningStrategy({}).bump(Version.parse('1.8.4'), parseConventionalCommits(commits));
    assert.equal(next.toString(), '1.9.0');
  }
});

test('changelog text: only a hidden line gives no changelog line', async () => {
  assert.deepEqual(changelogLines(await build([LATER])), []);
});

test('the config does not switch off the changelog texts', () => {
  const config = JSON.parse(read('release-please-config.json'));
  for (const settings of [config, ...Object.values(config.packages)]) {
    assert.notEqual(settings['ignore-pull-request-overrides'], true);
  }
});
