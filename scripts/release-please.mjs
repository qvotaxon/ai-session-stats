// Runs release-please for .github/workflows/release.yml (#430). It replaces release-please-action and does what that
// action did: create the GitHub releases of a merged release pull request, then create or update the release pull
// request, and set the outputs `release_created`, `tag_name` and `pr` that the rest of the workflow reads.
//
// Why a script: release-please's default changelog builder links every `#N` to `/issues/N`. In this repository a squash
// merge ends each commit title with `(#PR)`, so that number is a pull request. The config file has no option to change
// the link, so this script registers the changelog type `pr-links` (set in release-please-config.json). It builds the
// notes with release-please's own default builder, so sections, headings and the line format stay the same, and then
// links each commit's own pull request number to `/pull/N`. Every other reference, such as `closes #N` for a real issue,
// keeps `/issues/N`. The same notes go into CHANGELOG.md, the release pull request body and the GitHub release.
//
// Unlike the action, it makes a release only in the run of the release merge itself (releaseAndUpdate below).
//
// release-please is pinned to an exact version in the root package.json. The builder imports DefaultChangelogNotes from
// release-please's build folder, which is not part of its public API: scripts/tests/release-please.test.mjs runs the
// real builder, so an update that moves or changes it fails in CI before it reaches a release.

import { randomUUID } from 'node:crypto';
import { appendFileSync, realpathSync } from 'node:fs';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const { GitHub, Manifest, registerChangelogNotes, VERSION } = require('release-please');
const { DefaultChangelogNotes } = require('release-please/build/src/changelog-notes/default.js');

export const CHANGELOG_TYPE = 'pr-links';
export const CONFIG_FILE = 'release-please-config.json';
export const MANIFEST_FILE = '.release-please-manifest.json';
const DEFAULT_HOST = 'https://github.com';

