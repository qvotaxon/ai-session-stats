import assert from 'node:assert/strict';
import { copyFileSync, linkSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, join } from 'node:path';
import { test } from 'node:test';
import * as blockers from '../external-blockers.mjs';
import {
  applyUpstream as applyUpstreamDry,
  applyWatch as applyWatchDry,
  BLOCKER_LIST_LIMIT,
  DRY_RUN_ARTIFACT,
  MAX_CLOSURES_PER_RUN,
  MAX_WATCH_MATCHES,
  writeSummary,
  ghApi,
  resolveDryRun,
  classifyUpstream,
  closuresLeft,
  collectedWindow,
  collect,
  commentBody,
  heldLabels,
  main,
  otherBlockers,
  isEligible,
  isMatchable,
  isWholeLineQuote,
  closeWhenUnblocked,
  localDependsOn,
  parseBlockers,
  parseReleaseUrl,
  sinceDate,
} from '../external-blockers.mjs';

const REPO = 'owner/repo';
const OWNER = 'owner';

// The library functions are dry unless told otherwise; the older tests below exercise the live path.
const applyUpstream = (options) => applyUpstreamDry({ dryRun: false, ...options });
const applyWatch = (options) => applyWatchDry({ dryRun: false, ...options });

function issue(number, body, { author = OWNER, labels = ['blocked:external'], state = 'open' } = {}) {
  return { number, title: `issue ${number}`, body, state, user: { login: author }, labels: labels.map((name) => ({ name })) };
}

// A fake gh api: routes are exact paths; every call is recorded.
function fakeApi(routes) {
  const calls = [];
  const api = (path, opts = {}) => {
    calls.push({ path, method: opts.method ?? 'GET', fields: opts.fields });
    const key = path.split('?')[0];
    if ((key.endsWith('/events') || key.endsWith('/dependencies/blocked_by')) && !(key in routes) && !(path in routes)) return [];
    if (!(key in routes) && !(path in routes)) {
      if ((opts.method ?? 'GET') !== 'GET') return null;
      throw new Error(`no route ${path}`);
    }
    const r = path in routes ? routes[path] : routes[key];
    return typeof r === 'function' ? r() : r;
  };
  api.calls = calls;
  api.writes = () => calls.filter((c) => c.method !== 'GET').map((c) => `${c.method} ${c.path}`);
  return api;
}

const LIST = `repos/${REPO}/issues?state=open&labels=blocked%3Aexternal&creator=owner&per_page=100`;

test('parseBlockers finds upstream links and Watch for lines, ignores this repo, fences and quotes', () => {
  const body = [
    'Context',
    '- Upstream: https://github.com/vendor/tool/issues/12',
    '- also vendor/other#5',
    '- local https://github.com/owner/repo/issues/9',
    '> https://github.com/quoted/x/issues/1',
    '```',
    'Watch for: fenced',
    '```',
    '**Watch for:** a licence field in the CLI',
  ].join('\n');
  const r = parseBlockers(body, REPO);
  assert.deepEqual(r.upstream, [
    { repo: 'vendor/tool', number: 12 },
    { repo: 'vendor/other', number: 5 },
  ]);
  assert.deepEqual(r.watch, ['a licence field in the CLI']);
});

test('classifyUpstream: completed and merged resolve, other closures need a human', () => {
  assert.equal(classifyUpstream({ state: 'open' }), 'open');
  assert.equal(classifyUpstream({ state: 'closed', state_reason: 'completed' }), 'resolved');
  assert.equal(classifyUpstream({ state: 'closed', state_reason: 'not_planned' }), 'check');
  assert.equal(classifyUpstream({ state: 'closed', pull_request: { merged_at: '2026-01-01T00:00:00Z' } }), 'resolved');
  assert.equal(classifyUpstream({ state: 'closed', pull_request: { merged_at: null } }), 'check');
});

test('isEligible requires open, the owner as author and the label; a pull request never qualifies', () => {
  assert.equal(isEligible(issue(1, ''), OWNER), true);
  assert.equal(isEligible(issue(1, '', { author: 'someone' }), OWNER), false);
  assert.equal(isEligible(issue(1, '', { labels: [] }), OWNER), false);
  assert.equal(isEligible(issue(1, '', { state: 'closed' }), OWNER), false);
  assert.equal(isEligible({ ...issue(1, ''), pull_request: {} }, OWNER), false);
});

test('parseReleaseUrl accepts only release pages of the watched repositories', () => {
  assert.deepEqual(parseReleaseUrl('https://github.com/anthropics/claude-code/releases/tag/v2.1.0'), { repo: 'anthropics/claude-code', tag: 'v2.1.0' });
  assert.equal(parseReleaseUrl('https://github.com/evil/repo/releases/tag/v1'), null);
  assert.equal(parseReleaseUrl('https://example.com/anthropics/claude-code/releases/tag/v1'), null);
  assert.equal(parseReleaseUrl('https://github.com/github/copilot-cli/releases/tag/v1/../x'), null);
});

test('marked issue and local dependencies are read from the owner text only', () => {
  assert.equal(closeWhenUnblocked('Close when unblocked: yes'), true);
  assert.equal(closeWhenUnblocked('> Close when unblocked: yes'), false);
  assert.equal(closeWhenUnblocked('nothing'), false);
  assert.deepEqual(localDependsOn('**Depends on:** #5, #7\n> Depends on: #99'), [5, 7]);
});

test('commentBody starts with the marker and ends with the workflow line and hidden id', () => {
  const lines = commentBody(['a'], 'https://x/run/1').split('\n');
  assert.equal(lines[0], 'Filed by issue-management workflow');
  assert.equal(lines.at(-2), 'Generated by the issue-external-blockers workflow: https://x/run/1');
  assert.equal(lines.at(-1), '<!-- gh-aw-workflow-id: issue-external-blockers -->');
});

test('applyUpstream resolves a completed upstream: comment, both labels, no close for a normal issue', () => {
  const api = fakeApi({
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12', { labels: ['blocked:external', 'status:blocked'] })],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/dependencies/blocked_by`]: [{ number: 3, state: 'closed', state_reason: 'completed' }],
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER, runUrl: 'https://x/run/1' });
  assert.deepEqual(r.resolved.map((x) => x.issue), [10]);
  assert.deepEqual(api.writes(), [
    `DELETE repos/${REPO}/issues/10/labels/blocked%3Aexternal`,
    `DELETE repos/${REPO}/issues/10/labels/status%3Ablocked`,
    `POST repos/${REPO}/issues/10/comments`,
  ]);
  assert.match(api.calls.find((c) => c.method === 'POST').fields.body, /^Filed by issue-management workflow\n/);
});

test('applyUpstream keeps status:blocked when another dependency is still open', () => {
  const api = fakeApi({
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12', { labels: ['blocked:external', 'status:blocked'] })],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/dependencies/blocked_by`]: [{ number: 3, state: 'open' }],
  });
  applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.ok(!api.writes().some((w) => w.includes('status%3Ablocked')));
});

test('applyUpstream leaves an open upstream, a not-planned upstream and a Watch-for issue alone', () => {
  const api = fakeApi({
    [LIST]: [
      issue(1, 'https://github.com/vendor/tool/issues/1'),
      issue(2, 'https://github.com/vendor/tool/issues/2'),
      issue(3, 'https://github.com/vendor/tool/issues/4\nWatch for: x'),
    ],
    'repos/vendor/tool/issues/1': { state: 'open' },
    'repos/vendor/tool/issues/2': { state: 'closed', state_reason: 'not_planned' },
    'repos/vendor/tool/issues/4': { state: 'closed', state_reason: 'completed' },
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.deepEqual(api.writes(), []);
  assert.deepEqual(r.check.map((c) => c.issue), [2]);
  assert.deepEqual(r.waiting.map((c) => c.issue), [1, 3]);
});

test('applyUpstream closes at most one marked issue per run, as completed', () => {
  const body = 'https://github.com/vendor/tool/issues/12\nClose when unblocked: yes';
  const api = fakeApi({
    [LIST]: [issue(10, body), issue(11, body)],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER });
  const closes = api.calls.filter((c) => c.method === 'PATCH');
  assert.equal(closes.length, 1);
  assert.deepEqual(closes[0].fields, { state: 'closed', state_reason: 'completed' });
  assert.deepEqual(r.resolved.map((x) => x.issue), [10]);
  assert.deepEqual(r.waiting.map((x) => x.issue), [11]);
});

test('applyUpstream ignores issues by anyone else even if the listing returns them', () => {
  const api = fakeApi({
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12', { author: 'stranger' })],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
  });
  applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.deepEqual(api.writes(), []);
});

test('collect returns Watch-for issues and releases since the last run, and nothing when nobody watches', () => {
  const releases = [
    { tag_name: 'v2', html_url: 'u2', published_at: '2026-12-03T00:00:00Z', body: 'new', draft: false },
    { tag_name: 'v1', html_url: 'u1', published_at: '2026-11-01T00:00:00Z', body: 'old', draft: false },
  ];
  const api = fakeApi({
    [LIST]: [issue(1, 'Watch for: licence info'), issue(2, 'no markers')],
    'repos/anthropics/claude-code/releases': releases,
    'repos/github/copilot-cli/releases': [],
  });
  const r = collect({ api, repo: REPO, owner: OWNER, since: '2026-12-01T00:00:00Z' });
  assert.deepEqual(r.watching.map((w) => w.issue), [1]);
  assert.deepEqual(r.releases.map((x) => x.tag), ['v2']);
  const none = collect({ api: fakeApi({ [LIST]: [issue(2, 'x')] }), repo: REPO, owner: OWNER, since: 's' });
  assert.deepEqual(none, { since: 's', watching: [], releases: [] });
});

const REL = 'https://github.com/anthropics/claude-code/releases/tag/v2';
const NOTE = 'Adds licence type to the status output';
const WIN = [{ repo: 'anthropics/claude-code', tag: 'v2' }];
function collectedFile() {
  const file = join(mkdtempSync(join(tmpdir(), 'eb-')), 'blockers.json');
  writeFileSync(file, JSON.stringify({ releases: WIN }));
  return file;
}
const relRoutes = (notes) => ({ 'repos/anthropics/claude-code/releases/tags/v2': { body: notes } });
const watchItem = (extra = {}) => ({ type: 'watch_match', issue_number: 5, certainty: 'certain', release_url: REL, quote: NOTE, explanation: 'x', ...extra });

test('applyWatch acts on a certain match whose quote is verbatim in the release notes', () => {
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info', { labels: ['blocked:external'] }), ...relRoutes(NOTE) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: [watchItem()] });
  assert.deepEqual(r.resolved.map((x) => x.issue), [5]);
  const body = api.calls.find((c) => c.method === 'POST').fields.body;
  assert.match(body, /^Filed by issue-management workflow\n/);
  assert.match(body, /Release: https:\/\/github.com\/anthropics\/claude-code\/releases\/tag\/v2/);
});

test('applyWatch never acts on an uncertain or unverified match: it goes to the check list', () => {
  const base = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes('unrelated notes') };
  for (const item of [watchItem({ certainty: 'possible' }), watchItem(), watchItem({ release_url: 'https://github.com/evil/x/releases/tag/v1' }), watchItem({ quote: '' })]) {
    const api = fakeApi(base);
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [item] });
    assert.deepEqual(api.writes(), []);
    assert.equal(r.check.length, 1);
    assert.equal(r.resolved.length, 0);
  }
});

