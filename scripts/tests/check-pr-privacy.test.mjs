import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { checkPrivacy } from '../check-pr-privacy.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const SCRIPT = path.join(here, '..', 'check-pr-privacy.mjs');
const TEMPLATE = path.join(here, '..', '..', '.github', 'pull_request_template.md');

const REPOSITORY = 'owner/repo';
const TICKED = '- [x] Privacy (ADR-0017): not applicable here; this change touches no session data.';
const MARKER = 'planted-marker';

function check(body, overrides = {}) {
  return checkPrivacy({
    body,
    author: 'qvotaxon',
    headRef: 'feat/x',
    headRepo: REPOSITORY,
    repository: REPOSITORY,
    ...overrides,
  });
}

function assertPasses(body, overrides) {
  const result = check(body, overrides);
  assert.equal(result.ok, true, result.message);
  assert.equal(result.exempt, false);
}

function assertFails(body, fragment, overrides) {
  const result = check(body, overrides);
  assert.equal(result.ok, false);
  assert.equal(result.exempt, false);
  assert.ok(result.message.includes(fragment), result.message);
}

const NO_LINE = 'no privacy line';
const NOT_TICKED = 'not ticked';

// Pass

test('1: a ticked x line under Scope notes passes', () => {
  assertPasses(`## Scope notes\n\n${TICKED}\n\nOwner follow-up: none\n`);
});

test('2: a ticked X line passes', () => {
  assertPasses(`## Scope notes\n\n${TICKED.replace('[x]', '[X]')}\n`);
});

test('3: the real ticked line of #268 passes', () => {
  assertPasses(
    '## Scope notes\n\n- [x] Privacy (ADR-0017): not applicable here; this change adds the checklist item and touches no session data.\n',
  );
});

test('4: lone CR and CRLF line breaks are normalised, with a closed fence before the line', () => {
  assertPasses(`## Scope notes\r\r${TICKED}\r`);
  assertPasses(`## Summary\r\n\r\n\`\`\`\r\ncode\r\n\`\`\`\r\n\r\n## Scope notes\r\n\r\n${TICKED}\r\n`);
});

test('4a: a CRLF-closed fence hides the line inside it', () => {
  assertFails('## Scope notes\r\n\r\n```\r\n' + TICKED + '\r\n```\r\n', NO_LINE);
});

test('4c: U+2028 and U+2029 inside a fence or comment opener line do not stop it opening', () => {
  assertFails(`\`\`\`js x\n${TICKED}\n\`\`\`\n`, NO_LINE);
  assertFails(`\`\`\`js x\n${TICKED}\n\`\`\`\n`, NO_LINE);
  assertFails(`<!-- a b\n${TICKED}\n-->\n`, NO_LINE);
  assertFails(`<!-- a b\n${TICKED}\n-->\n`, NO_LINE);
});

test('4b: a leading BOM is stripped', () => {
  assertPasses(`﻿${TICKED}\n`);
});

test('5: not applicable ticked passes', () => {
  assertPasses(
    '## Scope notes\n\n- [x] Privacy (ADR-0017): not applicable; this change touches no session data.\n',
  );
});

// Fail

test('6: a body without the line fails (older template shape)', () => {
  assertFails('## Summary\n\nFix.\n\n## Scope notes\n\nOwner follow-up: none\n', NO_LINE);
});

test('7: an unticked box fails', () => {
  assertFails(TICKED.replace('[x]', '[ ]') + '\n', NOT_TICKED);
});

test('8: two privacy lines fail, ticked or not', () => {
  assertFails(`${TICKED}\n\n${TICKED}\n`, 'appears 2 times');
  assertFails(`${TICKED}\n\n${TICKED.replace('[x]', '[ ]')}\n`, 'appears 2 times');
});

test('9: a ticked line only inside a fence fails, closed or unclosed', () => {
  assertFails(`## Scope notes\n\n\`\`\`\n${TICKED}\n\`\`\`\n`, NO_LINE);
  assertFails(`## Scope notes\n\n\`\`\`\n${TICKED}\n`, NO_LINE);
});

