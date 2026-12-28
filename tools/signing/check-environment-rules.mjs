// Stops unless a GitHub environment has the rules that a release job relies on (#824): the owner is its only
// reviewer, administrators cannot bypass it, and only branch main may use it. Reading changes nothing.
//
//   node tools/signing/check-environment-rules.mjs <environment>    with GH_TOKEN
//
// The workflow log is public: only fixed words, the environment name and the status of an answer are printed, never
// what GitHub answered.
import { realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const OWNER = 'qvotaxon';
const BRANCH = 'main';
// The waits between the four tries of one request, together 30 seconds.
const WAITS = [5_000, 10_000, 15_000];
const REQUEST_LIMIT = 10_000;

// A reason to stop, in our own words.
class Stop extends Error {}

async function read(url, { token, fetch, wait }) {
  for (let attempt = 0; ; attempt++) {
    let status;
    let text;
    try {
      const response = await fetch(url, {
        headers: { Accept: 'application/vnd.github+json', Authorization: `Bearer ${token}` },
        signal: AbortSignal.timeout(REQUEST_LIMIT),
      });
      status = response.status;
      if (status === 200) text = await response.text();
    } catch {
      status = undefined;
    }
    const passing = status === undefined || status === 429 || status >= 500;
    if (!passing) return { status, text };
    if (attempt === WAITS.length) throw new Stop('the rules could not be read, choose Re-run failed jobs');
    await wait(WAITS[attempt]);
  }
}

function parse(status, text) {
  if (status !== 200) throw new Stop(`GitHub answered ${status}, so the rules were not checked`);
  let body;
  try {
    body = JSON.parse(text);
  } catch {
    body = null;
  }
  if (body === null || typeof body !== 'object') throw new Stop('the answer of GitHub was not understood');
  return body;
}

function judgeEnvironment(environment) {
  // Judged first: without a branch limit GitHub has no list of branches to ask for.
  if (environment.deployment_branch_policy === null) throw new Stop('every branch is allowed to use it');
  const rules = (environment.protection_rules ?? []).filter((rule) => rule.type === 'required_reviewers');
  const reviewers = rules.length === 1 ? (rules[0].reviewers ?? []) : [];
  if (reviewers.length !== 1 || reviewers[0].type !== 'User' || reviewers[0].reviewer?.login !== OWNER) {
    throw new Stop(`${OWNER} must be its only required reviewer`);
  }
  if (rules[0].prevent_self_review !== false) throw new Stop('self-review must be allowed, or nobody can approve');
  if (environment.can_admins_bypass !== false) throw new Stop('administrators must not be able to bypass it');
  const policy = environment.deployment_branch_policy;
  if (policy?.custom_branch_policies !== true || policy.protected_branches !== false) {
    throw new Stop('it must limit the branches with its own list of branches');
  }
}

function judgeBranches({ total_count: total, branch_policies: branches }) {
  if (total !== 1 || branches?.length !== 1 || branches[0].name !== BRANCH || branches[0].type !== 'branch') {
    throw new Stop(`its list must hold only branch ${BRANCH}`);
  }
}

/** Returns null when the rules are as expected, and otherwise the reason to stop. */
export async function checkEnvironmentRules({
  environment,
  repository,
  token,
  apiUrl = 'https://api.github.com',
  fetch = globalThis.fetch,
  wait = (milliseconds) => new Promise((resolve) => setTimeout(resolve, milliseconds)),
}) {
  if (!environment || !repository || !token) return 'the environment name, the repository or the token was not given';
  const url = `${apiUrl}/repos/${repository}/environments/${encodeURIComponent(environment)}`;
  const request = { token, fetch, wait };
  try {
    const answer = await read(url, request);
    if (answer.status === 404) throw new Stop('it does not exist');
    judgeEnvironment(parse(answer.status, answer.text));
    const list = await read(`${url}/deployment-branch-policies`, request);
    judgeBranches(parse(list.status, list.text));
    return null;
  } catch (error) {
    if (error instanceof Stop) return error.message;
    return 'the answer of GitHub was not understood';
  }
}

async function main() {
  const environment = process.argv[2];
  const problem = await checkEnvironmentRules({
    environment,
    repository: process.env.GITHUB_REPOSITORY,
    token: process.env.GH_TOKEN,
    apiUrl: process.env.GITHUB_API_URL || undefined,
  });
  if (problem === null) {
    console.log(`Environment ${environment}: the rules are as expected.`);
    return;
  }
  console.log(`::error::Environment ${environment}: ${problem}.`);
  process.exitCode = 1;
}

// Both paths are resolved: a path with a link in it would otherwise end this script with success and without a check.
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) await main();