test('applyWatch refuses an issue by another author, an unlabelled issue, and an issue with two Watch-for lines', () => {
  for (const i of [issue(5, 'Watch for: a', { author: 'stranger' }), issue(5, 'Watch for: a', { labels: [] })]) {
    const api = fakeApi({ [`repos/${REPO}/issues/5`]: i, ...relRoutes(NOTE) });
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()] });
    assert.deepEqual(api.writes(), []);
    assert.deepEqual(r, { dryRun: false, resolved: [], check: [], held: [], failed: [], skipped: [{ issue: 5, reason: blockers.REASON.notEligible }] }, 'no longer skipped silently (#485)');
  }
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: a\nWatch for: b'), ...relRoutes(NOTE) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()] });
  assert.deepEqual(api.writes(), []);
  assert.equal(r.check.length, 1);
});

test('applyWatch closes at most one marked issue and handles an issue once', () => {
  const tracker = (n) => issue(n, 'Watch for: licence info\nClose when unblocked: yes');
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: tracker(5), [`repos/${REPO}/issues/6`]: tracker(6), ...relRoutes(NOTE) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem(), watchItem(), watchItem({ issue_number: 6 })] });
  assert.equal(api.calls.filter((c) => c.method === 'PATCH').length, 1);
  assert.deepEqual(r.resolved.map((x) => x.issue), [5]);
  assert.deepEqual(r.check.map((x) => x.issue), [6]);
});

test('isMatchable is true only with a Watch-for issue and a new release', () => {
  assert.equal(isMatchable({ watching: [{}], releases: [{}] }), true);
  assert.equal(isMatchable({ watching: [], releases: [{}] }), false);
  assert.equal(isMatchable({ watching: [{}], releases: [] }), false);
  assert.equal(isMatchable(null), false);
});

test('sinceDate uses the last successful run, else a 14 day look-back', () => {
  const ok = fakeApi({ [`repos/${REPO}/actions/workflows/w.yml/runs`]: { workflow_runs: [{ id: 7, created_at: '2026-12-01T00:00:00Z' }] }, [`repos/${REPO}/actions/runs/7/artifacts`]: { artifacts: [] } });
  assert.equal(sinceDate(ok, REPO, 'w.yml'), '2026-12-01T00:00:00Z');
  const none = fakeApi({ [`repos/${REPO}/actions/workflows/w.yml/runs`]: { workflow_runs: [] } });
  assert.equal(sinceDate(none, REPO, 'w.yml', new Date('2026-12-15T00:00:00Z')), '2026-12-01T00:00:00.000Z');
});

const ev = (event, label, actor) => ({ event, label: { name: label }, actor: { login: actor } });
const BOT = 'github-actions[bot]';
const boom = () => {
  throw new Error('boom');
};

test('heldLabels: owner re-adds or re-removes after the workflow acted are held; workflow-set and owner-filed are managed', () => {
  assert.deepEqual([...heldLabels([ev('labeled', 'blocked:external', OWNER), ev('unlabeled', 'blocked:external', BOT), ev('labeled', 'blocked:external', OWNER)], OWNER)], ['blocked:external']);
  assert.deepEqual([...heldLabels([ev('labeled', 'status:blocked', BOT), ev('unlabeled', 'status:blocked', OWNER)], OWNER)], ['status:blocked']);
  assert.deepEqual([...heldLabels([ev('labeled', 'status:blocked', BOT)], OWNER)], []);
  assert.deepEqual([...heldLabels([ev('labeled', 'blocked:external', OWNER)], OWNER)], []);
  assert.deepEqual([...heldLabels([ev('labeled', 'blocked:external', OWNER), ev('unlabeled', 'blocked:external', OWNER), ev('labeled', 'blocked:external', OWNER)], OWNER)], []);
});

test('applyUpstream leaves an issue alone, with no comment and no closure, when the owner re-added blocked:external', () => {
  const body = 'https://github.com/vendor/tool/issues/12\nClose when unblocked: yes';
  const api = fakeApi({
    [LIST]: [issue(10, body)],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/events`]: [ev('unlabeled', 'blocked:external', BOT), ev('labeled', 'blocked:external', OWNER)],
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.deepEqual(api.writes(), []);
  assert.deepEqual(r.held.map((h) => h.issue), [10]);
  assert.equal(r.closuresUsed, 0);
});

test('applyUpstream keeps status:blocked when the owner set it by hand after the workflow, but still resolves blocked:external', () => {
  const api = fakeApi({
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12', { labels: ['blocked:external', 'status:blocked'] })],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/events`]: [ev('unlabeled', 'status:blocked', BOT), ev('labeled', 'status:blocked', OWNER)],
    [`repos/${REPO}/issues/10/dependencies/blocked_by`]: [],
  });
  applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.deepEqual(api.writes(), [`DELETE repos/${REPO}/issues/10/labels/blocked%3Aexternal`, `POST repos/${REPO}/issues/10/comments`]);
});

test('otherBlockers: only a blocker closed as completed lets status:blocked go', () => {
  const route = (deps) => fakeApi({ [`repos/${REPO}/issues/10/dependencies/blocked_by`]: deps, [`repos/${REPO}/issues/7`]: { state: 'closed', state_reason: 'not_planned' } });
  const i = issue(10, '');
  assert.equal(otherBlockers(route([{ state: 'closed', state_reason: 'completed' }]), REPO, i), false);
  assert.equal(otherBlockers(route([{ state: 'closed', state_reason: 'not_planned' }]), REPO, i), true);
  assert.equal(otherBlockers(route([{ state: 'open' }]), REPO, i), true);
  assert.equal(otherBlockers(route([]), REPO, issue(10, 'Depends on: #7')), true);
  assert.equal(otherBlockers(fakeApi({ [`repos/${REPO}/issues/10/dependencies/blocked_by`]: boom }), REPO, i), true);
});

test('a failing write is recorded per issue, the next issue is still handled, and no comment follows a failed label write', () => {
  const body = 'https://github.com/vendor/tool/issues/12';
  const api = fakeApi({
    [LIST]: [issue(10, body), issue(11, body)],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/labels/blocked%3Aexternal`]: boom,
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER });
  assert.deepEqual(r.failed.map((f) => f.issue), [10]);
  assert.deepEqual(r.resolved.map((x) => x.issue), [11]);
  assert.ok(!api.writes().includes(`POST repos/${REPO}/issues/10/comments`));
});

test('closuresLeft and applyWatch share one closure limit per run', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const file = join(dir, 'up.json');
  assert.equal(closuresLeft(join(dir, 'missing.json')), 0);
  writeFileSync(file, JSON.stringify({ closuresUsed: 0 }));
  assert.equal(closuresLeft(file), 1);
  writeFileSync(file, JSON.stringify({ closuresUsed: 1 }));
  assert.equal(closuresLeft(file), 0);
  writeFileSync(file, 'not json');
  assert.equal(closuresLeft(file), 0);
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info\nClose when unblocked: yes'), ...relRoutes(NOTE) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()], closures: 0 });
  assert.deepEqual(api.writes(), []);
  assert.deepEqual(r.check.map((c) => c.reason), ['closure limit reached']);
});

function runMain(mode, routes, extraEnv = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  // A manual run with dry_run=false by default, so the older tests exercise the live path.
  const env = { GITHUB_REPOSITORY: REPO, GITHUB_REPOSITORY_OWNER: OWNER, EVENT_NAME: 'workflow_dispatch', INPUT_DRY_RUN: 'false', BLOCKERS_OUT: join(dir, 'out.json'), GITHUB_OUTPUT: join(dir, 'gh-output'), ...extraEnv };
  writeFileSync(env.GITHUB_OUTPUT, '');
  const api = fakeApi(routes);
  const code = main(mode, env, api);
  return { code, calls: api.calls, output: readFileSync(env.GITHUB_OUTPUT, 'utf8'), out: JSON.parse(readFileSync(env.BLOCKERS_OUT, 'utf8')) };
}

test('main collect sets matchable=true only with a Watch-for issue and a new release (this output gates the agent job)', () => {
  const runs = { [`repos/${REPO}/actions/workflows/issue-external-blockers.lock.yml/runs`]: { workflow_runs: [{ created_at: '2026-12-01T00:00:00Z' }] } };
  const newRelease = [{ tag_name: 'v2', html_url: 'u', published_at: '2026-12-03T00:00:00Z', body: 'n', draft: false }];
  const both = { ...runs, [LIST]: [issue(1, 'Watch for: x')], 'repos/anthropics/claude-code/releases': newRelease, 'repos/github/copilot-cli/releases': [] };
  assert.equal(runMain('collect', both).output, 'matchable=true\n');
  assert.equal(runMain('collect', { ...both, 'repos/anthropics/claude-code/releases': [] }).output, 'matchable=false\n');
  assert.equal(runMain('collect', { ...both, [LIST]: [issue(1, 'no marker')] }).output, 'matchable=false\n');
});

test('main apply-upstream writes the result file even when an issue failed, and reports failed=true', () => {
  const routes = {
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12')],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/labels/blocked%3Aexternal`]: boom,
  };
  const r = runMain('apply-upstream', routes);
  assert.equal(r.output, 'failed=true\ndry_run=false\n');
  assert.equal(r.out.failed.length, 1);
});