test('10: a ticked line inside an indented tilde fence after a heading fails', () => {
  assertFails(`## Scope notes\n\n  ~~~\n${TICKED}\n  ~~~\n`, NO_LINE);
});

test('11: a quoted ticked line fails', () => {
  assertFails(`> ${TICKED}\n`, NO_LINE);
});

test('12: a ticked line only inside a multi-line HTML comment fails', () => {
  assertFails(`<!--\n${TICKED}\n-->\n`, NO_LINE);
});

test('13: an indented ticked line fails', () => {
  assertFails(`  ${TICKED}\n`, NO_LINE);
});

test('14: an empty body fails', () => {
  assertFails('', NO_LINE);
});

test('15: a null or absent body fails', () => {
  assertFails(null, NO_LINE);
  assertFails(undefined, NO_LINE);
});

test('16: the unedited template fails', () => {
  assertFails(fs.readFileSync(TEMPLATE, 'utf8'), NOT_TICKED);
});

// Exemptions

test('18: Dependabot with a generated body is exempt', () => {
  const body = 'Bumps x from 1 to 2.\n\n[//]: # (dependabot-start)\n<details>\n<summary>Release notes</summary>\n</details>\n';
  const result = check(body, { author: 'dependabot[bot]', headRef: 'dependabot/npm_and_yarn/x-2' });
  assert.equal(result.ok, true);
  assert.equal(result.exempt, true);
});

test('19: release-please from this repository is exempt', () => {
  const body = ':robot: I have created a release *beep* *boop*\n\n---\n\n<details><summary>1.8.0</summary>\n\n## 1.8.0\n\n</details>\n';
  const result = check(body, { headRef: 'release-please--branches--main' });
  assert.equal(result.ok, true);
  assert.equal(result.exempt, true);
});

test('20: a fork with the release-please head ref is not exempt', () => {
  assertFails('Release.\n', NO_LINE, {
    headRef: 'release-please--branches--main',
    headRepo: 'someone/repo',
  });
});

test('21: the release-please head ref with an empty or null head repo is not exempt', () => {
  assertFails('Release.\n', NO_LINE, { headRef: 'release-please--branches--main', headRepo: '' });
  assertFails('Release.\n', NO_LINE, { headRef: 'release-please--branches--main', headRepo: null });
  assertFails('Release.\n', NO_LINE, {
    headRef: 'release-please--branches--main',
    headRepo: '',
    repository: '',
  });
});

test('22: the owner account on an ordinary branch is not exempt', () => {
  assertFails('Fix.\n', NO_LINE, { author: 'qvotaxon' });
});

test('32: another [bot] login is not exempt', () => {
  assertFails('Bump.\n', NO_LINE, { author: 'renovate[bot]' });
});

test('33: the Claude coding agent app is not exempt', () => {
  assertFails('Work.\n', NO_LINE, { author: 'Claude' });
});

// Template drift

test('23: the real template fails as it is, with one unticked privacy line', () => {
  const template = fs.readFileSync(TEMPLATE, 'utf8');
  assert.equal(template.split('\n').filter((l) => l.startsWith('- [ ] Privacy (ADR-0017):')).length, 1);
  assertFails(template, NOT_TICKED);
});

test('24: the real template passes with its privacy box ticked', () => {
  const template = fs.readFileSync(TEMPLATE, 'utf8');
  assertPasses(template.replace(/^- \[ \] Privacy \(ADR-0017\):/m, '- [x] Privacy (ADR-0017):'));
});

// Scanner order

test('25: a comment block holding one unpaired fence line does not hide a later line', () => {
  assertPasses(`<!--\n\`\`\`\nnote\n-->\n\n${TICKED}\n`);
});

test('26: a fence holding a line that opens a comment does not hide a later line', () => {
  assertPasses(`\`\`\`\n<!-- open\n\`\`\`\n\n${TICKED}\n`);
});

test('27: an unclosed <!-- that does not start a line is literal text', () => {
  assertPasses(`Use \`<!--\` here\n\n${TICKED}\n`);
  assertPasses(`prose <!-- unclosed\n\n${TICKED}\n`);
});

