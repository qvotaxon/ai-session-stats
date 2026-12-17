// Tests of scripts/claim-cleanup.mjs (the entry point of the Issue claim cleanup workflow, issue #483) and a static
// check of .github/workflows/issue-claim-cleanup.yml. The routine that decides and removes is the one of the weekly
// housekeeping sweep (scripts/issue-housekeeping.mjs); these tests pin how this entry point calls it.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';
import { claimApi } from '../issue-housekeeping.mjs';
import { cleanup } from '../claim-cleanup.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = (...parts) => readFileSync(join(root, ...parts), 'utf8');

const CLAIM_LABEL = 'status:in-progress';
const OWNER = 'qvotaxon';
const CLOSED = '2026-12-10T10:00:00Z';
const BEFORE = '2026-12-09T10:00:00Z';
const AFTER = '2026-12-11T10:00:00Z';

// A fake api. `issue` is what a re-read returns; `events` are the lines EVENTS_JQ prints. Every call is recorded.
function fakeApi({ issue = {}, events = [`labeled ${BEFORE}`, `closed ${CLOSED}`], removeError, reread } = {}) {
  const calls = [];
  const base = { number: 7, state: 'closed', user: OWNER, labels: [CLAIM_LABEL, 'type:task'], pull_request: false, ...issue };
  let removed = false;
  return {
    calls,
    getIssue(number) {
      calls.push(['getIssue', number]);
      if (removed && reread) return { ...base, ...reread };
      if (removeError && calls.some((call) => call[0] === 'removeLabel')) return { ...base, ...(reread ?? {}) };
      return base;
    },
    events(number) {
      calls.push(['events', number]);
      return `${events.join('\n')}\n`;
    },
    removeLabel(number) {
      calls.push(['removeLabel', number]);
      if (removeError) throw removeError;
      removed = true;
      return '';
    },
    listClosedClaimed() {
      calls.push(['list']);
      throw new Error('the cleanup never lists');
    },
  };
}

const EVENT_LIVE = { REPOSITORY: 'o/r', ISSUE_NUMBER: '7', EVENT_NAME: 'issues', VAR_DRY_RUN: 'false', REPO_OWNER: OWNER };
const MANUAL_LIVE = { REPOSITORY: 'o/r', ISSUE_NUMBER: '7', EVENT_NAME: 'workflow_dispatch', INPUT_DRY_RUN: 'false', REPO_OWNER: OWNER };
const run = (env, api) => {
  const lines = [];
  const result = cleanup({ env, api, log: (line) => lines.push(line) });
  return { ...result, lines, text: lines.join('\n') };
};
const writes = (api) => api.calls.filter((call) => call[0] === 'removeLabel');