test('main apply-watch reads the upstream closure count, and exits non-zero when a write failed', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [{ type: 'other' }, { type: 'watch_match', ...watchItem() }] }));
  const up = join(dir, 'up.json');
  writeFileSync(up, JSON.stringify({ closuresUsed: 1 }));
  const tracker = issue(5, 'Watch for: licence info\nClose when unblocked: yes');
  const ok = runMain('apply-watch', { [`repos/${REPO}/issues/5`]: tracker, ...relRoutes(NOTE) }, { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_UPSTREAM_RESULT: up, BLOCKERS_COLLECTED: collectedFile(), GH_AW_DETECTION_CONCLUSION: 'success' });
  assert.equal(ok.code, 0);
  assert.equal(ok.out.resolved.length, 0);
  assert.equal(ok.out.check[0].reason, 'closure limit reached');
  const bad = runMain('apply-watch', { [`repos/${REPO}/issues/5`]: boom }, { GH_AW_AGENT_OUTPUT: agent, GH_AW_DETECTION_CONCLUSION: 'success' });
  assert.equal(bad.code, 1);
});

test('main apply-watch writes nothing and exits 1 unless the detection verdict is exactly success', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [{ type: 'watch_match', ...watchItem() }] }));
  const up = join(dir, 'up.json');
  writeFileSync(up, JSON.stringify({ closuresUsed: 0 }));
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) };
  const base = { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_UPSTREAM_RESULT: up, BLOCKERS_COLLECTED: collectedFile() };
  for (const verdict of ['warning', 'failure', 'skipped', '', 'SUCCESS', 'success-ish', undefined]) {
    const r = runMain('apply-watch', routes, verdict === undefined ? base : { ...base, GH_AW_DETECTION_CONCLUSION: verdict });
    assert.equal(r.code, 1, `verdict ${verdict}`);
    assert.deepEqual(r.calls, [], `verdict ${verdict}`);
    assert.deepEqual(r.out.resolved, []);
    assert.equal(r.out.check.length, 1);
    assert.match(r.out.check[0].reason, /threat detection/);
  }
  const ok = runMain('apply-watch', routes, { ...base, GH_AW_DETECTION_CONCLUSION: ' success\n' });
  assert.equal(ok.code, 0);
  assert.equal(ok.out.resolved.length, 1);
});

test('events are read in pages so the newest hand change is seen; an issue with too many events is held (fail closed)', () => {
  const filler = Array.from({ length: 100 }, () => ev('labeled', 'priority:should', BOT));
  const body = 'https://github.com/vendor/tool/issues/12';
  const up = { 'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' } };
  const paged = fakeApi({
    [LIST]: [issue(10, body)],
    ...up,
    [`repos/${REPO}/issues/10/events?per_page=100&page=1`]: [ev('labeled', 'blocked:external', OWNER), ev('unlabeled', 'blocked:external', BOT), ...filler.slice(2)],
    [`repos/${REPO}/issues/10/events?per_page=100&page=2`]: [ev('labeled', 'blocked:external', OWNER)],
  });
  const r = applyUpstream({ api: paged, repo: REPO, owner: OWNER });
  assert.deepEqual(paged.writes(), []);
  assert.deepEqual(r.held.map((h) => h.issue), [10]);
  const routes = { [LIST]: [issue(10, body)], ...up };
  for (let p = 1; p <= 10; p += 1) routes[`repos/${REPO}/issues/10/events?per_page=100&page=${p}`] = filler;
  const endless = fakeApi(routes);
  const r2 = applyUpstream({ api: endless, repo: REPO, owner: OWNER });
  assert.deepEqual(endless.writes(), []);
  assert.deepEqual(r2.held.map((h) => h.issue), [10]);
});

test('an open native blocker in another repository keeps blocked:external; a completed one does not', () => {
  const body = 'https://github.com/vendor/tool/issues/12';
  const base = { [LIST]: [issue(10, body)], 'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' } };
  const dep = `repos/${REPO}/issues/10/dependencies/blocked_by`;
  const foreign = fakeApi({ ...base, [dep]: [{ number: 4, state: 'open', repository_url: 'https://api.github.com/repos/other/lib' }] });
  const r = applyUpstream({ api: foreign, repo: REPO, owner: OWNER });
  assert.deepEqual(foreign.writes(), []);
  assert.equal(r.waiting[0].issue, 10);
  const done = fakeApi({ ...base, [dep]: [{ number: 4, state: 'closed', state_reason: 'completed', repository_url: 'https://api.github.com/repos/other/lib' }] });
  assert.equal(applyUpstream({ api: done, repo: REPO, owner: OWNER }).resolved.length, 1);
});

test('isWholeLineQuote: whole lines or bullets only, and not trivially short', () => {
  const notes = '## v2\n- Adds licence type to the status output\n* Fixes a crash on startup when offline\nshort one';
  assert.equal(isWholeLineQuote('Adds licence type to the status output', notes), true);
  assert.equal(isWholeLineQuote('- Adds licence type to the status output', notes), true);
  assert.equal(isWholeLineQuote('Adds licence type to the status output\nFixes a crash on startup when offline', notes), true);
  assert.equal(isWholeLineQuote('licence type to the status', notes), false, 'fragment of a line');
  assert.equal(isWholeLineQuote('a', 'a'), false, 'one character');
  assert.equal(isWholeLineQuote('short one', notes), false, 'under 20 characters and 4 words');
  assert.equal(isWholeLineQuote('', notes), false);
});

test('applyWatch rejects a one-character quote, a fragment, and a tag outside the window', () => {
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(`${NOTE}\nmore`) };
  for (const [extra, reason] of [
    [{ quote: 'a' }, /possible match/],
    [{ quote: 'licence type to the' }, /possible match/],
    [{ release_url: 'https://github.com/anthropics/claude-code/releases/tag/v9' }, /not one of the releases collected/],
  ]) {
    const api = fakeApi(routes);
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem(extra)] });
    assert.deepEqual(api.writes(), []);
    assert.match(r.check[0].reason, reason);
  }
  const api = fakeApi(routes);
  const r = applyWatch({ api, repo: REPO, owner: OWNER, items: [watchItem()] });
  assert.deepEqual(api.writes(), [], 'an empty window acts on nothing');
  assert.equal(r.check.length, 1);
});

test('applyWatch makes mentions and HTML in the quote inert in the public comment, and a good quote still works', () => {
  const nasty = 'Thanks @someone <img src=x onerror=1> closes #7 for the new licence type';
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(nasty) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem({ quote: nasty })] });
  assert.equal(r.resolved.length, 1);
  const body = api.calls.find((c) => c.method === 'POST').fields.body;
  assert.ok(!/@someone/.test(body));
  assert.ok(body.includes('@\u200bsomeone'));
  assert.ok(!body.includes('<img'));
  assert.ok(body.includes('&lt;img'));
  assert.ok(body.includes('closes `#7`'));
  const good = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) });
  assert.equal(applyWatch({ window: WIN, api: good, repo: REPO, owner: OWNER, items: [watchItem()] }).resolved.length, 1);
});

test('collectedWindow reads the collected releases and is empty when the file is missing or broken', () => {
  assert.deepEqual(collectedWindow(collectedFile()), WIN);
  assert.deepEqual(collectedWindow(join(tmpdir(), 'does-not-exist-eb.json')), []);
  assert.deepEqual(collectedWindow(undefined), []);
  const broken = join(mkdtempSync(join(tmpdir(), 'eb-')), 'broken.json');
  writeFileSync(broken, '{ not valid json');
  assert.deepEqual(collectedWindow(broken), [], 'invalid JSON gives an empty window');
});

test('isWholeLineQuote needs every quoted line to be a real line of the notes, not just one of them', () => {
  const notes = '## v2\n- Adds licence type to the status output\n- Something else entirely here';
  assert.equal(isWholeLineQuote('Adds licence type to the status output', notes), true);
  assert.equal(isWholeLineQuote('Adds licence type to the status output\nFixes a crash', notes), false, 'one real line plus an invented one');
  assert.equal(isWholeLineQuote('Invented first line goes here\nAdds licence type to the status output', notes), false);
});

test('isWholeLineQuote edges: 20 characters or 4 words is enough, 19 characters and 3 words is not', () => {
  const notes = 'abcdefg hijklm nopq\nabcdefg hijklm nopqr\na b c d\nab cd';
  assert.equal(isWholeLineQuote('abcdefg hijklm nopq', notes), false, '19 characters, 3 words');
  assert.equal(isWholeLineQuote('abcdefg hijklm nopqr', notes), true, '20 characters, 3 words');
  assert.equal(isWholeLineQuote('a b c d', notes), true, '7 characters, 4 words');
  assert.equal(isWholeLineQuote('ab cd', notes), false, '5 characters, 2 words');
});

