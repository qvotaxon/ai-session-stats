// Issue 824. What release.yml must keep to: nothing is released unless the rules of the release environments are as
// expected, only the stable release is given the secret for the login, by name, and every job works on the commit of
// its run.

import assert from 'node:assert/strict';
import test from 'node:test';

import { isComment, readText, readWorkflow } from './read-workflow.mjs';

const { jobs, text } = readWorkflow('release.yml');
const code = text.split('\n').filter((line) => !isComment(line));

// The lines of one job, without its comments.
function linesOf(id) {
  const from = code.indexOf(`  ${id}:`);
  assert.ok(from >= 0, `the job ${id} exists`);
  const to = code.findIndex((line, at) => at > from && /^ {2}[\w-]+:$/.test(line));
  return code.slice(from, to < 0 ? undefined : to);
}
const needs = (id) => (jobs.get(id).needs ?? '').replace(/^\[|\]$/g, '').split(', ');

test('release-authorization checks both environments, each time and before anything else can happen', () => {
  const job = jobs.get('release-authorization');
  assert.deepEqual(job.permissions, { contents: 'read' });
  assert.deepEqual(
    job.steps.map((step) => step.name ?? step.uses.split('@')[0]),
    ['Verify owner-only release approval is configured', 'actions/checkout', 'Check the rules of the environment publish-stable'],
  );
  const [present, checkout, stable] = job.steps;
  assert.match(present.run, /gh api "repos\/\$GH_REPO\/environments\/release" \| jq -e/);
  assert.equal(checkout.with['persist-credentials'], 'false');
  assert.equal(stable.run, 'node tools/signing/check-environment-rules.mjs publish-stable');
  assert.equal(stable.shell, 'bash');
  assert.deepEqual(stable.env, { GH_TOKEN: '${{ github.token }}' });
  for (const step of job.steps) {
    assert.equal(step.if, undefined, step.name);
    assert.equal(step.continueOnError, undefined, step.name);
  }
  assert.ok(!linesOf('release-authorization').some((line) => line.includes('continue-on-error')));
});

test('no tag, release or preview is made without release-authorization', () => {
  assert.ok(needs('release-please').includes('release-authorization'));
  // Without a status function in their `if`, these run only when every job before them succeeded.
  assert.ok(needs('release').includes('release-please'));
  assert.ok(!/always\(\)|cancelled\(\)|failure\(\)/.test(jobs.get('release').if));
  assert.doesNotMatch(jobs.get('release-please').if, /always\(\)|cancelled\(\)|failure\(\)/);
  assert.ok(needs('preview-metadata').includes('release-authorization'));
  assert.ok(linesOf('preview-metadata').some((line) => line.includes("needs.release-authorization.result == 'success'")));
  assert.deepEqual(needs('preview'), ['preview-metadata']);
});

test('only the job release passes the secret for the login, by its name', () => {
  const release = linesOf('release');
  const at = release.indexOf('    secrets:');
  assert.ok(at >= 0, 'release passes secrets');
  assert.equal(release[at + 1], '      CERTUM_ACCOUNT_ADDRESS: ${{ secrets.CERTUM_ACCOUNT_ADDRESS }}');
  assert.doesNotMatch(release[at + 2] ?? '', /^ {6}/, 'it passes no other secret');
  assert.equal(code.filter((line) => /CERTUM/.test(line)).length, 1);
  assert.ok(!linesOf('preview').some((line) => /secrets/.test(line)), 'preview passes no secret');
  assert.doesNotMatch(code.join('\n'), /secrets:\s*['"]?inherit/);
  const called = readText('.github/workflows/package-release.yml');
  assert.match(called, /\n    secrets:\n      CERTUM_ACCOUNT_ADDRESS:\n        required: false\n/);
});

test('the job release has no name, so the helper that sends the code finds the job sign in it', () => {
  assert.equal(jobs.get('release').name, undefined);
});

test('every checkout in release.yml takes the commit of the run', () => {
  const checkouts = [...jobs].flatMap(([id, job]) =>
    job.steps.filter((step) => /^actions\/checkout@/i.test(step.uses ?? '')).map((step) => [id, step]),
  );
  assert.equal(checkouts.length, code.filter((line) => /actions\/checkout@/i.test(line)).length);
  assert.ok(checkouts.length > 0);
  for (const [id, step] of checkouts) {
    assert.equal(step.with.ref, undefined, id);
    assert.equal(step.with.repository, undefined, id);
  }
});
