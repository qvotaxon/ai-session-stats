import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { checkChangelog } from '../check-pr-changelog.mjs';
import { VALID_EXAMPLES } from './fixtures/changelog-text-examples.mjs';

const BEGIN = 'BEGIN_COMMIT_OVERRIDE';
const END = 'END_COMMIT_OVERRIDE';
const ENTRY = 'feat: Show delivered points per sprint (#123)';
const SEE = ' See "Changelog text" in AGENTS.md.';
const SCRIPT = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'check-pr-changelog.mjs');

const block = (...lines) => `${BEGIN}\n${lines.join('\n')}\n${END}\n`;
const entries = (...list) => block(list.join('\n\n'));

function run(body, overrides = {}, options) {
  return checkChangelog(
    { title: 'feat: show points', number: 123, draft: false, merged: false, body, ...overrides },
    options,
  );
}

async function assertProblem(code, body, overrides) {
  const result = await run(body, overrides);
  assert.equal(result.code, code, result.message);
  assert.equal(result.level, 'error');
  assert.ok(result.message.endsWith(SEE), result.message);
}

async function assertValid(body, overrides) {
  const result = await run(body, overrides);
  assert.deepEqual(result, { level: 'ok', code: 'valid', message: 'ok: the changelog text is valid' });
}

for (const example of VALID_EXAMPLES) {
  test(`valid: ${example.name}`, async () => {
    await assertValid(example.body, { title: example.title, number: example.number });
  });
}

test('valid: the text around the block does not matter', async () => {
  await assertValid(`Fixes #1\r\n\r\nSummary.\r\n\r\n${entries(ENTRY)}\r\nMore text.\r\n`);
});

test('a title that is not a Conventional Commit is left to pr-title', async () => {
  for (const title of ['[x] feat: show points', 'feature: points', 'feat:points', 'feat:  ']) {
    const result = await run(`${BEGIN} anything`, { title });
    assert.deepEqual(result, { level: 'ok', code: 'title', message: 'pr-title reports this title' });
  }
});

test('other types need no changelog text', async () => {
  for (const type of ['deps', 'revert', 'docs', 'style', 'chore', 'refactor', 'test', 'build', 'ci']) {
    const result = await run('Just a body.', { title: `${type}(deps)!: bump things` });
    assert.deepEqual(result, { level: 'ok', code: 'none-needed', message: 'ok: this type needs no changelog text' });
  }
});

test('banned: another type with a marker word anywhere', async () => {
  const title = 'ci: add a check';
  await assertProblem('banned', entries(ENTRY), { title });
  await assertProblem('banned', `\`\`\`\n${BEGIN}\n\`\`\`\n`, { title });
  await assertProblem('banned', `<!-- ${END} -->`, { title });
});

test('missing: no marker at all, for every changelog type', async () => {
  for (const title of ['feat: x', 'fix(a): x', 'perf!: x']) {
    await assertProblem('missing', 'Summary.', { title });
    await assertProblem('missing', '', { title });
    await assertProblem('missing', null, { title });
  }
});

test('markers: each exactly once, begin first, also in comments and code blocks', async () => {
  await assertProblem('markers', `${BEGIN}\n${ENTRY}\n`);
  await assertProblem('markers', `${ENTRY}\n${END}\n`);
  await assertProblem('markers', `${END}\n${ENTRY}\n${BEGIN}\n`);
  await assertProblem('markers', `${entries(ENTRY)}<!-- ${BEGIN} -->\n`);
  await assertProblem('markers', `\`${END}\`\n\n${entries(ENTRY)}`);
  await assertProblem('markers', `${entries(ENTRY)}${END}\n`);
});

test('empty: nothing between the markers', async () => {
  await assertProblem('empty', `${BEGIN}\n${END}`);
  await assertProblem('empty', `${BEGIN}\r\n \r\n\r\n${END}`);
});

test('layout: one-line entries with exactly one empty line between two', async () => {
  const other = 'fix: Keep your filter (#123)';
  await assertProblem('layout', block(ENTRY, other));
  await assertProblem('layout', block(ENTRY, '', '', other));
  await assertProblem('layout', block(ENTRY, ' ', other));
  await assertProblem('layout', block(ENTRY, 'More about it.'));
  await assertProblem('layout', block(`${ENTRY}\r${other}`));
  await assertProblem('layout', block(`${ENTRY}\u2028${other}`));
});