test('applyWatch refuses a release of the other watched repository when the window holds only the same tag of another repository', () => {
  const copilot = 'https://github.com/github/copilot-cli/releases/tag/v2';
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE), 'repos/github/copilot-cli/releases/tags/v2': { body: NOTE } });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem({ release_url: copilot })] });
  assert.deepEqual(api.writes(), []);
  assert.match(r.check[0].reason, /not one of the releases collected/);
});

test('applyWatch makes the Watch-for text inert in the public comment', () => {
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info for @alice <b>now</b>'), ...relRoutes(NOTE) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()] });
  assert.equal(r.resolved.length, 1);
  const body = api.calls.find((c) => c.method === 'POST').fields.body;
  assert.ok(body.includes('Watched capability: licence info for @​alice &lt;b>now'));
  assert.ok(!body.includes('@alice'));
  assert.ok(!body.includes('<b>'));
});

test('applyWatch strips C0 control characters from the quote in the public comment', () => {
  const dirty = 'Adds licence\u0001 type to the\u0007 status output';
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(dirty) });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem({ quote: dirty })] });
  assert.equal(r.resolved.length, 1);
  const body = api.calls.find((c) => c.method === 'POST').fields.body;
  assert.ok(!body.includes('\u0001') && !body.includes('\u0007'));
  assert.ok(body.includes('> Adds licence type to the status output'));
});

test('applyWatch acts on nothing while an upstream item the issue links is still open, even for a certain, valid match', () => {
  const body = 'Watch for: licence info\nhttps://github.com/vendor/tool/issues/12';
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, body), ...relRoutes(NOTE), 'repos/vendor/tool/issues/12': { state: 'open' } });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem({ certainty: 'certain' })] });
  assert.deepEqual(api.writes(), []);
  assert.equal(r.resolved.length, 0);
  assert.deepEqual(r.check.map((c) => c.issue), [5]);
  const done = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, body), ...relRoutes(NOTE), 'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' } });
  assert.equal(applyWatch({ window: WIN, api: done, repo: REPO, owner: OWNER, items: [watchItem()] }).resolved.length, 1, 'the same match passes once the upstream item is resolved');
});

test('applyWatch acts on nothing unless the agent says certain, even with a valid whole-line quote in the window', () => {
  for (const extra of [{ certainty: 'possible' }, { certainty: undefined }]) {
    const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) });
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem(extra)] });
    assert.deepEqual(api.writes(), [], `certainty ${extra.certainty}`);
    assert.deepEqual(r.check.map((c) => c.issue), [5]);
    assert.equal(r.resolved.length, 0);
  }
});

const UP_A = 'https://github.com/vendor/tool/issues/12';
const UP_B = 'https://github.com/vendor/tool/issues/13';
const UP_ROUTE_A = 'repos/vendor/tool/issues/12';
const UP_ROUTE_B = 'repos/vendor/tool/issues/13';
const COMPLETED = { state: 'closed', state_reason: 'completed' };

function watchWithUpstream(body, upstreamRoutes) {
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, body), ...relRoutes(NOTE), ...upstreamRoutes });
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()] });
  return { api, r };
}

function assertNotActedOn({ api, r }, why) {
  assert.deepEqual(api.writes(), [], why);
  assert.equal(r.resolved.length, 0, why);
  assert.deepEqual(r.check.map((c) => c.issue), [5], why);
}

test('applyWatch acts on nothing while the only upstream item is in the check state: closed as not planned, or unreadable', () => {
  const body = `Watch for: licence info\n${UP_A}`;
  assertNotActedOn(watchWithUpstream(body, { [UP_ROUTE_A]: { state: 'closed', state_reason: 'not_planned' } }), 'closed as not planned');
  assertNotActedOn(
    watchWithUpstream(body, {
      [UP_ROUTE_A]: () => {
        throw new Error('boom');
      },
    }),
    'upstream item cannot be read',
  );
  assert.equal(watchWithUpstream(body, { [UP_ROUTE_A]: COMPLETED }).r.resolved.length, 1, 'the same match passes once the upstream item is completed');
});

test('applyWatch needs every upstream link resolved, in whichever order the links are listed', () => {
  for (const [first, second] of [[UP_A, UP_B], [UP_B, UP_A]]) {
    const body = `Watch for: licence info\n${first}\n${second}`;
    assertNotActedOn(watchWithUpstream(body, { [UP_ROUTE_A]: COMPLETED, [UP_ROUTE_B]: { state: 'open' } }), `A completed, B open (${first} listed first)`);
    assertNotActedOn(watchWithUpstream(body, { [UP_ROUTE_A]: { state: 'open' }, [UP_ROUTE_B]: COMPLETED }), `A open, B completed (${first} listed first)`);
  }
  const both = watchWithUpstream(`Watch for: licence info\n${UP_A}\n${UP_B}`, { [UP_ROUTE_A]: COMPLETED, [UP_ROUTE_B]: COMPLETED });
  assert.equal(both.r.resolved.length, 1, 'both completed passes');
});

// --- dry run (issue 309) ---

test('resolveDryRun: a manual run follows its input, a scheduled run is live only when the variable is exactly "false"', () => {
  const r = (eventName, inputDryRun, varDryRun) => resolveDryRun({ eventName, inputDryRun, varDryRun });
  assert.equal(r('workflow_dispatch', 'true', undefined), true);
  assert.equal(r('workflow_dispatch', 'false', undefined), false);
  assert.equal(r('workflow_dispatch', '', 'false'), true, 'the variable does not apply to a manual run');
  assert.equal(r('workflow_dispatch', undefined, undefined), true);
  assert.equal(r('schedule', '', 'false'), false);
  for (const v of [undefined, '', 'true', 'False', 'FALSE', ' false', 'no', '0']) assert.equal(r('schedule', 'false', v), true, `variable ${JSON.stringify(v)}`);
  assert.equal(r(undefined, 'false', 'false'), false, 'an unknown event reads the variable, like housekeeping');
  assert.equal(r(undefined, 'false', undefined), true);
});

const upRoutes = (body = 'https://github.com/vendor/tool/issues/12') => ({
  [LIST]: [issue(10, body, { labels: ['blocked:external', 'status:blocked'] })],
  'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
});

test('applyUpstream is dry by default and in dry mode makes no write, but records what it would do', () => {
  for (const options of [{}, { dryRun: true }]) {
    const api = fakeApi(upRoutes());
    const r = applyUpstreamDry({ api, repo: REPO, owner: OWNER, ...options });
    assert.deepEqual(api.writes(), [], JSON.stringify(options));
    assert.equal(r.dryRun, true);
    assert.deepEqual(r.resolved, [], 'a dry run resolves nothing: planning reads resolved');
    assert.deepEqual(r.wouldResolve.map((x) => x.issue), [10]);
    assert.deepEqual(r.wouldResolve[0].would, ['remove blocked:external', 'remove status:blocked', 'comment']);
    assert.equal('closed' in r.wouldResolve[0], false);
  }
});

test('applyUpstream dry run reports the close of a marked issue and uses the closure budget like a live run', () => {
  const body = 'https://github.com/vendor/tool/issues/12\nClose when unblocked: yes';
  const api = fakeApi({ ...upRoutes(body), [LIST]: [issue(10, body, { labels: ['blocked:external'] }), issue(11, body, { labels: ['blocked:external'] })] });
  const r = applyUpstreamDry({ api, repo: REPO, owner: OWNER, dryRun: true });
  assert.deepEqual(api.writes(), []);
  assert.deepEqual(r.resolved, []);
  assert.deepEqual(r.wouldResolve[0].would, ['remove blocked:external', 'comment', 'close']);
  assert.equal('closed' in r.wouldResolve[0], false);
  assert.equal(r.closuresUsed, 1);
  assert.deepEqual(r.waiting, [{ issue: 11, reason: 'closure limit reached' }]);
});

test('applyUpstream live still writes, and its result says it was not a dry run', () => {
  const api = fakeApi(upRoutes());
  const r = applyUpstreamDry({ api, repo: REPO, owner: OWNER, dryRun: false });
  assert.equal(r.dryRun, false);
  assert.equal(api.writes().length, 3);
  assert.equal(r.resolved[0].would, undefined);
  assert.equal(r.wouldResolve, undefined);
});

test('a dry run still leaves a held label and a foreign blocker alone, and names no write for them', () => {
  const held = fakeApi({ ...upRoutes(), [`repos/${REPO}/issues/10/events`]: [ev('labeled', 'blocked:external', BOT), ev('unlabeled', 'blocked:external', BOT), ev('labeled', 'blocked:external', OWNER)] });
  const r = applyUpstreamDry({ api: held, repo: REPO, owner: OWNER, dryRun: true });
  assert.equal(r.resolved.length, 0);
  assert.equal(r.wouldResolve.length, 0);
  assert.equal(r.held.length, 1);
});

test('applyWatch in dry mode makes no write, and is dry by default', () => {
  for (const options of [{}, { dryRun: true }]) {
    const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info\nClose when unblocked: yes'), ...relRoutes(NOTE) });
    const r = applyWatchDry({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()], ...options });
    assert.deepEqual(api.writes(), [], JSON.stringify(options));
    assert.equal(r.dryRun, true);
    assert.deepEqual(r.resolved, []);
    assert.deepEqual(r.wouldResolve.map((x) => x.issue), [5]);
    assert.deepEqual(r.wouldResolve[0].would, ['remove blocked:external', 'comment', 'close']);
    assert.equal('closed' in r.wouldResolve[0], false);
  }
});

test('applyWatch live reports dryRun false', () => {
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) });
  const r = applyWatchDry({ window: WIN, api, repo: REPO, owner: OWNER, items: [watchItem()], dryRun: false });
  assert.equal(r.dryRun, false);
  assert.equal(api.writes().length, 2);
});

