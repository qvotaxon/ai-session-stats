import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  applyUpstream,
  applyWatch,
  classifyUpstream,
  collect,
  commentBody,
  isEligible,
  isMatchable,
  isPureTracker,
  localDependsOn,
  parseBlockers,
  parseReleaseUrl,
  sinceDate,
} from '../external-blockers.mjs';

const REPO = 'owner/repo';
const OWNER = 'owner';

function issue(number, body, { author = OWNER, labels = ['blocked:external'], state = 'open' } = {}) {
  return { number, title: `issue ${number}`, body, state, user: { login: author }, labels: labels.map((name) => ({ name })) };
}

// A fake gh api: routes are exact paths; every call is recorded.
function fakeApi(routes) {
  const calls = [];
  const api = (path, opts = {}) => {
    calls.push({ path, method: opts.method ?? 'GET', fields: opts.fields });
    const key = path.split('?')[0];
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

test('pure tracker and local dependencies are read from the owner text only', () => {
  assert.equal(isPureTracker('Pure tracker: yes'), true);
  assert.equal(isPureTracker('> Pure tracker: yes'), false);
  assert.equal(isPureTracker('nothing'), false);
  assert.deepEqual(localDependsOn('**Depends on:** #5, #7\n> Depends on: #99'), [5, 7]);
});

test('commentBody starts with the marker', () => {
  assert.equal(commentBody(['a'], 'https://x/run/1').split('\n')[0], 'Filed by issue-management workflow');
});

test('applyUpstream resolves a completed upstream: comment, both labels, no close for a normal issue', () => {
  const api = fakeApi({
    [LIST]: [issue(10, 'https://github.com/vendor/tool/issues/12', { labels: ['blocked:external', 'status:blocked'] })],
    'repos/vendor/tool/issues/12': { state: 'closed', state_reason: 'completed' },
    [`repos/${REPO}/issues/10/dependencies/blocked_by`]: [],
  });
  const r = applyUpstream({ api, repo: REPO, owner: OWNER, runUrl: 'https://x/run/1' });
  assert.deepEqual(r.resolved.map((x) => x.issue), [10]);
  assert.deepEqual(api.writes(), [
    `POST repos/${REPO}/issues/10/comments`,
    `DELETE repos/${REPO}/issues/10/labels/blocked%3Aexternal`,
    `DELETE repos/${REPO}/issues/10/labels/status%3Ablocked`,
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

test('applyUpstream closes at most one pure tracker per run, as completed', () => {
  const body = 'https://github.com/vendor/tool/issues/12\nPure tracker: yes';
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
const relRoutes = (notes) => ({ 'repos/anthropics/claude-code/releases/tags/v2': { body: notes } });
const watchItem = (extra = {}) => ({ type: 'watch_match', issue_number: 5, certainty: 'certain', release_url: REL, quote: 'adds licence type', explanation: 'x', ...extra });

test('applyWatch acts on a certain match whose quote is verbatim in the release notes', () => {
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info', { labels: ['blocked:external'] }), ...relRoutes('This release adds licence type to status') });
  const r = applyWatch({ api, repo: REPO, owner: OWNER, runUrl: '', items: [watchItem()] });
  assert.deepEqual(r.resolved.map((x) => x.issue), [5]);
  const body = api.calls.find((c) => c.method === 'POST').fields.body;
  assert.match(body, /^Filed by issue-management workflow\n/);
  assert.match(body, /Release: https:\/\/github.com\/anthropics\/claude-code\/releases\/tag\/v2/);
});

test('applyWatch never acts on an uncertain or unverified match: it goes to the check list', () => {
  const base = { [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: licence info'), ...relRoutes('unrelated notes') };
  for (const item of [watchItem({ certainty: 'possible' }), watchItem(), watchItem({ release_url: 'https://github.com/evil/x/releases/tag/v1' }), watchItem({ quote: '' })]) {
    const api = fakeApi(base);
    const r = applyWatch({ api, repo: REPO, owner: OWNER, items: [item] });
    assert.deepEqual(api.writes(), []);
    assert.equal(r.check.length, 1);
    assert.equal(r.resolved.length, 0);
  }
});

test('applyWatch refuses an issue by another author, an unlabelled issue, and an issue with two Watch-for lines', () => {
  for (const i of [issue(5, 'Watch for: a', { author: 'stranger' }), issue(5, 'Watch for: a', { labels: [] })]) {
    const api = fakeApi({ [`repos/${REPO}/issues/5`]: i, ...relRoutes('adds licence type') });
    const r = applyWatch({ api, repo: REPO, owner: OWNER, items: [watchItem()] });
    assert.deepEqual(api.writes(), []);
    assert.deepEqual(r, { resolved: [], check: [] });
  }
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: issue(5, 'Watch for: a\nWatch for: b'), ...relRoutes('adds licence type') });
  const r = applyWatch({ api, repo: REPO, owner: OWNER, items: [watchItem()] });
  assert.deepEqual(api.writes(), []);
  assert.equal(r.check.length, 1);
});

test('applyWatch closes at most one pure tracker and handles an issue once', () => {
  const tracker = (n) => issue(n, 'Watch for: licence info\nPure tracker: yes');
  const api = fakeApi({ [`repos/${REPO}/issues/5`]: tracker(5), [`repos/${REPO}/issues/6`]: tracker(6), ...relRoutes('adds licence type') });
  const r = applyWatch({ api, repo: REPO, owner: OWNER, items: [watchItem(), watchItem(), watchItem({ issue_number: 6 })] });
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
  const ok = fakeApi({ [`repos/${REPO}/actions/workflows/w.yml/runs`]: { workflow_runs: [{ created_at: '2026-12-01T00:00:00Z' }] } });
  assert.equal(sinceDate(ok, REPO, 'w.yml'), '2026-12-01T00:00:00Z');
  const none = fakeApi({ [`repos/${REPO}/actions/workflows/w.yml/runs`]: { workflow_runs: [] } });
  assert.equal(sinceDate(none, REPO, 'w.yml', new Date('2026-12-15T00:00:00Z')), '2026-12-01T00:00:00.000Z');
});