test('live event run: one removal for the closed issue, no events read, exit 0', () => {
  const api = fakeApi();
  const { exitCode, text } = run(EVENT_LIVE, api);
  assert.equal(exitCode, 0);
  assert.deepEqual(writes(api), [['removeLabel', 7]]);
  assert.equal(api.calls.some((call) => call[0] === 'events'), false, 'event runs saw the label at close and read no events');
  assert.match(text, /#7: removed status:in-progress/);
});

test('dry event run: variable unset, empty, other or upper case writes nothing and says would remove', () => {
  for (const varDryRun of [undefined, '', 'true', '0', 'FALSE', 'False']) {
    const api = fakeApi();
    const { exitCode, text } = run({ ...EVENT_LIVE, VAR_DRY_RUN: varDryRun }, api);
    assert.equal(exitCode, 0, String(varDryRun));
    assert.equal(writes(api).length, 0, `variable ${JSON.stringify(varDryRun)} is dry`);
    assert.match(text, /#7: would remove status:in-progress/);
    assert.match(text, /dry because the variable ISSUE_CLAIM_CLEANUP_DRY_RUN is not exactly false/);
  }
});

test('the input dry_run of a manual run governs, the variable does not; only exactly false is live', () => {
  for (const input of [undefined, '', 'true', 'FALSE', '0']) {
    const api = fakeApi();
    const { text } = run({ ...MANUAL_LIVE, INPUT_DRY_RUN: input, VAR_DRY_RUN: 'false' }, api);
    assert.equal(writes(api).length, 0, `input ${JSON.stringify(input)} is dry even with the variable false`);
    assert.match(text, /dry because the input dry_run is not false/);
  }
  const live = fakeApi();
  run({ ...MANUAL_LIVE, VAR_DRY_RUN: 'true' }, live);
  assert.equal(writes(live).length, 1, 'the variable does not make a manual run dry');
});

test('ISSUE_NUMBER must be digits only: exit 2 and no API call', () => {
  for (const value of [undefined, '', '7a', '-7', '7 8', '7;id', '1.5', '٣']) {
    const api = fakeApi();
    const { exitCode } = run({ ...EVENT_LIVE, ISSUE_NUMBER: value }, api);
    assert.equal(exitCode, 2, String(value));
    assert.equal(api.calls.length, 0, `no call for ${JSON.stringify(value)}`);
  }
});

test('REPO_OWNER is required: exit 2 and no API call', () => {
  const api = fakeApi();
  assert.equal(run({ ...EVENT_LIVE, REPO_OWNER: '' }, api).exitCode, 2);
  assert.equal(api.calls.length, 0);
});

test('the issue is re-read first, and the only write goes to that issue', () => {
  const api = fakeApi();
  run(EVENT_LIVE, api);
  assert.deepEqual(api.calls[0], ['getIssue', 7]);
  assert.ok(api.calls.every((call) => call[1] === 7), 'every call names issue 7');
  assert.equal(api.calls.some((call) => call[0] === 'list'), false);
});

test('skips without a write and exits 0: label absent, reopened, another author, pull request', () => {
  const cases = [
    [{ labels: ['type:task'] }, /label absent/],
    [{ state: 'open' }, /open/],
    [{ user: 'someone-else' }, /not the owner's/],
    [{ pull_request: true }, /pull request/],
  ];
  for (const [issue, reason] of cases) {
    const api = fakeApi({ issue });
    const { exitCode, text } = run(EVENT_LIVE, api);
    assert.equal(exitCode, 0, text);
    assert.equal(writes(api).length, 0, text);
    assert.match(text, reason);
  }
});

test('an absent label is a no change, not a failure', () => {
  const { exitCode, text } = run(EVENT_LIVE, fakeApi({ issue: { labels: [] } }));
  assert.equal(exitCode, 0);
  assert.match(text, /#7: no change/);
});

test('a manual run reads the events and leaves a label added after the last close (held)', () => {
  const api = fakeApi({ events: [`closed ${CLOSED}`, `labeled ${AFTER}`] });
  const { exitCode, text } = run(MANUAL_LIVE, api);
  assert.equal(exitCode, 0);
  assert.equal(writes(api).length, 0);
  assert.ok(api.calls.some((call) => call[0] === 'events'), 'a manual run reads events');
  assert.match(text, /#7: held/);
});

test('a manual run removes a label added before the last close', () => {
  const api = fakeApi();
  run(MANUAL_LIVE, api);
  assert.deepEqual(writes(api), [['removeLabel', 7]]);
});

test('an event run does not read events: a label added after the close in the events does not hold it', () => {
  const api = fakeApi({ events: [`closed ${CLOSED}`, `labeled ${AFTER}`] });
  run(EVENT_LIVE, api);
  assert.equal(writes(api).length, 1);
});

test('a failed removal whose label is gone at the re-read is already absent, exit 0', () => {
  const error = Object.assign(new Error('x'), { stderr: 'gh: Label does not exist (HTTP 404)' });
  const api = fakeApi({ removeError: error, reread: { labels: ['type:task'] } });
  const { exitCode, text } = run(EVENT_LIVE, api);
  assert.equal(exitCode, 0);
  assert.match(text, /#7: already absent/);
});

test('a failed removal with the label still there exits 1 and names the class, not the stderr', () => {
  const error = Object.assign(new Error('x'), { stderr: 'gh: server error (HTTP 500) secret-detail' });
  const { exitCode, text } = run(EVENT_LIVE, fakeApi({ removeError: error }));
  assert.equal(exitCode, 1);
  assert.match(text, /#7: failed \(HTTP 500\)/);
  assert.doesNotMatch(text, /secret-detail/);
});

test('a rate limit exits 1 without a second write', () => {
  const error = Object.assign(new Error('x'), { stderr: 'HTTP 429' });
  const api = fakeApi({ removeError: error });
  const { exitCode, text } = run(EVENT_LIVE, api);
  assert.equal(exitCode, 1);
  assert.equal(writes(api).length, 1);
  assert.match(text, /rate-limited/);
});

test('a failed re-read exits 1 and writes nothing', () => {
  const api = fakeApi();
  api.getIssue = () => {
    throw Object.assign(new Error('x'), { stderr: 'HTTP 502' });
  };
  const { exitCode } = run(EVENT_LIVE, api);
  assert.equal(exitCode, 1);
  assert.equal(writes(api).length, 0);
});

test('the real api removes with a one-label DELETE of the encoded label and nothing else', () => {
  const seen = [];
  const api = claimApi('o/r', (args) => {
    seen.push(args);
    if (args.includes('DELETE')) return '';
    return JSON.stringify({ number: 7, state: 'closed', user: OWNER, labels: [CLAIM_LABEL], pull_request: false });
  });
  const result = cleanup({ env: EVENT_LIVE, api, log: () => {} });
  assert.equal(result.exitCode, 0);
  const deletes = seen.filter((args) => args.includes('DELETE'));
  assert.deepEqual(deletes, [['api', '--method', 'DELETE', 'repos/o/r/issues/7/labels/status%3Ain-progress']]);
  assert.equal(seen.some((args) => args.some((arg) => /\b(body|title)\b/.test(arg) && !/jq/.test(arg))), false);
});

test('the summary file gets the same lines, never a title or a body', () => {
  const written = [];
  const result = cleanup({ env: EVENT_LIVE, api: fakeApi(), log: () => {}, writeSummary: (text) => written.push(text) });
  assert.equal(result.exitCode, 0);
  assert.match(written.join('\n'), /Claim cleanup/);
  assert.match(written.join('\n'), /#7: removed status:in-progress/);
});

// ---- the entry point source: comments are documentation, so they are stripped before any pin ----

const stripComments = (text) => text.split(/\r?\n/).filter((line) => !/^\s*(\/\/|#)/.test(line)).join('\n');
const count = (text, needle) => text.split(needle).length - 1;
const SCRIPT = stripComments(read('scripts', 'claim-cleanup.mjs'));

test('source: the entry point reuses the housekeeping routine and switch rule, and defines none of its own', () => {
  assert.equal(count(SCRIPT, "from './issue-housekeeping.mjs'"), 1);
  assert.equal(count(SCRIPT, 'removeClaimIfClosed('), 1);
  assert.equal(count(SCRIPT, 'resolveDryRun('), 1);
  assert.equal(count(SCRIPT, 'claimApi('), 1);
  assert.equal(count(SCRIPT, "'DELETE'"), 0, 'the removal itself lives in claimApi');
  assert.equal(count(SCRIPT, 'execFileSync'), 0);
  assert.equal(count(SCRIPT, 'unblock-issues'), 0, 'not the unblock switch rule');
});

// ---- the workflow ----

const WORKFLOW = read('.github', 'workflows', 'issue-claim-cleanup.yml');
const lines = stripComments(WORKFLOW).split(/\r?\n/).filter((line) => line.trim() !== '');

function topBlock(name) {
  const start = lines.findIndex((line) => line === `${name}:`);
  assert.ok(start >= 0, `${name}: exists`);
  const end = lines.findIndex((line, index) => index > start && /^\S/.test(line));
  return lines.slice(start + 1, end === -1 ? undefined : end);
}
const job = () => {
  const block = topBlock('jobs');
  assert.deepEqual(block.filter((line) => /^ {2}\S/.test(line)), ['  cleanup:'], 'exactly one job, cleanup');
  return block.slice(1);
};
const JOB_TEXT = () => job().join('\n');
// The lines of a mapping directly under a job key at four spaces.
function jobMap(key) {
  const block = job();
  const start = block.findIndex((line) => line === `    ${key}:` || line.startsWith(`    ${key}: `));
  assert.ok(start >= 0, `job has ${key}`);
  const end = block.findIndex((line, index) => index > start && /^ {4}\S/.test(line));
  return block.slice(start + 1, end === -1 ? undefined : end);
}
function steps() {
  const block = jobMap('steps');
  const result = [];
  for (const line of block) {
    if (line.startsWith('      - ')) result.push([line]);
    else result.at(-1).push(line);
  }
  return result;
}

test('workflow: triggers are issues closed and workflow_dispatch with issue (string, required) and dry_run (boolean, default true)', () => {
  const on = topBlock('on');
  assert.deepEqual(on.filter((line) => /^ {2}\S/.test(line)), ['  issues:', '  workflow_dispatch:']);
  assert.deepEqual(on.filter((line) => line.includes('types:')), ['    types: [closed]']);
  const text = on.join('\n');
  assert.match(text, /\n {6}issue:\n(?: {8}.+\n)*? {8}type: string\n(?: {8}.+\n)*? {8}required: true/);
  assert.match(text, /\n {6}dry_run:\n(?: {8}.+\n)*? {8}type: boolean\n(?: {8}.+\n)*? {8}default: true/);
});

test('workflow: permissions are empty at the top and exactly contents read and issues write on the job', () => {
  assert.equal(count(stripComments(WORKFLOW), '\npermissions: {}\n'), 1);
  assert.deepEqual(jobMap('permissions'), ['      contents: read', '      issues: write']);
  assert.equal(count(stripComments(WORKFLOW), 'permissions:'), 2);
});

test('workflow: the job if checks manual run, kill switch, owner authorship and the label, each once', () => {
  const condition = jobMap('if').join(' ').replace(/\s+/g, ' ').trim();
  assert.equal(count(condition, "github.event_name == 'workflow_dispatch'"), 1);
  assert.equal(count(condition, "vars.ISSUE_MANAGEMENT_ENABLED == 'true'"), 1);
  assert.equal(count(condition, 'github.event.issue.user.login == github.repository_owner'), 1);
  assert.equal(count(condition, "contains(github.event.issue.labels.*.name, 'status:in-progress')"), 1);
  assert.equal(count(condition, '||'), 1, 'one alternative: manual or the event conditions');
  assert.equal(count(condition, '&&'), 2, 'the three event conditions are all required');
  assert.match(condition, /^github\.event_name == 'workflow_dispatch' \|\| \(.*\)$/);
});

test('workflow: concurrency is per issue and never cancels', () => {
  assert.deepEqual(jobMap('concurrency'), [
    '      group: issue-claim-cleanup-${{ github.event.issue.number || inputs.issue }}',
    '      cancel-in-progress: false',
  ]);
});

test('workflow: every ${{ }} expression is pinned to its place, so a new one anywhere fails', () => {
  // The RAW text, comments included: inside a `run: |` block a line starting with # is script text, and Actions still
  // substitutes ${{ }} in it. So a YAML comment that contains an expression fails here too; word comments without one.
  const text = WORKFLOW;
  assert.equal(count(text, '${{'), 8, 'one in the concurrency group and seven in the env of the script step');
  const expected = [
    '      group: issue-claim-cleanup-${{ github.event.issue.number || inputs.issue }}',
    '          GH_TOKEN: ${{ github.token }}',
    '          REPOSITORY: ${{ github.repository }}',
    '          REPO_OWNER: ${{ github.repository_owner }}',
    '          ISSUE_NUMBER: ${{ github.event.issue.number || inputs.issue }}',
    '          EVENT_NAME: ${{ github.event_name }}',
    '          INPUT_DRY_RUN: ${{ inputs.dry_run }}',
    '          VAR_DRY_RUN: ${{ vars.ISSUE_CLAIM_CLEANUP_DRY_RUN }}',
  ];
  assert.deepEqual(text.split(/\r?\n/).filter((line) => line.includes('${{')), expected);
  // The expressions of the env belong to the script step, the others have none.
  assert.equal(count(steps().at(-1).join('\n'), '${{'), 7);
  assert.equal(count(jobMap('concurrency').join('\n'), '${{'), 1);
});

test('workflow: no run value holds an expression, block scalars included, and no title, body or whole event payload is read', () => {
  const text = WORKFLOW; // raw, comments included, for the reason given in the test above
  for (const step of steps()) {
    const at = step.findIndex((line) => /^ {8}run:/.test(line));
    if (at === -1) continue;
    // The run value: its key line and every following line indented deeper than the key (a block scalar).
    const value = [step[at]];
    for (const line of step.slice(at + 1)) {
      if (!/^ {9,}\S/.test(line)) break;
      value.push(line);
    }
    assert.equal(count(value.join('\n'), '${{'), 0, `no expression in the run value of ${step[0]}`);
  }
  for (const forbidden of ['issue.title', 'issue.body', 'github.event.issue[', 'toJSON(github.event', 'github.event.issue }}', 'github.event }}']) {
    assert.equal(count(text, forbidden), 0, forbidden);
  }
  assert.equal(count(text, 'github.event.issue.labels'), 1, 'only the if reads the labels');
});

test('workflow: actions are pinned to a full SHA, nothing else is used, credentials are not persisted', () => {
  const uses = lines.filter((line) => /\buses:/.test(line)).map((line) => line.trim());
  assert.deepEqual(uses, [
    '- uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1',
    '- uses: actions/setup-node@8fccf151e3ba8038c300f83b40c8fd1e94f9c5ce # v7.2.0',
  ]);
  const text = stripComments(WORKFLOW);
  assert.equal(count(text, 'persist-credentials: false'), 1);
  assert.equal(count(text, 'persist-credentials: true'), 0);
});

test('workflow: the unit tests run as the first step after setup, then the script with the pinned env', () => {
  const list = steps();
  const index = list.findIndex((step) => step.some((line) => line.includes('node --test scripts/tests/issue-claim-cleanup.test.mjs')));
  assert.equal(list.length, 4);
  assert.equal(index, 2, 'checkout, setup-node, then the tests');
  const script = list[3];
  assert.ok(script.some((line) => line.trim() === 'run: node scripts/claim-cleanup.mjs'));
  const env = Object.fromEntries(script.map((line) => /^ {10}([A-Z_]+): (.*)$/.exec(line)).filter(Boolean).map((m) => [m[1], m[2]]));
  assert.deepEqual(env, {
    GH_TOKEN: '${{ github.token }}',
    REPOSITORY: '${{ github.repository }}',
    REPO_OWNER: '${{ github.repository_owner }}',
    ISSUE_NUMBER: '${{ github.event.issue.number || inputs.issue }}',
    EVENT_NAME: '${{ github.event_name }}',
    INPUT_DRY_RUN: '${{ inputs.dry_run }}',
    VAR_DRY_RUN: '${{ vars.ISSUE_CLAIM_CLEANUP_DRY_RUN }}',
  });
  assert.equal(count(JOB_TEXT(), 'secrets.'), 0);
  assert.equal(count(JOB_TEXT(), 'timeout-minutes: 5'), 1);
});

test('ci.yml runs this test file', () => {
  const ci = stripComments(read('.github', 'workflows', 'ci.yml'));
  assert.equal(count(ci, 'node --test scripts/tests/issue-claim-cleanup.test.mjs'), 1);
});

// ---- the docs ----

test('docs: Scope points to Claim cleanup, and Scope and Claim cleanup are byte-identical in AGENTS.md and CONTRIBUTING.md', () => {
  const bullet = (file, name) => read(file).split(/\r?\n/).filter((line) => line.startsWith(`- **${name}`));
  for (const name of ['Scope.', 'Claim cleanup.']) {
    const agents = bullet('AGENTS.md', name);
    const contributing = bullet('CONTRIBUTING.md', name);
    assert.equal(agents.length, 1, `${name} once in AGENTS.md`);
    assert.deepEqual(agents, contributing, `${name} identical`);
  }
  assert.match(bullet('AGENTS.md', 'Scope.')[0], /"Claim cleanup" bullet/);
  for (const file of ['AGENTS.md', 'CONTRIBUTING.md']) {
    const all = read(file).split(/\r?\n/);
    const sweep = all.findIndex((line) => line.startsWith('- **Claim sweep.'));
    assert.ok(all[sweep + 1].startsWith('- **Claim cleanup.'), `${file}: directly after Claim sweep`);
  }
});
