// Issue 824. The check of the rules of a GitHub environment that a release job relies on: who approves it, and which
// branch may use it. GitHub is replaced by a fake; one test runs the script itself against a local server.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, symlinkSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { decide } from '../ci-changes.mjs';
import { checkEnvironmentRules } from '../../tools/signing/check-environment-rules.mjs';

const ENVIRONMENT_URL = 'https://api.github.com/repos/owner/repo/environments/signing';
const POLICIES_URL = `${ENVIRONMENT_URL}/deployment-branch-policies`;

const reviewer = (login, type = 'User') => ({ type, reviewer: { login } });

const goodEnvironment = () => ({
  name: 'signing',
  can_admins_bypass: false,
  protection_rules: [
    { type: 'required_reviewers', prevent_self_review: false, reviewers: [reviewer('qvotaxon')] },
    { type: 'branch_policy' },
  ],
  deployment_branch_policy: { protected_branches: false, custom_branch_policies: true },
});

const goodPolicies = () => ({ total_count: 1, branch_policies: [{ name: 'main', type: 'branch' }] });

const json = (body, status = 200) => ({ status, text: async () => JSON.stringify(body) });
const answer = (status) => ({ status, text: async () => '{"message":"from GitHub"}' });

// `environment` and `policies` are lists of answers, used one by one; the last one repeats. An Error is thrown.
async function run({ environment = [json(goodEnvironment())], policies = [json(goodPolicies())] } = {}) {
  const requests = [];
  const waits = [];
  const queues = { [ENVIRONMENT_URL]: [...environment], [POLICIES_URL]: [...policies] };
  const fetch = async (url, options) => {
    requests.push({ url, options });
    const queue = queues[url];
    assert.ok(queue, `unexpected request: ${url}`);
    const next = queue.length > 1 ? queue.shift() : queue[0];
    if (next instanceof Error) throw next;
    return next;
  };
  const problem = await checkEnvironmentRules({
    environment: 'signing',
    repository: 'owner/repo',
    token: 'token-of-the-job',
    fetch,
    wait: async (milliseconds) => void waits.push(milliseconds),
  });
  return { problem, urls: requests.map((request) => request.url), requests, waits };
}

const changed = (change) => {
  const environment = goodEnvironment();
  change(environment);
  return run({ environment: [json(environment)] });
};
const reviewers = (environment) => environment.protection_rules[0];

test('the expected rules pass, read with the token of the job', async () => {
  const { problem, urls, requests, waits } = await run();
  assert.equal(problem, null);
  assert.deepEqual(urls, [ENVIRONMENT_URL, POLICIES_URL]);
  for (const { options } of requests) assert.equal(options.headers.Authorization, 'Bearer token-of-the-job');
  assert.deepEqual(waits, []);
});

const REVIEWERS = /only required reviewer/;
const ENVIRONMENT_RULES = [
  ['no rule for required reviewers', (e) => e.protection_rules.shift(), REVIEWERS],
  ['two rules for required reviewers', (e) => e.protection_rules.push(reviewers(e)), REVIEWERS],
  ['no list of protection rules', (e) => delete e.protection_rules, REVIEWERS],
  ['no reviewer', (e) => (reviewers(e).reviewers = []), REVIEWERS],
  ['another reviewer', (e) => (reviewers(e).reviewers = [reviewer('someone-else')]), REVIEWERS],
  ['a second reviewer', (e) => reviewers(e).reviewers.push(reviewer('someone-else')), REVIEWERS],
  ['a team as reviewer', (e) => (reviewers(e).reviewers = [reviewer('qvotaxon', 'Team')]), REVIEWERS],
  ['self-review prevented', (e) => (reviewers(e).prevent_self_review = true), /self-review/],
  ['self-review setting absent', (e) => delete reviewers(e).prevent_self_review, /self-review/],
  ['administrators may bypass', (e) => (e.can_admins_bypass = true), /administrators/],
  ['bypass setting absent', (e) => delete e.can_admins_bypass, /administrators/],
  ['protected branches instead of a list', (e) => (e.deployment_branch_policy = { protected_branches: true, custom_branch_policies: false }), /its own list of branches/],
  ['both kinds of branch limit', (e) => (e.deployment_branch_policy.protected_branches = true), /its own list of branches/],
  ['no list of its own', (e) => (e.deployment_branch_policy.custom_branch_policies = false), /its own list of branches/],
  ['branch limit absent', (e) => delete e.deployment_branch_policy, /its own list of branches/],
];