// The pull request a commit came from: the one GitHub associates with it, else the `(#N)` that a squash merge puts at
// the end of the commit title.
export function pullRequestNumber(commit) {
  const number = commit.pullRequest?.number;
  if (Number.isInteger(number) && number > 0) return number;
  const title = String(commit.message ?? '').split('\n')[0];
  const match = /\(#(\d+)\)\s*$/.exec(title);
  return match ? Number(match[1]) : undefined;
}

// Rewrites `[#N](<repo>/issues/N)` to `[#N](<repo>/pull/N)`, only for N that is the pull request of one of the commits.
export function linkPullRequests(notes, commits, { host, owner, repository }) {
  const repo = `${host || DEFAULT_HOST}/${owner}/${repository}`;
  const pullRequests = new Set(commits.map(pullRequestNumber).filter(n => n !== undefined));
  return notes.replace(/\[#(\d+)\]\(([^()\s]+)\/issues\/(\d+)\)/g, (link, text, base, target) =>
    base === repo && text === target && pullRequests.has(Number(target)) ? `[#${text}](${repo}/pull/${target})` : link,
  );
}

export class PullRequestLinkChangelogNotes {
  constructor(options = {}) {
    this.notes = new DefaultChangelogNotes(options);
  }

  async buildNotes(commits, options) {
    const notes = await this.notes.buildNotes(commits, options);
    return linkPullRequests(notes, commits, options);
  }
}

export function register() {
  registerChangelogNotes(CHANGELOG_TYPE, options => new PullRequestLinkChangelogNotes(options));
}

// Same format as @actions/core: a heredoc with a random delimiter, so a value with newlines cannot add outputs.
export function setOutput(env, name, value) {
  if (!env.GITHUB_OUTPUT) return;
  const text = typeof value === 'string' ? value : JSON.stringify(value);
  const delimiter = `ghadelimiter_${randomUUID()}`;
  appendFileSync(env.GITHUB_OUTPUT, `${name}<<${delimiter}\n${text}\n${delimiter}\n`);
}

// The outputs release.yml reads, named as release-please-action named them for the root package ('.').
export function releaseOutputs(releases) {
  const outputs = {};
  for (const release of releases.filter(Boolean)) {
    if ((release.path || '.') !== '.') continue;
    outputs.release_created = 'true';
    outputs.tag_name = release.tagName;
  }
  return outputs;
}

export function pullRequestOutputs(pullRequests) {
  const created = pullRequests.filter(Boolean);
  return created.length ? { pr: created[0] } : {};
}

export const RELEASE_RUN_SECTION = 'Releasing from the run of the release merge';

// Why a release is refused, with what the owner does next. A commit that is not known is said to be not known.
function refusal(problems, commit, reason) {
  const lines = problems.map(({ version, number, sha }) => {
    const action = sha
      ? `approve or repeat the Release run of commit ${sha}`
      : 'the commit whose run must be approved or repeated is not known';
    return `${version} (pull request #${number}): ${action}.`;
  });
  return new Error(
    [
      'This run may not make the release. Nothing was changed.',
      ...lines,
      ...(reason ? [reason] : []),
      `This run is for commit ${commit}.`,
      `See "${RELEASE_RUN_SECTION}" in CONTRIBUTING.md.`,
    ].join(' '),
  );
}

// Each merge starts its own run, and release-please puts the tag on the merge commit of the release pull request. So
// only the run of that commit may make the release: the attestations of any other run name the wrong commit (#812).
export async function releaseAndUpdate(load, commit) {
  const manifest = await load();
  const candidates = await manifest.buildReleases();
  let releases = {};
  if (candidates.length === 0) {
    // release-please leaves out a merged release pull request without a merge commit, or with a title or branch name it
    // cannot read, and only logs a line. That looks like "nothing to release", but the pull request is still found here.
    const pending = [];
    for await (const { number, sha, title } of manifest.findMergedReleasePullRequests()) {
      const version = /\d+\.\d+\.\d+\S*/.exec(title)?.[0];
      pending.push({ version: version ? `v${version}` : 'An unknown version', number, sha });
    }
    if (pending.length > 0) {
      throw refusal(
        pending,
        commit,
        'release-please found this merged pull request but could not make a release from it (no merge commit, or a ' +
          'title or branch name it cannot read), so repeating the run alone does not help until that is corrected.',
      );
    }
    // createReleases() is not called: it builds the list again, and a release merge that landed in between would then
    // be released by this run.
  } else {
    // Every candidate, not only the first: createReleases() makes all of them in one call.
    const others = candidates.filter(candidate => candidate.sha !== commit);
    if (others.length > 0) {
      throw refusal(
        others.map(({ tag, pullRequest, sha }) => ({ version: String(tag), number: pullRequest.number, sha })),
        commit,
      );
    }
    releases = releaseOutputs(await (await load()).createReleases());
  }
  // Releases first, then the pull request, each from a freshly loaded manifest, as release-please-action does.
  const pullRequests = pullRequestOutputs(await (await load()).createPullRequests());
  return { ...releases, ...pullRequests };
}

export async function main(env = process.env) {
  const token = env.RELEASE_TOKEN;
  if (!token) throw new Error('RELEASE_TOKEN is not set.');
  const [owner, repo] = String(env.GITHUB_REPOSITORY ?? '').split('/');
  if (!owner || !repo) throw new Error('GITHUB_REPOSITORY is not set as owner/repo.');
  const commit = env.GITHUB_SHA;
  if (!commit) {
    throw new Error(`GITHUB_SHA is not set, so the commit of this run is not known. See "${RELEASE_RUN_SECTION}" in CONTRIBUTING.md.`);
  }

  register();
  console.log(`Running release-please version: ${VERSION}`);
  const github = await GitHub.create({ owner, repo, token });
  const load = () => Manifest.fromManifest(github, github.repository.defaultBranch, CONFIG_FILE, MANIFEST_FILE);

  for (const [name, value] of Object.entries(await releaseAndUpdate(load, commit))) setOutput(env, name, value);
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  main().catch(error => {
    console.error(`release-please failed: ${error.message}`);
    process.exitCode = 1;
  });
}