test('main apply-upstream: a manual run with dry_run true, or an unset environment, writes nothing and says so in the result and the summary', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  for (const extra of [{ INPUT_DRY_RUN: 'true' }, { EVENT_NAME: undefined, INPUT_DRY_RUN: undefined }, { EVENT_NAME: 'schedule', VAR_DRY_RUN: '' }]) {
    const summary = join(dir, 'summary.md');
    writeFileSync(summary, '');
    const r = runMain('apply-upstream', upRoutes(), { ...extra, GITHUB_STEP_SUMMARY: summary });
    assert.deepEqual(r.calls.filter((c) => c.method !== 'GET'), [], JSON.stringify(extra));
    assert.equal(r.out.dryRun, true);
    assert.deepEqual(r.out.resolved, []);
    assert.equal(r.out.wouldResolve[0].would.length, 3);
    const text = readFileSync(summary, 'utf8');
    assert.match(text, /dry run/i);
    assert.match(text, /#10: would remove blocked:external, remove status:blocked, comment/);
  }
});

test('main apply-upstream: a scheduled run is live only when VAR_DRY_RUN is exactly false', () => {
  const live = runMain('apply-upstream', upRoutes(), { EVENT_NAME: 'schedule', INPUT_DRY_RUN: undefined, VAR_DRY_RUN: 'false' });
  assert.equal(live.out.dryRun, false);
  assert.equal(live.calls.filter((c) => c.method !== 'GET').length, 3);
});

test('main apply-watch: dry run writes nothing and follows the same gate', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [{ type: 'watch_match', ...watchItem() }] }));
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) };
  const base = { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_COLLECTED: collectedFile(), GH_AW_DETECTION_CONCLUSION: 'success' };
  const dry = runMain('apply-watch', routes, { ...base, INPUT_DRY_RUN: 'true' });
  assert.equal(dry.code, 0);
  assert.deepEqual(dry.calls.filter((c) => c.method !== 'GET'), []);
  assert.equal(dry.out.dryRun, true);
  assert.deepEqual(dry.out.resolved, []);
  assert.deepEqual(dry.out.wouldResolve[0].would, ['remove blocked:external', 'comment']);
  const live = runMain('apply-watch', routes, base);
  assert.equal(live.out.dryRun, false);
  assert.equal(live.calls.filter((c) => c.method !== 'GET').length, 2);
});

test('a dry run still counts its would-close in closuresUsed, so apply-watch in the same dry run shares the one-closure budget', () => {
  const body = 'https://github.com/vendor/tool/issues/12\nClose when unblocked: yes';
  const up = runMain('apply-upstream', { ...upRoutes(body), [LIST]: [issue(10, body, { labels: ['blocked:external'] })] }, { INPUT_DRY_RUN: 'true' });
  assert.equal(up.out.closuresUsed, 1);
  assert.deepEqual(up.out.resolved, []);
  const upFile = join(mkdtempSync(join(tmpdir(), 'eb-')), 'up.json');
  writeFileSync(upFile, JSON.stringify(up.out));
  assert.equal(closuresLeft(upFile), 0);
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [{ type: 'watch_match', ...watchItem() }] }));
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info\nClose when unblocked: yes'), ...relRoutes(NOTE) };
  const watch = runMain('apply-watch', routes, { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_COLLECTED: collectedFile(), BLOCKERS_UPSTREAM_RESULT: upFile, GH_AW_DETECTION_CONCLUSION: 'success', INPUT_DRY_RUN: 'true' });
  assert.deepEqual(watch.out.wouldResolve, []);
  assert.deepEqual(watch.out.check.map((c) => c.reason), ['closure limit reached']);
});

test('sinceDate skips runs that left the dry-run marker artifact, so a dry run never moves the release window', () => {
  const route = `repos/${REPO}/actions/workflows/w.yml/runs`;
  const marked = { artifacts: [{ name: DRY_RUN_ARTIFACT }] };
  const clean = { artifacts: [] };
  const runs = [
    { id: 3, created_at: '2026-12-13T00:00:00Z' },
    { id: 2, created_at: '2026-12-10T00:00:00Z' },
    { id: 1, created_at: '2026-12-06T00:00:00Z' },
  ];
  const artifactRoute = (id) => `repos/${REPO}/actions/runs/${id}/artifacts`;
  const since = (artifacts, list = runs) => sinceDate(fakeApi({ [route]: { workflow_runs: list }, ...Object.fromEntries(artifacts.map((a, i) => [artifactRoute(list[i].id), a])) }), REPO, 'w.yml', new Date('2026-12-15T00:00:00Z'));
  assert.equal(since([marked, marked, clean]), '2026-12-06T00:00:00Z');
  assert.equal(since([clean, marked, marked]), '2026-12-13T00:00:00Z', 'a live newest run is the window start');
  assert.equal(since([marked, clean, marked]), '2026-12-10T00:00:00Z', 'mixed: the newest live run, not the oldest');
  assert.equal(since([marked, marked, marked]), '2026-12-06T00:00:00Z', 'all listed runs are dry: the window starts at the oldest listed run');
  assert.equal(since([marked, marked], runs.slice(0, 2)), '2026-12-10T00:00:00Z', 'the oldest listed run, not the look-back');
  const unreadable = fakeApi({ [route]: { workflow_runs: runs }, [artifactRoute(3)]: boom, [artifactRoute(2)]: clean, [artifactRoute(1)]: clean });
  assert.equal(sinceDate(unreadable, REPO, 'w.yml'), '2026-12-10T00:00:00Z', 'a run that cannot be classified is skipped, never taken as live');
  const allUnreadable = fakeApi({ [route]: { workflow_runs: runs }, [artifactRoute(3)]: boom, [artifactRoute(2)]: boom, [artifactRoute(1)]: boom });
  assert.equal(sinceDate(allUnreadable, REPO, 'w.yml'), '2026-12-06T00:00:00Z', 'no run could be classified as live: the oldest listed run');
  assert.equal(sinceDate(fakeApi({ [route]: { workflow_runs: [] } }), REPO, 'w.yml', new Date('2026-12-15T00:00:00Z')), '2026-12-01T00:00:00.000Z', 'no runs at all: the 14 day look-back');
  assert.equal(sinceDate(fakeApi({ [route]: boom }), REPO, 'w.yml', new Date('2026-12-15T00:00:00Z')), '2026-12-01T00:00:00.000Z', 'the run list cannot be read: the 14 day look-back');
});

test('sinceDate reads the artifact name: a run with only the upstream result artifact is live, never dry', () => {
  const route = `repos/${REPO}/actions/workflows/w.yml/runs`;
  const api = fakeApi({
    [route]: { workflow_runs: [{ id: 3, created_at: '2026-12-13T00:00:00Z' }, { id: 2, created_at: '2026-12-10T00:00:00Z' }] },
    [`repos/${REPO}/actions/runs/3/artifacts`]: { artifacts: [{ name: 'external-blockers-upstream' }, { name: 'external-blockers-collected' }] },
    [`repos/${REPO}/actions/runs/2/artifacts`]: { artifacts: [{ name: DRY_RUN_ARTIFACT }] },
  });
  assert.equal(sinceDate(api, REPO, 'w.yml'), '2026-12-13T00:00:00Z');
});

