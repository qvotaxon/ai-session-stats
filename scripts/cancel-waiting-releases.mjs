// Cancels older Release runs that still wait for the approval of the job release-please (#948). Each merge to main
// starts a Release run, and only two kinds of waiting runs are useful: the newest one, and the run of the merge of a
// release pull request, because only that run can make the release (#812). Called by the job cancel-waiting-releases
// in .github/workflows/release.yml. Input comes through the environment only.
//
//   GITHUB_REPOSITORY   owner/name (required)
//   GITHUB_RUN_ID       the run this job belongs to (required)
//   GITHUB_RUN_NUMBER   its number; only runs with a lower number are looked at (required)
//   GITHUB_SHA          its commit; only runs of an ancestor of it are cancelled (required)
//   VAR_DRY_RUN         the repository variable RELEASE_RUN_CLEANUP_DRY_RUN; live only when it is exactly "false"
//   GH_TOKEN            read by the GitHub CLI
//
// A run is cancelled only when every check says that it is safe. Anything unknown, such as a failed read, keeps the
// run. A problem is a warning and not a failure: a list that is too long must not make a release run red.
//
// The state is read again right before a run is cancelled. If the owner approves that same run in the moment between,
// it can still be cancelled while it works. That does no harm: it is never the run of a release merge, so it only
// brings the release pull request up to date, and the newest run does that again.

import { execFileSync } from 'node:child_process';
import { appendFileSync, realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

export const WORKFLOW = '.github/workflows/release.yml';
export const APPROVAL_JOB = 'release-please';
const BRANCH = 'main';
// The start of the branch name, the labels and the title of a release pull request of release-please.
const RELEASE_BRANCH = 'release-please--';
const RELEASE_LABEL = 'autorelease:';
const RELEASE_TITLE = /^chore(\([^)]*\))?: release\b/;
const PAGE = 100;

export function githubApi(repository) {
  const call = (path, ...more) => {
    const out = execFileSync('gh', ['api', `repos/${repository}/${path}`, ...more], {
      encoding: 'utf8',
      maxBuffer: 1 << 26,
      stdio: ['ignore', 'pipe', 'pipe'],
    });
    return out.trim() === '' ? undefined : JSON.parse(out);
  };
  return {
    waitingRuns: () => call(`actions/workflows/release.yml/runs?status=waiting&branch=${BRANCH}&event=push&per_page=${PAGE}`).workflow_runs,
    run: (id) => call(`actions/runs/${id}`),
    jobs: (id) => call(`actions/runs/${id}/jobs?per_page=${PAGE}`),
    pulls: (sha) => call(`commits/${sha}/pulls?per_page=${PAGE}`),
    compare: (older, newer) => call(`compare/${older}...${newer}`, '--jq', '{status}').status,
    cancel: (id) => call(`actions/runs/${id}/cancel`, '--method', 'POST'),
  };
}

// Why a run must stay, from the run itself, or undefined.
function keepByRun(run, me) {
  if (run.id === me.id || !(run.run_number < me.number)) return 'not older than this run';
  if (run.path !== WORKFLOW || run.event !== 'push' || run.head_branch !== BRANCH) return 'not a Release run of a merge to main';
  if (run.status !== 'waiting') return `its status is ${run.status}`;
  if (RELEASE_TITLE.test(run.head_commit?.message ?? '')) return 'the run of a release merge';
  return undefined;
}

// Waiting at release-please, and nowhere else: a later approval or a job that works means that the run is in use.
function keepByJobs({ total_count: total, jobs }) {
  if (!Array.isArray(jobs) || total !== jobs.length) return 'its jobs could not be read completely';
  const open = jobs.filter((job) => job.status !== 'completed');
  if (open.length !== 1 || open[0].name !== APPROVAL_JOB || open[0].status !== 'waiting') {
    return `it does not only wait for the approval of ${APPROVAL_JOB}`;
  }
  return undefined;
}