for (const [name, change, expected] of ENVIRONMENT_RULES) {
  test(`stops: ${name}`, async () => {
    const { problem, urls } = await changed(change);
    assert.match(problem, expected);
    assert.deepEqual(urls, [ENVIRONMENT_URL], 'the branches are asked only after the environment passed');
  });
}

test('stops: no branch limit at all means that every branch is allowed, and the list is not asked', async () => {
  const environment = { ...goodEnvironment(), deployment_branch_policy: null };
  const { problem, urls } = await run({ environment: [json(environment)], policies: [answer(404)] });
  assert.match(problem, /every branch/);
  assert.deepEqual(urls, [ENVIRONMENT_URL]);
});

const main = { name: 'main', type: 'branch' };
const BRANCHES = [
  ['no branch', { total_count: 0, branch_policies: [] }],
  ['another branch', { total_count: 1, branch_policies: [{ name: 'release', type: 'branch' }] }],
  ['a pattern', { total_count: 1, branch_policies: [{ name: 'main*', type: 'branch' }] }],
  ['a second branch', { total_count: 2, branch_policies: [main, { name: 'release', type: 'branch' }] }],
  ['more branches than the answer holds', { total_count: 2, branch_policies: [main] }],
  ['a tag rule named main', { total_count: 1, branch_policies: [{ name: 'main', type: 'tag' }] }],
  ['no list in the answer', {}],
];

for (const [name, body] of BRANCHES) {
  test(`stops: ${name}`, async () => {
    const { problem } = await run({ policies: [json(body)] });
    assert.match(problem, /only branch main/);
  });
}

test('404 on the environment: it does not exist, without another try', async () => {
  const { problem, urls, waits } = await run({ environment: [answer(404)] });
  assert.match(problem, /does not exist/);
  assert.deepEqual(urls, [ENVIRONMENT_URL]);
  assert.deepEqual(waits, []);
});

test('404 on the list of branches only is not reported as a missing environment', async () => {
  const { problem, urls } = await run({ policies: [answer(404)] });
  assert.match(problem, /answered 404/);
  assert.doesNotMatch(problem, /does not exist/);
  assert.deepEqual(urls, [ENVIRONMENT_URL, POLICIES_URL]);
});

const PASSING_FAILURES = [
  ['503', answer(503)],
  ['500', answer(500)],
  ['429', answer(429)],
  ['a network error', new TypeError('fetch failed')],
  ['a body that breaks off', { status: 200, text: async () => Promise.reject(new TypeError('terminated')) }],
];

for (const [name, failure] of PASSING_FAILURES) {
  test(`${name} twice, then a good answer: passes`, async () => {
    const { problem, urls, waits } = await run({ environment: [failure, failure, json(goodEnvironment())] });
    assert.equal(problem, null);
    assert.equal(urls.length, 4);
    assert.equal(waits.length, 2);
  });

  test(`always ${name}: four tries over about 30 seconds, then asks to repeat the failed jobs`, async () => {
    const { problem, urls, waits } = await run({ environment: [failure] });
    assert.match(problem, /could not be read/);
    assert.match(problem, /Re-run failed jobs/);
    assert.equal(urls.length, 4);
    assert.equal(waits.length, 3);
    assert.equal(waits.reduce((sum, wait) => sum + wait, 0), 30_000);
  });
}