test('scope: an entry has none', async () => {
  await assertProblem('scope', entries('feat(ui): Show points (#123)'));
  await assertProblem('scope', entries(ENTRY, 'fix(ui)!: Keep your filter (#123)'));
});

test('form: "<type>: <Text> (#<number>)" without spaces in front', async () => {
  for (const line of ['Show points (#123)', 'feat:Show points (#123)', 'feat : Show (#123)', 'Feat: Show (#123)']) {
    await assertProblem('form', entries(line));
  }
  await assertProblem('form', entries('feat: (#123)'));
  await assertProblem('form', entries(ENTRY, '  fix: Keep your filter (#123)'));
});

test('number: an entry ends in the number of this pull request', async () => {
  for (const line of ['feat: Show points', 'feat: Show points (#12)', 'feat: Show points(#123)']) {
    await assertProblem('number', entries(line));
  }
  await assertProblem('number', entries('feat: Show points (#123).'));
});

test('first-type: the first entry has the type of the title', async () => {
  await assertProblem('first-type', entries('fix: Keep your filter (#123)'));
});

test('first-breaking: "!" exactly when the title has one', async () => {
  await assertProblem('first-breaking', entries('feat!: Show points (#123)'));
  await assertProblem('first-breaking', entries(ENTRY), { title: 'feat!: show points' });
});

test('later-breaking: only the first entry may have "!"', async () => {
  await assertProblem('later-breaking', entries(ENTRY, 'fix!: Keep your filter (#123)'));
});

test('later-type: fix or perf, or feat under a feat title', async () => {
  await assertProblem('later-type', entries(ENTRY, 'docs: Explain points (#123)'));
  await assertProblem('later-type', entries('fix: Keep your filter (#123)', ENTRY), { title: 'fix: x' });
  await assertValid(entries('perf: Open faster (#123)', 'fix: Keep your filter (#123)'), { title: 'perf: x' });
});

test('placeholder: "<", ">", TODO or TBD', async () => {
  for (const text of ['Show <thing>', 'Show a > b', 'Show TODO', 'Show TBD']) {
    await assertProblem('placeholder', entries(`feat: ${text} (#123)`));
  }
});

test('nested: a nested commit marker inside an entry', async () => {
  for (const marker of ['BEGIN_NESTED_COMMIT', 'END_NESTED_COMMIT']) {
    await assertProblem('nested', entries(`feat: Show ${marker} points (#123)`));
  }
});

test('capital: the text starts with A to Z', async () => {
  for (const text of ['show points', '`Points` view', '3 more points', 'npm packages', ' Show points', 'Éen punt']) {
    await assertProblem('capital', entries(`feat: ${text} (#123)`));
  }
  await assertProblem('capital', entries(ENTRY, 'fix: keep your filter (#123)'));
});

test('the first problem in the fixed order is reported, over all entries', async () => {
  await assertProblem('scope', entries('feat: show points (#1)', 'fix(a): Keep (#123)'));
  await assertProblem('number', entries('feat: show points (#123)', 'fix: Keep (#1)'));
});

// Draft, ready and merged

const BROKEN = entries('feat: show points (#123)');
const STATES = [
  { name: 'draft with Refs', draft: true, merged: false, prefix: 'Refs #7', missing: 'notice', broken: 'notice' },
  { name: 'draft with Fixes', draft: true, merged: false, prefix: 'Fixes #7', missing: 'error', broken: 'error' },
  { name: 'ready', draft: false, merged: false, prefix: 'Refs #7', missing: 'error', broken: 'error' },
  { name: 'merged', draft: false, merged: true, prefix: 'Fixes #7', missing: 'notice', broken: 'error' },
];