// The commit must be known as the merge of a pull request that is not one of release-please.
function keepByPulls(pulls, sha) {
  if (!Array.isArray(pulls)) return 'its pull request could not be read';
  const release = pulls.some(
    (pull) =>
      pull.head?.ref?.startsWith(RELEASE_BRANCH) || (pull.labels ?? []).some((label) => label.name?.startsWith(RELEASE_LABEL)),
  );
  if (release) return 'the run of a release merge';
  const merged = pulls.some((pull) => pull.merge_commit_sha === sha && pull.merged_at && pull.base?.ref === BRANCH && pull.head?.ref);
  return merged ? undefined : 'its commit is not known as the merge of a pull request';
}

// The outcome of one run: { outcome: 'kept' | 'cancelled' | 'would-cancel' | 'unknown', reason }.
export function handleRun({ api, listed, me, dryRun }) {
  const kept = (reason) => ({ outcome: 'kept', reason });
  try {
    const early = keepByRun(listed, me) ?? keepByPulls(api.pulls(listed.head_sha), listed.head_sha);
    if (early) return kept(early);
    if (api.compare(listed.head_sha, me.sha) !== 'ahead') return kept('its commit is not older than the commit of this run');
    // The approval can have come in since the list was read, so these two are read last.
    const late = keepByRun(api.run(listed.id), me) ?? keepByJobs(api.jobs(listed.id));
    if (late) return kept(late);
    if (dryRun) return { outcome: 'would-cancel' };
    api.cancel(listed.id);
    return { outcome: 'cancelled' };
  } catch {
    // The message of gh can hold text from the response, so it is not printed.
    return { outcome: 'unknown', reason: 'GitHub gave an error, so it was left alone' };
  }
}

export function cancelWaitingReleases({ env, api, log, writeSummary = () => {} }) {
  const me = { id: Number(env.GITHUB_RUN_ID), number: Number(env.GITHUB_RUN_NUMBER), sha: env.GITHUB_SHA ?? '' };
  if (!(me.id > 0) || !(me.number > 0) || !/^[0-9a-f]{40}$/.test(me.sha)) {
    log('GITHUB_RUN_ID, GITHUB_RUN_NUMBER and GITHUB_SHA must be set.');
    return { exitCode: 2, results: [] };
  }
  const dryRun = env.VAR_DRY_RUN !== 'false';
  const lines = [`## Older Release runs (${dryRun ? 'dry run: the variable RELEASE_RUN_CLEANUP_DRY_RUN is not exactly false' : 'live'})`, ''];
  const results = [];
  let listed;
  try {
    const answer = api.waitingRuns();
    if (!Array.isArray(answer)) throw new Error('no list');
    listed = answer;
  } catch {
    lines.push('The waiting runs could not be read. Nothing was cancelled.');
    log('::warning::The waiting Release runs could not be read. Nothing was cancelled.');
  }
  for (const run of (listed ?? []).filter((one) => one.id !== me.id)) {
    const result = { number: run.run_number, ...handleRun({ api, listed: run, me, dryRun }) };
    results.push(result);
    const text = { cancelled: 'cancelled', 'would-cancel': 'would be cancelled' }[result.outcome] ?? `kept (${result.reason})`;
    lines.push(`- Run ${run.run_number}, commit ${String(run.head_sha).slice(0, 7)}: ${text}`);
    if (result.outcome === 'unknown') log(`::warning::Release run ${run.run_number} was left alone, because GitHub gave an error.`);
  }
  if (listed && results.length === 0) lines.push('No other Release run waits for approval.');
  for (const line of lines) log(line);
  writeSummary(`${lines.join('\n')}\n`);
  return { exitCode: 0, results };
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const { env } = process;
  if (!/^[\w.-]+\/[\w.-]+$/.test(env.GITHUB_REPOSITORY ?? '')) {
    console.error('GITHUB_REPOSITORY must be owner/name.');
    process.exitCode = 2;
  } else {
    const writeSummary = (text) => env.GITHUB_STEP_SUMMARY && appendFileSync(env.GITHUB_STEP_SUMMARY, text);
    process.exitCode = cancelWaitingReleases({ env, api: githubApi(env.GITHUB_REPOSITORY), log: console.log, writeSummary }).exitCode;
  }
}