// The workflow source: both custom steps get the three dry-run inputs, and the marker step runs only on the script's
// dry_run output.
const WORKFLOW = readFileSync(new URL('../../.github/workflows/issue-external-blockers.md', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const stepBefore = (text, runLine) => {
  const end = text.indexOf(runLine);
  assert.ok(end > 0, `${runLine} is in the workflow`);
  return text.slice(text.lastIndexOf('- name:', end), end);
};

test('the workflow passes EVENT_NAME, INPUT_DRY_RUN and VAR_DRY_RUN to the apply-upstream step and the apply-watch step', () => {
  for (const mode of ['apply-upstream', 'apply-watch']) {
    const step = stepBefore(WORKFLOW, `run: node scripts/external-blockers.mjs ${mode}`);
    assert.match(step, /EVENT_NAME: \$\{\{ github\.event_name \}\}/, mode);
    assert.match(step, /INPUT_DRY_RUN: \$\{\{ inputs\.dry_run \}\}/, mode);
    assert.match(step, /VAR_DRY_RUN: \$\{\{ vars\.EXTERNAL_BLOCKERS_DRY_RUN \}\}/, mode);
  }
});

test('the workflow has a dry_run input that defaults to true', () => {
  assert.match(WORKFLOW, /workflow_dispatch:\n {4}inputs:\n {6}dry_run:\n(?: {8}.+\n)*? {8}type: boolean\n(?: {8}.+\n)*? {8}default: true\n/);
});

test('the workflow marks a dry run with an artifact, only when the script says dry, and no expression of its own decides', () => {
  const step = stepBefore(WORKFLOW, `name: ${DRY_RUN_ARTIFACT}`);
  assert.match(step, /if: steps\.upstream\.outputs\.dry_run == 'true'\n/);
  assert.doesNotMatch(WORKFLOW, /run-name:/, 'the run title does not carry the decision');
  assert.doesNotMatch(WORKFLOW, /EXTERNAL_BLOCKERS_DRY_RUN [!=]=/, 'only the script compares the variable');
});

test('main apply-upstream sets the dry_run output the marker step reads: true when dry, false when live', () => {
  const cases = [
    [{ INPUT_DRY_RUN: 'true' }, 'true'],
    [{ INPUT_DRY_RUN: 'false' }, 'false'],
    [{ INPUT_DRY_RUN: 'False' }, 'true'],
    [{ EVENT_NAME: 'schedule', VAR_DRY_RUN: 'false' }, 'false'],
    [{ EVENT_NAME: 'schedule', VAR_DRY_RUN: 'False' }, 'true'],
    [{ EVENT_NAME: 'schedule', VAR_DRY_RUN: 'FALSE' }, 'true'],
    [{ EVENT_NAME: 'schedule', VAR_DRY_RUN: undefined }, 'true'],
  ];
  for (const [extra, dry] of cases) {
    const r = runMain('apply-upstream', { [LIST]: [] }, extra);
    assert.match(r.output, new RegExp(`(^|\\n)dry_run=${dry}\\n`), JSON.stringify(extra));
  }
});

// The real ghApi path, against a stub gh on PATH. A copy of the node binary is placed there as gh (gh.exe on Windows,
// where only an executable is found as gh and a script stub is not), and NODE_OPTIONS preloads a stub that answers
// before node would load the `api` argument as a script. The CI scripts job runs on Windows, so this must work there.
test('ghApi reads a response above the 1 MiB default buffer and passes --jq on', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gh-stub-'));
  const argvFile = join(dir, 'argv.json');
  const stubFile = join(dir, 'stub.cjs');
  const gh = join(dir, process.platform === 'win32' ? 'gh.exe' : 'gh');
  const size = 1.5 * 1024 * 1024;
  writeFileSync(stubFile, `const fs = require('node:fs');
fs.writeFileSync(${JSON.stringify(argvFile)}, JSON.stringify(process.argv.slice(2)));
const out = Buffer.from(JSON.stringify([{ body: 'x'.repeat(${size}) }]));
for (let at = 0; at < out.length; ) {
  try {
    at += fs.writeSync(1, out, at);
  } catch (e) {
    if (e.code !== 'EAGAIN') throw e;
  }
}
process.exit(0);
`);
  try {
    linkSync(process.execPath, gh);
  } catch {
    copyFileSync(process.execPath, gh);
  }
  const oldPath = process.env.PATH;
  const oldOptions = process.env.NODE_OPTIONS;
  process.env.PATH = `${dir}${delimiter}${oldPath}`;
  process.env.NODE_OPTIONS = `--require ${JSON.stringify(stubFile)}`;
  try {
    const result = ghApi('repos/o/r/releases?per_page=30', { jq: '[.[]]' });
    assert.equal(result[0].body.length, size);
    const argv = JSON.parse(readFileSync(argvFile, 'utf8'));
    assert.deepEqual(argv.slice(argv.indexOf('--jq'), argv.indexOf('--jq') + 2), ['--jq', '[.[]]']);
  } finally {
    process.env.PATH = oldPath;
    if (oldOptions === undefined) delete process.env.NODE_OPTIONS;
    else process.env.NODE_OPTIONS = oldOptions;
    // Windows can hold gh.exe for a moment after the process has ended (EBUSY, #504).
    rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
  }
});

// --- #467: more than one watch_match per run, and nothing dropped silently ---

const workflowFile = (name) => readFileSync(new URL(`../../.github/workflows/${name}`, import.meta.url), 'utf8');

test('the watch-match limit is one constant, capped at the blocker listing ceiling, and the workflow source and the compiled lock say the same number', () => {
  assert.equal(Number.isInteger(MAX_WATCH_MATCHES) && MAX_WATCH_MATCHES >= 2, true);
  assert.equal(MAX_WATCH_MATCHES, BLOCKER_LIST_LIMIT, 'every listed blocker can get one match, and no more than that');
  const source = workflowFile('issue-external-blockers.md');
  const job = source.slice(source.indexOf('    watch-match:'));
  assert.equal(Number(job.match(/^ {6}max: (\d+)\s*$/m)?.[1]), MAX_WATCH_MATCHES, 'max of the watch-match job in the workflow source');
  const lock = workflowFile('issue-external-blockers.lock.yml');
  // The max sits between the inputs and the output text of the watch-match config, so a `"max":100` elsewhere (noop) cannot stand in for it.
  assert.match(lock, new RegExp(`\\\\"watch-match\\\\":\\{[^]*?\\}\\},\\\\"max\\\\":${MAX_WATCH_MATCHES},\\\\"output\\\\":\\\\"Watch-for matches checked\\\\"`), 'max of the watch-match job in the compiled lock');
  assert.equal(MAX_CLOSURES_PER_RUN, 1, 'the closure budget is not raised by a higher match limit');
  assert.match(source, /Report at most one match per issue/);
});

const trackerIssue = (n) => issue(n, 'Watch for: licence info\nClose when unblocked: yes');
const plainIssue = (n, labels = ['blocked:external']) => issue(n, 'Watch for: licence info', { labels });
const routesFor = (issues) => Object.fromEntries([...issues.map((i) => [`repos/${REPO}/issues/${i.number}`, i]), ...Object.entries(relRoutes(NOTE))]);
const certainFor = (numbers) => numbers.map((n) => watchItem({ issue_number: n }));
const issuePath = (n) => `repos/${REPO}/issues/${n}`;
const resolveWrites = (n) => [`DELETE ${issuePath(n)}/labels/blocked%3Aexternal`, `POST ${issuePath(n)}/comments`];

test('applyWatch resolves every blocker with a certain match, tracker or not: one write set each, and only a tracker closure is capped (live)', () => {
  // The review's reproduction: four certain matches for four blockers without "Close when unblocked: yes".
  const numbers = [5, 6, 7, 8];
  const api = fakeApi(routesFor(numbers.map((n) => plainIssue(n))));
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: certainFor(numbers) });
  assert.deepEqual(r.resolved.map((x) => x.issue), numbers);
  assert.deepEqual(r.check, []);
  assert.deepEqual(api.writes(), numbers.flatMap(resolveWrites), '4 label removals and 4 comments, nothing else');
});

test('applyWatch removes status:blocked too where no other blocker remains, and that is part of the write set', () => {
  const api = fakeApi(routesFor([plainIssue(5, ['blocked:external', 'status:blocked']), plainIssue(6)]));
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: certainFor([5, 6]) });
  assert.deepEqual(r.resolved.map((x) => x.issue), [5, 6]);
  assert.deepEqual(api.writes(), [
    `DELETE ${issuePath(5)}/labels/blocked%3Aexternal`,
    `DELETE ${issuePath(5)}/labels/status%3Ablocked`,
    `POST ${issuePath(5)}/comments`,
    ...resolveWrites(6),
  ]);
});

test('applyWatch in a dry run lists the four resolutions as wouldResolve and writes nothing', () => {
  const numbers = [5, 6, 7, 8];
  const api = fakeApi(routesFor(numbers.map((n) => plainIssue(n))));
  const r = applyWatchDry({ window: WIN, api, repo: REPO, owner: OWNER, items: certainFor(numbers) });
  assert.deepEqual(api.writes(), []);
  assert.deepEqual(r.resolved, []);
  assert.deepEqual(r.wouldResolve.map((x) => x.issue), numbers);
  assert.deepEqual(r.check, []);
});

test('applyWatch with trackers and plain blockers mixed: tracker closures stay at MAX_CLOSURES_PER_RUN while every plain blocker is resolved', () => {
  const issues = [plainIssue(5), trackerIssue(6), plainIssue(7, ['blocked:external', 'status:blocked']), trackerIssue(8)];
  const api = fakeApi(routesFor(issues));
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, items: certainFor([5, 6, 7, 8]) });
  assert.deepEqual(r.resolved.map((x) => x.issue), [5, 6, 7]);
  assert.deepEqual(r.check.map((x) => [x.issue, x.reason]), [[8, 'closure limit reached']]);
  assert.deepEqual(api.writes(), [
    ...resolveWrites(5),
    ...resolveWrites(6),
    `PATCH ${issuePath(6)}`,
    `DELETE ${issuePath(7)}/labels/blocked%3Aexternal`,
    `DELETE ${issuePath(7)}/labels/status%3Ablocked`,
    `POST ${issuePath(7)}/comments`,
  ]);
  assert.equal(api.calls.filter((c) => c.method === 'PATCH').length, MAX_CLOSURES_PER_RUN);
  // The budget apply-upstream used is not available to apply-watch: no tracker closes, the plain blockers still resolve.
  const spent = fakeApi(routesFor(issues));
  const r2 = applyWatch({ window: WIN, api: spent, repo: REPO, owner: OWNER, items: certainFor([5, 6, 7, 8]), closures: 0 });
  assert.deepEqual(r2.resolved.map((x) => x.issue), [5, 7]);
  assert.deepEqual(r2.check.map((x) => x.reason), ['closure limit reached', 'closure limit reached']);
  assert.equal(spent.calls.filter((c) => c.method === 'PATCH').length, 0);
});

function summaryOf(dryRun, result) {
  const file = join(mkdtempSync(join(tmpdir(), 'eb-')), 'summary.md');
  writeFileSync(file, '');
  writeSummary({ GITHUB_STEP_SUMMARY: file }, 'Heading', dryRun, result);
  return readFileSync(file, 'utf8');
}