for (const state of STATES) {
  test(`${state.name}: missing, valid and broken`, async () => {
    const overrides = { draft: state.draft, merged: state.merged };
    const missing = await run(`${state.prefix}\n`, overrides);
    assert.equal(missing.code, 'missing');
    assert.equal(missing.level, state.missing);
    const broken = await run(`${state.prefix}\n\n${BROKEN}`, overrides);
    assert.equal(broken.code, 'capital');
    assert.equal(broken.level, state.broken);
    await assertValid(`${state.prefix}\n\n${entries(ENTRY)}`, overrides);
  });
}

test('missing has its own text in a draft and on a merged pull request', async () => {
  const draft = await run('Refs #7', { draft: true });
  assert.equal(
    draft.message,
    `No changelog text yet. Write it after the review has passed, in the edit that changes Refs to Fixes.${SEE}`,
  );
  const merged = await run('Fixes #7', { merged: true });
  assert.equal(merged.message, `This merged pull request has no changelog text, so the changelog shows its title.${SEE}`);
});

test('a draft is strict when its body starts with a closing keyword', async () => {
  for (const start of ['Fixes #7', 'closes #7', 'Resolved: #7', '﻿\r\nfix owner/repo#7']) {
    assert.equal((await run(start, { draft: true })).level, 'error', start);
  }
  for (const start of ['Refs #7', 'This fixes #7', 'Fixes the bug']) {
    assert.equal((await run(start, { draft: true })).level, 'notice', start);
  }
});

test('input: a missing title, number, draft flag or merged flag is always an error', async () => {
  for (const name of ['title', 'number', 'draft', 'merged']) {
    const result = await run(entries(ENTRY), { draft: true, [name]: undefined });
    assert.equal(result.code, 'input', name);
    assert.equal(result.level, 'error', name);
    assert.ok(result.message.endsWith(SEE));
  }
});

// The hidden line

const HIDDEN = 'chore: changelog text is in #100 (#123)';

function reader(status, payload, calls = []) {
  return {
    token: 'token',
    repository: 'owner/repo',
    fetch: async (url, init) => {
      calls.push({ url, init });
      return new Response(typeof payload === 'string' ? payload : JSON.stringify(payload), { status });
    },
  };
}

const MERGED = { merged: true, base: { ref: 'main' } };

test('hidden line: green when it names a pull request merged into main', async () => {
  const calls = [];
  const result = await run(entries(HIDDEN), {}, reader(200, MERGED, calls));
  assert.deepEqual(result, {
    level: 'ok',
    code: 'hidden',
    message: 'ok: the hidden line names a merged pull request',
  });
  assert.equal(calls.length, 1);
  assert.equal(calls[0].url, 'https://api.github.com/repos/owner/repo/pulls/100');
  assert.equal(calls[0].init.headers.Authorization, 'Bearer token');
  assert.ok(calls[0].init.signal instanceof AbortSignal);
});

test('hidden line: what GitHub answers decides', async () => {
  const cases = [
    ['hidden-not-merged', reader(200, { merged: false, base: { ref: 'main' } })],
    ['hidden-not-merged', reader(200, { merged: true, base: { ref: 'other' } })],
    ['hidden-not-merged', reader(404, { message: 'Not Found' })],
    ['hidden-unreadable', reader(500, MERGED)],
    ['hidden-unreadable', reader(200, 'not json')],
    ['hidden-unreadable', reader(200, 'null')],
    ['hidden-unreadable', reader(200, {})],
    [
      'hidden-unreadable',
      {
        repository: 'owner/repo',
        fetch: async () => {
          throw new DOMException('timed out', 'TimeoutError');
        },
      },
    ],
    ['hidden-unreadable', { fetch: async () => assert.fail('no repository, so nothing to read') }],
  ];
  for (const [code, options] of cases) {
    const result = await run(entries(HIDDEN), {}, options);
    assert.equal(result.code, code, result.message);
    assert.equal(result.level, 'error');
    assert.ok(result.message.endsWith(SEE));
  }
});