test('27c: an inline comment inside the prefix is not removed, so the line does not match', () => {
  assertFails('- [x] <!-- c -->Privacy (ADR-0017): x\n', NO_LINE);
});

// Comment and fence fidelity

test('28: an unclosed comment block that starts a line hides the rest', () => {
  assertFails(`<!-- unclosed\n\n${TICKED}\n`, NO_LINE);
});

test('29: text after --> on a comment block line does not count', () => {
  assertFails('<!-- note -->- [x] Privacy (ADR-0017): x\n', NO_LINE);
  assertFails('<!--\nnote\n-->- [x] Privacy (ADR-0017): x\n', NO_LINE);
});

test('30: a fence closes only on the same character, at least as long, without an info string', () => {
  assertPasses(`\`\`\`\n~~~\n\`\`\`\n\n${TICKED}\n`);
  assertPasses(`\`\`\`\`\n\`\`\`\n\`\`\`\`\n\n${TICKED}\n`);
  assertPasses(`\`\`\`\n\`\`\`js\n\`\`\`\n\n${TICKED}\n`);
});

test('31: a line of inline code with triple backticks is not a fence', () => {
  assertPasses(`\`\`\`x\`\`\` text\n\n${TICKED}\n`);
});

// CLI

function runCli({ body = null, author = 'qvotaxon', ref = 'feat/x', event } = {}) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'pr-privacy-'));
  try {
    const file = path.join(folder, 'event.json');
    const pull = { body, user: { login: author }, head: { ref, repo: { full_name: REPOSITORY } } };
    fs.writeFileSync(file, event ?? JSON.stringify({ pull_request: pull }));
    return spawnSync(process.execPath, [SCRIPT], {
      env: { ...process.env, REPOSITORY, GITHUB_EVENT_PATH: file },
      encoding: 'utf8',
    });
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

function assertNoMarker(result) {
  const output = `${result.stdout}${result.stderr}`;
  assert.ok(output.length > 0, 'the script prints a fixed line');
  assert.ok(!output.includes(MARKER), 'the body is never echoed');
  assert.ok(!output.includes('::add-mask::'), 'no body line is echoed');
}

const HOSTILE = `::error::${MARKER}\n::add-mask::${MARKER}\n##[error]${MARKER}\n`;

test('17: the CLI never echoes the body, on fail, pass or exempt', () => {
  const failing = runCli({ body: HOSTILE });
  assert.equal(failing.status, 1);
  assertNoMarker(failing);
  assert.match(failing.stdout, /^::error title=PR privacy::[^%\r\n]+\n$/);
  assert.ok(failing.stdout.includes('- [ ] Privacy (ADR-0017):'));

  const passing = runCli({ body: `${HOSTILE}\n${TICKED}\n` });
  assert.equal(passing.status, 0);
  assertNoMarker(passing);
  for (const line of passing.stdout.split('\n')) {
    assert.ok(!line.startsWith('::') && !line.startsWith('##['), line);
  }

  const exempt = runCli({ body: HOSTILE, author: 'dependabot[bot]' });
  assert.equal(exempt.status, 0);
  assertNoMarker(exempt);
  assert.match(exempt.stdout, /^exempt: Dependabot pull request\n$/);
  for (const line of exempt.stdout.split('\n')) {
    assert.ok(!line.startsWith('::') && !line.startsWith('##['), line);
  }
});

test('17b: the CLI exempts release-please from this repository and fails a missing body', () => {
  const release = runCli({ body: 'Release.\n', ref: 'release-please--branches--main' });
  assert.equal(release.status, 0);
  assert.match(release.stdout, /^exempt: release-please pull request\n$/);

  const missing = runCli({});
  assert.equal(missing.status, 1);
  assert.match(missing.stdout, /no privacy line/);
});

test('17c: an event that cannot be read fails, and its text is not echoed', () => {
  const broken = runCli({ event: `${MARKER} {` });
  assert.equal(broken.status, 1);
  assertNoMarker(broken);
});