test('writeSummary lists check, waiting, held and failed entries with number and reason, in a dry run and a live run, and no agent text', () => {
  const result = {
    resolved: [],
    check: [{ issue: 4, reason: 'possible match, not verified as certain', agent_explanation: 'AGENT-WROTE-THIS', release_url: 'https://x/AGENT-URL' }],
    waiting: [{ issue: 9 }, { issue: 10, reason: 'closure limit reached' }],
    held: [{ issue: 5, reason: 'blocked:external was changed by hand after the workflow acted' }],
    failed: [{ issue: 6, error: 'gh: HTTP 500' }],
  };
  for (const dryRun of [true, false]) {
    const text = summaryOf(dryRun, dryRun ? { ...result, wouldResolve: [] } : result);
    assert.match(text, /- #4: please check \(possible match, not verified as certain\)/);
    assert.match(text, /- #9: waiting \(an upstream item is still open, or the issue has a Watch-for line\)/);
    assert.match(text, /- #10: waiting \(closure limit reached\)/);
    assert.match(text, /- #5: held \(blocked:external was changed by hand after the workflow acted\)/);
    assert.match(text, /- #6: failed \(gh: HTTP 500\)/);
    assert.doesNotMatch(text, /AGENT/);
  }
  assert.match(summaryOf(true, { resolved: [], wouldResolve: [], check: [], held: [], failed: [] }), /nothing to resolve/);
});

test('writeSummary makes a hostile reason or error inert: no mention, no HTML, no closing keyword', () => {
  const hostile = 'ping @someone <img src=x> fixes #1';
  const text = summaryOf(false, { resolved: [], check: [{ issue: 4, reason: hostile }], waiting: [{ issue: 5, reason: hostile }], held: [{ issue: 6, reason: hostile }], failed: [{ issue: 7, error: hostile }] });
  assert.doesNotMatch(text, /@someone/, 'the mention is broken by a zero-width space');
  assert.doesNotMatch(text, /<img/);
  assert.doesNotMatch(text, /fixes #1/);
  assert.equal(text.match(/&lt;img/g).length, 4);
  assert.equal(text.match(/fixes `#1`/g).length, 4);
});

test('writeSummary counts the matches the safe output rejected, only when there are some', () => {
  const base = { resolved: [], check: [], held: [], failed: [] };
  assert.match(summaryOf(false, { ...base, rejected: 2 }), /2 reported item\(s\) were rejected by the safe-output validation before this job; see agent_output\.json in the agent artifact/);
  assert.doesNotMatch(summaryOf(false, { ...base, rejected: 0 }), /rejected/);
  assert.doesNotMatch(summaryOf(false, base), /rejected/);
});

test('main apply-watch reports matches the safe-output layer dropped, from the errors in the agent output', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) };
  const run = (errors) => {
    writeFileSync(agent, JSON.stringify({ items: [{ type: 'watch_match', ...watchItem({ certainty: 'possible' }) }], ...(errors && { errors }) }));
    const summary = join(dir, 'summary.md');
    writeFileSync(summary, '');
    const r = runMain('apply-watch', routes, { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_COLLECTED: collectedFile(), GH_AW_DETECTION_CONCLUSION: 'success', GITHUB_STEP_SUMMARY: summary });
    return { ...r, text: readFileSync(summary, 'utf8') };
  };
  const dropped = run(["Line 2: Too many items of type 'watch_match'. Maximum allowed: 1.", 'Line 3: watch_match requires an issue_number']);
  assert.equal(dropped.code, 0);
  assert.equal(dropped.out.rejected, 2);
  assert.match(dropped.text, /- 2 reported item\(s\) were rejected/);
  assert.doesNotMatch(dropped.text, /Too many items|Maximum allowed/, 'no safe-output text in the summary');
  assert.deepEqual(dropped.out.check.map((c) => c.issue), [5]);
  for (const none of [undefined, [], 'not an array']) assert.equal(run(none).out.rejected, 0);
});

test('main apply-watch with an unclean detection verdict still records the rejected count and writes a step summary, and writes nothing else', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [{ type: 'watch_match', ...watchItem() }], errors: ['Line 2: Too many items'] }));
  const summary = join(dir, 'summary.md');
  writeFileSync(summary, '');
  const routes = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes(NOTE) };
  const r = runMain('apply-watch', routes, { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_COLLECTED: collectedFile(), GH_AW_DETECTION_CONCLUSION: 'warning', GITHUB_STEP_SUMMARY: summary });
  assert.equal(r.code, 1);
  assert.deepEqual(r.calls, []);
  assert.equal(r.out.rejected, 1);
  const text = readFileSync(summary, 'utf8');
  assert.match(text, /- #5: please check \(threat detection concluded "warning"/);
  assert.match(text, /- 1 reported item\(s\) were rejected/);
});

// --- #485: a run in which every watch_match was rejected is visible, and applyWatch lists what it skips ---