test('the list of branches is tried again too', async () => {
  const { problem, urls } = await run({ policies: [answer(502), json(goodPolicies())] });
  assert.equal(problem, null);
  assert.deepEqual(urls, [ENVIRONMENT_URL, POLICIES_URL, POLICIES_URL]);
});

for (const status of [401, 403, 410]) {
  test(`${status} stops at once, without repeating what GitHub said`, async () => {
    const { problem, urls } = await run({ environment: [answer(status)] });
    assert.match(problem, new RegExp(`answered ${status}`));
    assert.doesNotMatch(problem, /from GitHub/);
    assert.equal(urls.length, 1);
  });
}

for (const [name, text] of [['text that is no JSON', '<html>'], ['JSON that is no object', 'null']]) {
  test(`${name} stops at once`, async () => {
    const { problem, urls } = await run({ environment: [{ status: 200, text: async () => text }] });
    assert.match(problem, /answer .* not understood/);
    assert.equal(urls.length, 1);
  });
}

test('without a token, a repository or an environment name nothing is asked', async () => {
  const fetch = async () => assert.fail('a request was made');
  const given = { environment: 'signing', repository: 'owner/repo', token: 'token', fetch };
  for (const missing of ['environment', 'repository', 'token']) {
    assert.match(await checkEnvironmentRules({ ...given, [missing]: '' }), /not given/, missing);
  }
});

const script = fileURLToPath(new URL('../../tools/signing/check-environment-rules.mjs', import.meta.url));

function runScript(environment, variables) {
  return new Promise((resolve, reject) => {
    const env = { ...process.env, GH_TOKEN: 'token', GITHUB_REPOSITORY: 'owner/repo', ...variables };
    const child = spawn(process.execPath, [script, environment], { env });
    let output = '';
    child.stdout.on('data', (chunk) => (output += chunk));
    child.stderr.on('data', (chunk) => (output += chunk));
    child.on('error', reject);
    child.on('close', (code) => resolve({ code, output }));
  });
}

test('the script itself: exit 0 for the expected rules, exit 1 with the reason otherwise', async (t) => {
  const server = createServer((request, response) => {
    const bodies = {
      '/repos/owner/repo/environments/signing': goodEnvironment(),
      '/repos/owner/repo/environments/signing/deployment-branch-policies': goodPolicies(),
    };
    const body = bodies[request.url];
    response.writeHead(body ? 200 : 404, { 'Content-Type': 'application/json' });
    response.end(JSON.stringify(body ?? {}));
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  t.after(() => server.close());
  const url = `http://127.0.0.1:${server.address().port}`;

  const good = await runScript('signing', { GITHUB_API_URL: url });
  assert.equal(good.code, 0, good.output);
  assert.match(good.output, /signing: the rules are as expected/);

  const absent = await runScript('publish-stable', { GITHUB_API_URL: url });
  assert.equal(absent.code, 1, absent.output);
  assert.match(absent.output, /publish-stable: .*does not exist/);

  const noToken = await runScript('signing', { GITHUB_API_URL: url, GH_TOKEN: '' });
  assert.equal(noToken.code, 1, noToken.output);
});

test('a change to a Node script next to the signing scripts runs the Node tests', () => {
  const { needed } = decide(['tools/signing/check-environment-rules.mjs']);
  assert.equal(needed.automation, true);
});

// A path with a link in it: Node then knows the module by another path than the one it was started with.
test('started through a link it still runs its check, and never ends without one', (t) => {
  const folder = mkdtempSync(join(tmpdir(), 'linked-script-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  mkdirSync(join(folder, 'real'));
  copyFileSync(script, join(folder, 'real', 'check-environment-rules.mjs'));
  symlinkSync(join(folder, 'real'), join(folder, 'linked'), 'junction');
  const result = spawnSync(process.execPath, [join(folder, 'linked', 'check-environment-rules.mjs'), 'signing'], {
    encoding: 'utf8',
    env: { ...process.env, GH_TOKEN: '' },
  });
  assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
  assert.match(result.stdout + result.stderr, /token/);
});