test('hidden line: a problem GitHub is not asked about', async () => {
  const never = { repository: 'owner/repo', fetch: async () => assert.fail('not asked') };
  const cases = [
    ['hidden-form', entries('chore: changelog text is in #100')],
    ['hidden-form', entries('chore: changelog text is in #100 (#12)')],
    ['hidden-form', entries('chore: the text is in #100 (#123)')],
    ['hidden-form', entries('chore(x): changelog text is in #100 (#123)')],
    ['hidden-form', entries(ENTRY, HIDDEN)],
    ['hidden-form', entries(`${HIDDEN} and more`)],
    ['hidden-self', entries('chore: changelog text is in #123 (#123)')],
  ];
  for (const [code, body] of cases) {
    assert.equal((await run(body, {}, never)).code, code, body);
  }
  const breaking = await run(entries(HIDDEN), { title: 'feat!: x' }, never);
  assert.equal(breaking.code, 'hidden-breaking');
});

test('hidden line: a draft with Refs gets a notice', async () => {
  const result = await run(`Refs #7\n\n${entries(HIDDEN)}`, { draft: true }, reader(404, {}));
  assert.equal(result.code, 'hidden-not-merged');
  assert.equal(result.level, 'notice');
});

// The repository's own files

const readRepoFile = (file) =>
  readFileSync(new URL(`../../${file}`, import.meta.url), 'utf8').replaceAll('\r\n', '\n');

test('pr-privacy.yml: runs the check on the right events, with only the repository and the token in env', () => {
  const workflow = readRepoFile('.github/workflows/pr-privacy.yml');
  assert.match(workflow, /^ {4}types: \[opened, edited, synchronize, reopened, ready_for_review\]$/m);

  const runLines = workflow.split('\n').filter((line) => /^\s*(- )?run:/.test(line));
  for (const line of runLines) {
    assert.ok(!line.includes('${{') && !/run: *[|>]/.test(line), line);
  }

  const steps = workflow.split(/^ {6}- /m).slice(1);
  const names = runLines.map((line) => line.trim().replace('run: ', ''));
  assert.deepEqual(names, [
    'node --test scripts/tests/check-pr-privacy.test.mjs',
    'node --test scripts/tests/check-pr-changelog.test.mjs',
    'node scripts/check-pr-privacy.mjs',
    'node scripts/check-pr-changelog.mjs',
  ]);

  const check = steps.find((step) => step.includes('run: node scripts/check-pr-changelog.mjs'));
  assert.match(check, /^ {8}if: \$\{\{ !cancelled\(\) \}\}$/m);
  for (const [name, value] of [
    ['REPOSITORY', 'github.repository'],
    ['GITHUB_TOKEN', 'github.token'],
  ]) {
    assert.ok(check.includes(`\n          ${name}: \${{ ${value} }}\n`), name);
  }
  assert.equal(workflow.split('GITHUB_TOKEN').length - 1, 1, 'no other step gets the token');
  assert.equal(workflow.split('github.token').length - 1, 1);
});

// The log of a job prints env: and run: lines after their expressions are filled in.
test('no workflow of our own puts published text in an expression', () => {
  const text = /\.(title|body|message)\b|\bhead\.(ref|label)\b|\bhead_ref\b|toJSON\(\s*github\b/i;
  // Each expression as a whole, also over several lines or with }} in a string, with ['name'] read as .name.
  const leaks = (yaml) =>
    [...yaml.matchAll(/\$\{\{(?:'[^']*'|(?!\}\})[^'])*\}\}/g)].filter(([found]) => text.test(found.replace(/\[\s*'(\w+)'\s*\]/g, '.$1')));

  for (const sample of [
    'github.event.pull_request.title',
    'github.event.pull_request.head.ref',
    'github.head_ref',
    'toJSON(github.event)',
    "format('{0}', github.event.pull_request.title)",
    "format('{{0}}', github.event.pull_request.title)",
    "github.event.pull_request['body']",
    "github.event.pull_request['head']['ref']",
    'github.event.issue.number ||\n  github.event.issue.title',
  ]) {
    for (const quote of ['', "'", '"']) {
      assert.equal(leaks(`X: ${quote}\${{ ${sample} }}${quote}\n`).length, 1, `${quote}${sample}`);
    }
  }
  assert.equal(leaks('X: ${{ github.ref_name }}\n# the title\nY: ${{ github.event.pull_request.number }}\n').length, 0);

  const folder = new URL('../../.github/workflows/', import.meta.url);
  const files = readdirSync(folder).filter((file) => /\.ya?ml$/.test(file) && !file.endsWith('.lock.yml'));
  assert.ok(files.includes('pr-title.yml') && files.includes('pr-privacy.yml'));
  for (const file of files) {
    const yaml = readRepoFile(`.github/workflows/${file}`);
    assert.deepEqual(leaks(yaml).map(([found]) => found), [], file);
  }
  assert.doesNotMatch(readRepoFile('.github/workflows/private-data.yml'), /fetch-depth: 0\b/, 'git then prints every branch name');
});