// Full-line comments and trailing ` # ...` comments, so a pinned line cannot be satisfied by a comment.
const strippedComments = (text) => text.replace(/^[ \t]*#.*\n/gm, '').replace(/(\S)[ \t]+#[^\n]*$/gm, '$1');
// One job of the `jobs:` map (two-space keys), comments removed, in the workflow source or the compiled lock.
const jobSection = (text, name) => {
  const body = strippedComments(text.replace(/\r\n/g, '\n'));
  const start = body.indexOf(`\n  ${name}:\n`);
  if (start < 0) return null;
  const rest = body.slice(start + 1);
  const next = rest.slice(1).search(/\n(?: {2}\S[^\n]*:\n|\S)/);
  return next < 0 ? rest : rest.slice(0, next + 2);
};
const squash = (s) => s.replace(/\s+/g, ' ').trim();

function agentFile(content) {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const file = join(dir, 'agent_output.json');
  if (content !== undefined) writeFileSync(file, typeof content === 'string' ? content : JSON.stringify(content));
  return file;
}

test('rejectedReport counts the errors of the agent output, also when no item passed, and says when it cannot know', () => {
  const allRejected = { items: [{ type: 'report_incomplete' }], errors: ['Line 1: a', 'Line 2: b', 'Line 3: c'] };
  assert.deepEqual(blockers.rejectedReport(agentFile(allRejected)), { rejected: 3, readable: true });
  assert.deepEqual(blockers.rejectedReport(agentFile({ items: [], errors: [] })), { rejected: 0, readable: true });
  // The placeholder written when ingestion produced nothing has no `errors` key: nothing was validated, so the count is unknown.
  assert.deepEqual(blockers.rejectedReport(agentFile({ items: [] })), { rejected: null, readable: false });
  assert.deepEqual(blockers.rejectedReport(agentFile({ items: [], errors: 'not an array' })), { rejected: null, readable: false });
  assert.deepEqual(blockers.rejectedReport(agentFile('{not json')), { rejected: null, readable: false });
  assert.deepEqual(blockers.rejectedReport(agentFile(undefined)), { rejected: null, readable: false });
  assert.deepEqual(blockers.rejectedReport(undefined), { rejected: null, readable: false });
});

// Runs report-rejected with only the variables the job sets; the stdout lines (workflow commands) are captured.
function runReport(agent, extraEnv = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const env = { GITHUB_REPOSITORY: REPO, GITHUB_REPOSITORY_OWNER: OWNER, BLOCKERS_OUT: join(dir, 'rejected.json'), GITHUB_STEP_SUMMARY: join(dir, 'summary.md'), ...(agent !== undefined && { GH_AW_AGENT_OUTPUT: agent }), ...extraEnv };
  writeFileSync(env.GITHUB_STEP_SUMMARY, '');
  const logged = [];
  const original = console.log;
  console.log = (...args) => logged.push(args.join(' '));
  let code;
  try {
    code = blockers.main('report-rejected', env, () => assert.fail('report-rejected makes no API call'));
  } finally {
    console.log = original;
  }
  return { code, out: JSON.parse(readFileSync(env.BLOCKERS_OUT, 'utf8')), summary: readFileSync(env.GITHUB_STEP_SUMMARY, 'utf8'), stdout: logged.join('\n') };
}

test('main report-rejected: the all-rejected run writes the count to the summary, a warning and the result file, and still exits 0', () => {
  const r = runReport(agentFile({ items: [{ type: 'report_incomplete' }], errors: ['Line 2: <script>@x', 'Line 3: y'] }));
  assert.equal(r.code, 0);
  assert.deepEqual(r.out, { rejected: 2, readable: true });
  assert.match(r.summary, /^## External blockers: items rejected by the safe-output validation\n/);
  assert.match(r.summary, /- 2 reported item\(s\) were rejected by the safe-output validation; see agent_output\.json in the agent artifact/);
  assert.equal(r.stdout.match(/^::warning title=External blockers::.*$/gm)?.length, 1, 'one warning line');
  assert.match(r.stdout, /2 reported item\(s\) were rejected/);
  for (const text of [r.summary, r.stdout, JSON.stringify(r.out)]) {
    for (const fragment of ['<', '@x', 'Line 2']) assert.ok(!text.includes(fragment), `the error texts stay out: ${fragment}`);
  }
});

test('main report-rejected: no rejection means no warning, and an unreadable agent output says the count is unknown, both exit 0', () => {
  const none = runReport(agentFile({ items: [], errors: [] }));
  assert.equal(none.code, 0);
  assert.deepEqual(none.out, { rejected: 0, readable: true });
  assert.doesNotMatch(none.stdout, /::warning/);
  for (const agent of [agentFile({ items: [] }), agentFile('{not json'), agentFile(undefined), undefined]) {
    const r = runReport(agent);
    assert.equal(r.code, 0);
    assert.deepEqual(r.out, { rejected: null, readable: false });
    assert.equal(r.stdout.match(/^::warning title=External blockers::.*could not be read.*unknown/gm)?.length, 1);
    assert.match(r.summary, /could not be read/);
  }
});

test('main report-rejected needs no event name, dry-run variable or detection verdict', () => {
  const r = runReport(agentFile({ items: [], errors: ['x'] }));
  assert.equal(r.code, 0);
  assert.equal(r.out.rejected, 1);
});

const WATCH_REJECTED_IF = "needs.detection.result == 'success' && needs.detection.outputs.detection_success == 'true' && (!cancelled() && needs.agent.result != 'skipped')";

test('the workflow has a read-only watch_rejected job that does not depend on watch_match, in the source and in the compiled lock', () => {
  const lock = workflowFile('issue-external-blockers.lock.yml');
  const source = workflowFile('issue-external-blockers.md');
  const job = jobSection(lock, 'watch_rejected');
  assert.ok(job, 'the lock has a watch_rejected job');
  assert.ok(jobSection(source, 'watch_rejected'), 'the source has a watch_rejected job');
  const needs = [...(job.match(/\n {4}needs:\n((?: {6}- .+\n)+)/)?.[1] ?? '').matchAll(/- (\S+)/g)].map((m) => m[1]);
  assert.ok(needs.includes('agent') && needs.includes('detection'), `needs agent and detection, got ${needs}`);
  assert.ok(!needs.includes('watch_match'), 'does not wait for watch_match');
  const ifBlock = job.match(/\n {4}if: >\n((?: {6}.+\n)+)/)?.[1] ?? job.match(/\n {4}if: (.+)\n/)?.[1] ?? '';
  assert.equal(squash(ifBlock).replace(/^"?\$\{\{ /, '').replace(/ \}\}"?$/, ''), WATCH_REJECTED_IF);
  const permissions = job.match(/\n {4}permissions:\n((?: {6}\S.*\n)+)/)?.[1] ?? '';
  assert.match(permissions, /contents: read/);
  assert.doesNotMatch(permissions, /write/, 'no write permission');
  const download = job.split(/\n {6}- /).find((s) => s.includes('actions/download-artifact'));
  assert.ok(download, 'a download step');
  assert.equal((download.match(/^ {8}continue-on-error: true$/gm) ?? []).length, 1, 'a missing artifact must not fail the job');
  assert.equal((job.match(/node scripts\/external-blockers\.mjs report-rejected/g) ?? []).length, 1);
  assert.equal((job.match(/name: external-blockers-rejected\n/g) ?? []).length, 1);
  assert.doesNotMatch(strippedComments(lock), /GH_AW_WORK_QUEUE_ENABLED/, 'work-queue mode, which would let rejected items into the output, is off');
});

test('adding the watch_rejected job leaves the watch_match job gate and permissions as they were', () => {
  const job = jobSection(workflowFile('issue-external-blockers.lock.yml'), 'watch_match');
  assert.equal(squash(job.match(/\n {4}if: >\n((?: {6}.+\n)+)/)[1]), "(!cancelled()) && needs.agent.result != 'skipped' && contains(needs.agent.outputs.output_types, 'watch_match') && needs.detection.result == 'success'");
  assert.match(job, /\n {4}permissions:\n {6}contents: read\n {6}issues: write[^\n]*\n/);
});

// The external-blockers bullets of AGENTS.md and CONTRIBUTING.md differ in their opening sentences; the span that describes the
// step summary is shared, and so is the whole weekly-planning-rules bullet with its sub-list (#485).
const doc = (file) => readFileSync(new URL(`../../${file}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const SPAN_START = 'The step summary, in a dry run and in a live run';
const SPAN_END = 'A certain Watch-for match';
const sharedSpan = (text) => text.slice(text.indexOf(SPAN_START), text.indexOf(SPAN_END));
const wholeBullet = (text, name) => {
  const lines = text.split('\n');
  const start = lines.findIndex((line) => line.startsWith(`- **${name}**`));
  assert.ok(start >= 0, `${name} bullet`);
  const end = lines.findIndex((line, i) => i > start && /^(- |#)/.test(line));
  return lines.slice(start, end < 0 ? undefined : end).join('\n');
};

test('docs: the external-blockers step summary span and the weekly planning rules bullet are byte-identical in AGENTS.md and CONTRIBUTING.md', () => {
  const [agents, contributing] = [doc('AGENTS.md'), doc('CONTRIBUTING.md')];
  for (const text of [agents, contributing]) {
    assert.equal(text.split(SPAN_START).length - 1, 1, 'the span starts once');
    assert.equal(text.split(SPAN_END).length - 1, 1, 'the span ends once');
    assert.ok(text.indexOf(SPAN_START) < text.indexOf(SPAN_END));
    assert.match(sharedSpan(text), /watch_rejected/, 'the span holds the #485 text');
  }
  assert.equal(sharedSpan(agents), sharedSpan(contributing), 'the shared span');
  const [a, c] = [wholeBullet(agents, 'Weekly planning report rules.'), wholeBullet(contributing, 'Weekly planning report rules.')];
  assert.ok(a.includes('Defaults the owner confirmed:') && a.includes('\n  - '), 'the bullet includes its sub-list');
  assert.match(a, /no watch match reported/);
  assert.equal(a, c, 'the whole bullet');
});

// applyWatch lists what it skips, with a reason the script wrote and never text the agent wrote (#485 item 2).
const { REASON: SKIP } = blockers;
const hostileItem = (extra) => watchItem({ explanation: 'AGENT-EXPLANATION <b>', quote: 'AGENT-QUOTE', ...extra });
const issueGets = (api, n) => api.calls.filter((c) => c.path === issuePath(n)).length;

test('applyWatch has an empty skipped list when nothing is skipped', () => {
  const api = fakeApi(routesFor([plainIssue(5)]));
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: certainFor([5]) });
  assert.deepEqual(r.skipped, []);
  assert.ok(SKIP.invalidIssueNumber && SKIP.duplicateMatch && SKIP.notEligible, 'the three skip reasons exist');
});

test('applyWatch skips an issue number that is not a positive whole number, with no API call and no agent value in the entry', () => {
  for (const bad of ['abc', 0, -1, 1.5, '', null, undefined, '5; rm -rf']) {
    const api = fakeApi(routesFor([plainIssue(5)]));
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: [hostileItem({ issue_number: bad })] });
    assert.deepEqual(r.skipped, [{ issue: null, reason: SKIP.invalidIssueNumber }], `issue_number ${JSON.stringify(bad)}`);
    assert.deepEqual(api.calls, [], 'no API call');
  }
  // The input is declared as a string, so a whole number written as text is a valid number.
  const api = fakeApi(routesFor([plainIssue(7)]));
  const ok = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: [watchItem({ issue_number: '7' })] });
  assert.deepEqual(ok.skipped, []);
  assert.equal(issueGets(api, 7), 1);
});

test('applyWatch skips a second match for the same issue, as a duplicate, with no second API call', () => {
  const api = fakeApi(routesFor([plainIssue(5)]));
  const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: [watchItem({ certainty: 'possible' }), hostileItem({ certainty: 'possible' })] });
  assert.deepEqual(r.skipped, [{ issue: 5, reason: SKIP.duplicateMatch }]);
  assert.equal(issueGets(api, 5), 1);
  assert.equal(r.check.length, 1, 'the first match was handled');
});

test('applyWatch skips an issue that is closed, a pull request, not the owner\'s or without the label, and writes nothing for it', () => {
  const cases = {
    closed: issue(5, 'Watch for: licence info', { state: 'closed' }),
    'pull request': { ...issue(5, 'Watch for: licence info'), pull_request: {} },
    'other author': issue(5, 'Watch for: licence info', { author: 'someone' }),
    'no label': issue(5, 'Watch for: licence info', { labels: [] }),
  };
  for (const [name, target] of Object.entries(cases)) {
    const api = fakeApi({ [issuePath(5)]: target, ...relRoutes(NOTE) });
    const r = applyWatch({ window: WIN, api, repo: REPO, owner: OWNER, runUrl: '', items: [hostileItem()] });
    assert.deepEqual(r.skipped, [{ issue: 5, reason: SKIP.notEligible }], name);
    assert.deepEqual(api.writes(), [], name);
    assert.deepEqual([r.resolved, r.check, r.held, r.failed], [[], [], [], []], name);
  }
});

test('main apply-watch lists skipped items also in a dry run, and an unclean verdict writes an empty skipped list', () => {
  const dir = mkdtempSync(join(tmpdir(), 'eb-'));
  const agent = join(dir, 'agent.json');
  writeFileSync(agent, JSON.stringify({ items: [watchItem({ issue_number: 'abc' }), watchItem({ issue_number: 6 }), watchItem({ issue_number: 6 })] }));
  const routes = { [issuePath(6)]: issue(6, 'Watch for: licence info', { state: 'closed' }), ...relRoutes(NOTE) };
  const summary = join(dir, 'summary.md');
  writeFileSync(summary, '');
  const env = { GH_AW_AGENT_OUTPUT: agent, BLOCKERS_COLLECTED: collectedFile(), GH_AW_DETECTION_CONCLUSION: 'success', GITHUB_STEP_SUMMARY: summary };
  const dry = runMain('apply-watch', routes, { ...env, INPUT_DRY_RUN: 'true' });
  assert.equal(dry.code, 0, 'skipped items do not change the exit code');
  assert.deepEqual(dry.out.skipped, [
    { issue: null, reason: SKIP.invalidIssueNumber },
    { issue: 6, reason: SKIP.notEligible },
    { issue: 6, reason: SKIP.duplicateMatch },
  ]);
  const text = readFileSync(summary, 'utf8');
  assert.match(text, new RegExp(`^- skipped \\(${SKIP.invalidIssueNumber}\\)$`, 'm'));
  assert.match(text, new RegExp(`^- #6: skipped \\(${SKIP.notEligible}\\)$`, 'm'));
  assert.match(text, new RegExp(`^- #6: skipped \\(${SKIP.duplicateMatch}\\)$`, 'm'));
  const refused = runMain('apply-watch', routes, { ...env, GH_AW_DETECTION_CONCLUSION: 'warning' });
  assert.equal(refused.code, 1);
  assert.deepEqual(refused.out.skipped, []);
});

test('writeSummary lists skipped entries with the script reason, and the apply-upstream summary has none', () => {
  const base = { resolved: [], check: [], held: [], failed: [] };
  const text = summaryOf(false, { ...base, skipped: [{ issue: 5, reason: SKIP.duplicateMatch }, { issue: null, reason: SKIP.invalidIssueNumber }] });
  assert.match(text, new RegExp(`^- #5: skipped \\(${SKIP.duplicateMatch}\\)$`, 'm'));
  assert.match(text, new RegExp(`^- skipped \\(${SKIP.invalidIssueNumber}\\)$`, 'm'));
  assert.doesNotMatch(summaryOf(false, base), /skipped/, 'no skipped key, no line (apply-upstream)');
});