test('the template has the section, a capital in its "Good" line and no marker word', () => {
  const template = readRepoFile('.github/pull_request_template.md');
  assert.match(template, /^## Summary\n\n## Changelog text\n/m);
  assert.match(template, /^Good: fix: [A-Z]/m);
  for (const marker of [BEGIN, END, 'BEGIN_NESTED_COMMIT', 'END_NESTED_COMMIT']) {
    assert.ok(!template.includes(marker), marker);
  }
});

test('the form example in AGENTS.md passes the check', async () => {
  const section = readRepoFile('AGENTS.md').split('\n### Changelog text\n')[1]?.split('\n### ')[0] ?? '';
  const example = /^ {2}```\n([\s\S]*?)^ {2}```$/m.exec(section)?.[1] ?? '';
  await assertValid(example.replace(/^ {2}/gm, ''));
});

// Command line

function runCli(pull, event) {
  const base = Object.fromEntries(
    Object.entries(process.env).filter(([name]) => !/^(REPOSITORY|GITHUB_TOKEN)$/.test(name)),
  );
  const folder = mkdtempSync(path.join(os.tmpdir(), 'pr-changelog-'));
  try {
    const file = path.join(folder, 'event.json');
    const full = { title: 'feat: x', number: 123, body: null, draft: false, merged: false, ...pull };
    writeFileSync(file, event ?? JSON.stringify({ pull_request: full }));
    return spawnSync(process.execPath, [SCRIPT], { env: { ...base, GITHUB_EVENT_PATH: file }, encoding: 'utf8' });
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

const MARKER = 'planted-marker';
const HOSTILE = `::error::${MARKER}\n::add-mask::${MARKER}\n##[error]${MARKER}\n`;

test('CLI: one fixed line and the exit code, never the title or body', () => {
  const cases = [
    [1, /^::error title=Changelog text::/, { body: HOSTILE }],
    [1, /^::error title=Changelog text::/, { body: entries(`feat: ${MARKER} (#123)`), title: `feat: ${HOSTILE}` }],
    [0, /^::notice title=Changelog text::/, { body: HOSTILE, draft: true }],
    [0, /^ok: the changelog text is valid\n$/, { body: entries(`feat: Show ${MARKER} (#123)`) }],
    [0, /^ok: this type needs no changelog text\n$/, { body: HOSTILE, title: `ci: ${MARKER}` }],
    [0, /^pr-title reports this title\n$/, { body: HOSTILE, title: HOSTILE }],
    [1, /could not be checked/, { body: entries(HIDDEN) }],
  ];
  for (const [status, expected, pull] of cases) {
    const result = runCli(pull);
    const output = `${result.stdout}${result.stderr}`;
    assert.equal(result.status, status, output);
    assert.match(result.stdout, expected);
    assert.match(result.stdout, /^[^\r\n]+\n$/);
    assert.ok(!output.includes(MARKER), 'nothing from the title or body is echoed');
  }
});

test('CLI: a missing or unreadable flag is an input error', () => {
  const rows = [[{ draft: null }], [{ merged: 'yes' }], [{ number: null }], [{ title: '' }], [{}, `${MARKER} {`], [{}, '{}']];
  for (const [pull, event] of rows) {
    const result = runCli({ body: entries(ENTRY), ...pull }, event);
    assert.ok(!`${result.stdout}${result.stderr}`.includes(MARKER));
    assert.equal(result.status, 1, result.stdout);
    assert.ok(result.stdout.includes('did not receive'), result.stdout);
  }
});
