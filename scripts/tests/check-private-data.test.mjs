// Every value here is made up, and is put together at run time so that this file passes the check it tests.

import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { ALLOWLIST_PATH, CATEGORIES, TERM_CATEGORY, addedLines, parseAllowlist, parseTerms, scanText } from '../check-private-data.mjs';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const SCRIPT = path.join(ROOT, 'scripts', 'check-private-data.mjs');
const INSTALLER = path.join(ROOT, 'scripts', 'install-private-data-guard.mjs');

const WHO = 'quill' + 'feather';
const BS = '\\';
const win = (name, sep = BS) => ['C:', 'Users', name, 'code'].join(sep);
const MAIL = `${WHO}@${'widgets'}-inc.nl`;
const IP = ['192', '168', '7', '21'].join('.');
const GH_TOKEN = 'ghp' + '_' + 'a1B2'.repeat(9);

// [category, text]
const FOUND = [
  ['profile path', `see ${win(WHO)}`],
  ['profile path', win(WHO, '/')],
  ['profile path', win(WHO, BS + BS)],
  ['profile path', `/c/Users/${WHO}/code`],
  ['profile path', `/mnt/c/Users/${WHO}/code`],
  ['profile path', `cd /home/${WHO}/code`],
  ['profile path', `"/Users/${WHO}"`],
  ['profile path', `C--Users-${WHO}-code`],
  ['synced folder', `OneDrive - ${'Wid'}gets`],
  ['synced folder', `Dropbox (${'Wid'}gets)`],
  ['network share', `copy ${BS}${BS}${WHO}01${BS}data`],
  ['network share', `"${BS.repeat(4)}${WHO}01${BS.repeat(2)}data"`],
  ['e-mail address', `mail ${MAIL} now`],
  ['e-mail address', `<${MAIL}>`],
  ['private address', `http://${IP}:8080/`],
  ['private address', ['10', '20', '30', '40'].join('.')],
  ['private address', ['172', '20', '1', '9'].join('.')],
  ['internal host', `https://${WHO}.${'corp'}/x`],
  ['tenant host', `https://${WHO}.${'sharepoint'}.com/sites`],
  ['tenant host', `https://${'dev.azure'}.com/${WHO}/_git`],
  ['token', GH_TOKEN],
  ['token', 'AKIA' + 'ABCD'.repeat(4)],
  ['token', `-----BEGIN RSA ${'PRIVATE'} KEY-----`],
];

const CLEAN = [
  'C:\\Users\\YOUR_NAME\\AppData', 'C:/Users/me/.claude', '/home/runner/work', '/Users/<name>/x', 'C:\\Users\\%USERNAME%\\x', '$HOME/x',
  'C:\\Users\\$env:USERNAME\\x', 'https://github.com/home/start', 'GET /home', '\\\\server\\share\\x', '"\\\\.\\pipe\\name"',
  'cwd: C:\\\\work\\\\demo\\nname', '/\\d+\\w+/', 'somebody@example.com', 'x@users.noreply.github.com', 'noreply@anthropic.com', 'git@github.com:o/r.git',
  'actions/checkout@v7.0.1', 'pnpm@10.1.0', 'with-@notes.txt', 'logo@2x.webp', '10.0.26300', '10.0.0.0/8', '192.168.0.0/16', '10.0.26300.1', '1.10.2.3.4', '127.0.0.1',
  'settings.local.json', '.env.local', 'https://contoso.sharepoint.com', 'https://dev.azure.com/<org>', 'https://marketplace.visualstudio.com/items',
  'actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1', 'A normal sentence about OneDrive - and nothing else.', '',
];

test('every rule finds its shape', () => {
  for (const [index, [category, text]] of FOUND.entries()) assert.deepEqual(scanText(`first line\n${text}`), [{ category, line: 2 }], `row ${index}`);
  assert.deepEqual([...new Set(FOUND.map(([category]) => category))].sort(), [...CATEGORIES].sort(), 'every category has a row');
});

test('placeholders and lookalikes pass', () => {
  for (const text of CLEAN) assert.deepEqual(scanText(text), [], text);
});

test('owner terms: case, joined and separated forms are found; parts of words are not', () => {
  const terms = parseTerms('# a comment\n\nQuill Feather\nab\r\nWid.get\n');
  assert.equal(terms.tooShort, 1);
  for (const text of ['quill feather', 'QUILL.FEATHER', 'quillfeather', 'by quill-feather,', 'wid.get']) assert.deepEqual(scanText(text, terms), [{ category: TERM_CATEGORY, line: 1 }], text);
  for (const text of ['quillfeathers', 'widXget', 'ab', 'a comment']) assert.deepEqual(scanText(text, terms), [], text);
});

test('owner terms: accents match in both Unicode forms', () => {
  const terms = parseTerms('Zoë');
  assert.equal(scanText('zoe\u0308', terms).length, 1);
});

test('the diff reader keeps line numbers, and an added line that looks like a header stays content', () => {
  const diff = ['diff --git a/x.md b/x.md', '--- a/x.md', '+++ b/x.md', '@@ -3 +3,2 @@ title', '-old', '+new', '+++ b/fake.md', '@@ -9,0 +11 @@', '+last', 'diff --git a/a.png b/b.png', 'rename to b.png', ''].join('\n');
  const { added, files } = addedLines(diff);
  assert.deepEqual(added, [{ file: 'x.md', line: 3, text: 'new' }, { file: 'x.md', line: 4, text: '++ b/fake.md' }, { file: 'x.md', line: 11, text: 'last' }]);
  assert.deepEqual(files, ['x.md', 'b.png']);
});

test('the allowlist: the shipped one is valid, and a bad one is refused', () => {
  assert.ok(Array.isArray(parseAllowlist(readFileSync(ALLOWLIST_PATH, 'utf8'))));
  const entry = { category: 'e-mail address', path: 'a/b.md', reason: 'public licence text' };
  assert.equal(parseAllowlist(JSON.stringify([entry])).length, 1);
  for (const bad of [{ category: TERM_CATEGORY }, { category: 'nothing' }, { path: 'a/*' }, { path: '' }, { reason: ' ' }, { reason: MAIL }]) {
    assert.throws(() => parseAllowlist(JSON.stringify([{ ...entry, ...bad }])), Error);
  }
  assert.throws(() => parseAllowlist(`${WHO} [`), (error) => !error.message.includes(WHO));
  assert.throws(() => parseAllowlist(JSON.stringify([entry]), parseTerms('licence')), /private value/);
});

// ---- whole runs in throwaway repositories ----

function sandbox(t) {
  const folder = mkdtempSync(path.join(os.tmpdir(), 'private-data-'));
  t.after(() => rmSync(folder, { recursive: true, force: true, maxRetries: 3 }));
  const repo = path.join(folder, 'repo');
  mkdirSync(repo);
  // No configuration of the person who runs the test, and none of its CI environment.
  const env = { ...process.env, GIT_CONFIG_GLOBAL: path.join(folder, 'none'), GIT_CONFIG_NOSYSTEM: '1', GITHUB_ACTIONS: '', PRIVATE_DATA_TERMS: '', PRIVATE_DATA_TERMS_FILE: '' };
  for (const name of Object.keys(env)) if (/^GIT_(DIR|WORK_TREE|INDEX_FILE|COMMON_DIR|PREFIX|AUTHOR_|COMMITTER_)/.test(name)) delete env[name];
  const git = (...args) => execFileSync('git', args, { cwd: repo, env, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
  const tryGit = (...args) => spawnSync('git', args, { cwd: repo, env, encoding: 'utf8' });
  const check = (args, extra = {}, input = '') => {
    const result = spawnSync(process.execPath, [SCRIPT, ...args], { cwd: repo, env: { ...env, ...extra }, encoding: 'utf8', input });
    return { code: result.status, output: result.stdout + result.stderr };
  };
  const write = (name, text) => {
    mkdirSync(path.dirname(path.join(repo, name)), { recursive: true });
    writeFileSync(path.join(repo, name), text);
  };
  const save = (name, text, message = `add ${name}`) => {
    write(name, text);
    git('add', '--', name);
    git('commit', '-q', '-m', message);
    return git('rev-parse', 'HEAD');
  };
  git('init', '-q', '-b', 'main');
  git('config', 'user.name', 'example');
  git('config', 'user.email', 'example@users.noreply.github.com');
  save('README.md', 'hello\n', 'first');
  return { folder, repo, env, git, tryGit, check, write, save };
}

function assertFound({ code, output }, ...parts) {
  assert.equal(code, 1, output);
  for (const part of parts) assert.ok(output.includes(part), output);
  for (const secret of [WHO, MAIL, IP, GH_TOKEN]) assert.ok(!output.toLowerCase().includes(secret.toLowerCase()), 'the output repeats a value');
}

function pullRequest(s, base, head, { title = 'docs: x', body = '', ref = 'docs/x', author = 'example', ...env } = {}) {
  const file = path.join(s.folder, 'event.json');
  writeFileSync(file, JSON.stringify({ pull_request: { title, body, user: { login: author }, base: { sha: base }, head: { sha: head, ref } } }));
  return { GITHUB_EVENT_PATH: file, ...env };
}

test('pull request: only added lines count, and every published text is checked', (t) => {
  const s = sandbox(t);
  const base = s.save('old.md', `${win(WHO)}\n`);
  const head = s.save('new.md', 'fine\n');
  const run = (extra) => s.check(['--pull-request'], pullRequest(s, base, head, extra));
  assert.equal(run().code, 0, 'old content does not turn the check red');
  assertFound(run({ title: `docs: ${MAIL}` }), 'pull request title');
  assertFound(run({ body: `ok\n${win(WHO)}` }), 'pull request body, line 2');
  assertFound(run({ ref: `docs/${WHO}`, PRIVATE_DATA_TERMS: WHO }), 'owner term: branch name');
  assert.equal(run({ body: MAIL, author: 'dependabot[bot]' }).code, 0, 'quoted release notes of others');
  const next = s.save('new.md', `fine\n${GH_TOKEN}\n`, `about ${IP}`);
  assertFound(s.check(['--pull-request'], pullRequest(s, base, next)), 'token: changed files, new.md, line 2', 'private address: commit', 'message, line 1');
});

test('pull request: a file name with a private value is not repeated', (t) => {
  const s = sandbox(t);
  const base = s.git('rev-parse', 'HEAD');
  const head = s.save(`${WHO}.md`, `${MAIL}\n`, 'add a file');
  assertFound(s.check(['--pull-request'], pullRequest(s, base, head, { PRIVATE_DATA_TERMS: WHO })), '(path withheld)', 'a file path');
});

test('pull request: a line that a later commit removed is a warning, and the public author name is left alone', (t) => {
  const s = sandbox(t);
  const base = s.git('rev-parse', 'HEAD');
  s.git('config', 'user.name', WHO);
  s.save('a.md', `${MAIL}\n`, 'one');
  const head = s.save('a.md', 'clean\n', 'two');
  const { code, output } = s.check(['--pull-request'], pullRequest(s, base, head, { PRIVATE_DATA_TERMS: WHO }));
  assert.equal(code, 0, output);
  assert.match(output, /Warning: .*e-mail address: commit [0-9a-f]{10}, a\.md, line 1/);
  assert.ok(!output.includes(WHO));
  assert.ok(!output.includes('No private data found.'), output);

  s.save(`${WHO}.md`, 'x\n', 'three');
  s.git('rm', '-q', `${WHO}.md`);
  s.git('commit', '-q', '-m', 'four');
  const named = s.check(['--pull-request'], pullRequest(s, head, s.git('rev-parse', 'HEAD'), { PRIVATE_DATA_TERMS: WHO }));
  assert.equal(named.code, 0, named.output);
  assert.match(named.output, /Warning: .*owner term: commit [0-9a-f]{10}, a file path/);
  assert.ok(!named.output.includes(WHO));
});

test('published text: an issue, a comment and a review are read, and an event without them is an error', (t) => {
  const s = sandbox(t);
  const run = (event) => {
    const file = path.join(s.folder, 'event.json');
    writeFileSync(file, typeof event === 'string' ? event : JSON.stringify(event));
    return s.check(['--published-text'], { GITHUB_EVENT_PATH: file, PRIVATE_DATA_TERMS: WHO });
  };
  const issue = { number: 12, title: 'fine', body: null };
  const bad = { id: 34, body: `ok\n${win(WHO)}` };
  assert.equal(run({ issue }).code, 0);
  assertFound(run({ issue: { ...issue, title: `for ${WHO}` } }), 'owner term: issue 12, title', 'An old title stays visible');
  assertFound(run({ issue: { ...issue, body: MAIL } }), 'issue 12, body, line 1');
  assertFound(run({ issue, comment: bad }), 'profile path: comment 34 on 12, body, line 2');
  assertFound(run({ pull_request: { number: 5 }, comment: bad }), 'comment 34 on 5');
  assertFound(run({ pull_request: { number: 5 }, review: bad }), 'review 34 on 5');
  assert.equal(run({ issue: { ...issue, body: MAIL }, comment: { id: 1, body: 'fine' } }).code, 0, 'only the text that was just published');
  for (const event of [{}, 'null', `${WHO} {`, { issue: { title: WHO } }]) {
    const { code, output } = run(event);
    assert.equal(code, 2, output);
    assert.ok(!output.includes(WHO));
  }
});

test('the workflow for published text runs trusted code, for the owner only, and writes nothing', () => {
  const workflow = readFileSync(path.join(ROOT, '.github/workflows/private-data-text.yml'), 'utf8');
  assert.match(workflow, /^ {10}ref: \$\{\{ github\.event\.repository\.default_branch \}\}\r?$/m);
  // Exact, because without the author of the comment or review anyone could try words on an issue of the owner.
  assert.ok(workflow.includes("\n    if: ${{ (github.event.comment.user.login || github.event.review.user.login || github.event.issue.user.login) == github.repository_owner }}"));
  assert.match(workflow, /^run-name: "Private data in #\$\{\{ github\.event\.issue\.number \|\| github\.event\.pull_request\.number \}\}"\r?$/m, 'the default name is the title');
  assert.match(workflow, /^permissions:\r?\n {2}contents: read\r?\n\r?\n/m);
  assert.equal(workflow.match(/permissions:|: write\b/g).length, 1);
});

test('files that git calls binary are read when they hold text', (t) => {
  const s = sandbox(t);
  const base = s.save('.gitattributes', 'hidden.md -diff\n');
  s.write('wide.txt', Buffer.from(`\uFEFFone\r\n${MAIL}\r\n`, 'utf16le'));
  s.write('image.png', Buffer.from(Array.from({ length: 4000 }, (_, i) => (i * 7919 + (i >> 3)) % 256)));
  s.git('add', 'wide.txt', 'image.png');
  const head = s.save('hidden.md', `${MAIL}\n`);
  assertFound(s.check(['--pull-request'], pullRequest(s, base, head)), 'wide.txt, line 2', 'hidden.md, line 1');
  assertFound(s.check(['--tree']), 'wide.txt, line 2');
});

test('a very long line does not slow the check down', () => {
  for (const part of ['a', 'a.', 'a@', '1.', 'a-', '\\\\a', 'C:', 'eyJ']) {
    const start = performance.now();
    scanText(part.repeat(400_000));
    assert.ok(performance.now() - start < 3000, `slow on ${part}`);
  }
});

test('an error is never clean: exit code 2 without a value', (t) => {
  const s = sandbox(t);
  const wide = path.join(s.folder, 'wide.txt');
  writeFileSync(wide, Buffer.from(`\uFEFF${WHO}\n`, 'utf16le'));
  const rows = [
    [['--pull-request'], { GITHUB_EVENT_PATH: '' }],
    [['--pull-request'], pullRequest(s, 'a'.repeat(40), 'b'.repeat(40))],
    [['--pre-push', 'origin'], {}, `refs/heads/${WHO} nonsense\n`],
    [['--commit-msg', `${WHO}.txt`], {}],
    [['--tree'], { PRIVATE_DATA_TERMS_FILE: win(WHO) }],
    [['--tree'], { PRIVATE_DATA_TERMS_FILE: wide }],
    [[], {}],
  ];
  for (const [args, extra, input] of rows) {
    const { code, output } = s.check(args, extra, input);
    assert.equal(code, 2, output);
    assert.ok(!output.includes(WHO), output);
  }
});

test('the terms list is read from the shared git folder, and CI masks each term', (t) => {
  const s = sandbox(t);
  s.save('a.md', `hello ${WHO}\n`);
  assert.equal(s.check(['--tree']).code, 0);
  writeFileSync(path.join(s.repo, '.git', 'private-data-terms.txt'), `${WHO}\n`);
  assertFound(s.check(['--tree']), 'owner term: tracked file, a.md, line 1');
  const ci = s.check(['--tree'], { GITHUB_ACTIONS: 'true' }).output;
  assert.ok(ci.includes(`::add-mask::${WHO}`));
  assert.equal(ci.split(WHO).length, 2, 'the mask command is the only place');
});

function installed(t) {
  const s = sandbox(t);
  const remote = path.join(s.folder, 'remote.git');
  s.git('init', '-q', '--bare', remote);
  s.git('remote', 'add', 'origin', remote);
  const install = (...args) => spawnSync(process.execPath, [INSTALLER, ...args], { cwd: s.repo, env: s.env, encoding: 'utf8' });
  return { ...s, install, output: (result) => ({ code: result.status === 0 ? 0 : 1, output: result.stdout + result.stderr }) };
}

test('installed hooks: a commit with a private value is refused, a clean one passes', (t) => {
  const s = installed(t);
  assert.equal(s.install().status, 0);
  s.write('a.md', `${win(WHO)}\n`);
  s.git('add', 'a.md');
  assertFound(s.output(s.tryGit('commit', '-m', 'add a')), 'profile path: staged change, a.md, line 1');
  s.write('a.md', 'clean\n');
  s.git('add', 'a.md');
  assertFound(s.output(s.tryGit('commit', '-m', `for ${MAIL}`)), 'e-mail address: commit message, line 1');
  assert.equal(s.tryGit('commit', '-m', 'add a').status, 0);
  s.git('config', 'user.email', MAIL);
  assertFound(s.output(s.tryGit('commit', '--allow-empty', '-m', 'x')), 'commit author');
});

test('installed hooks: a push checks each new commit, tag and branch name, and skips what the remote has', (t) => {
  const s = installed(t);
  s.save('old.md', `${win(WHO)}\n`);
  assert.equal(s.tryGit('push', '-q', 'origin', 'main').status, 0, 'no guard yet');
  assert.equal(s.install().status, 0);
  const quiet = ['-c', 'core.hooksPath=.git/none'];
  assert.equal(s.tryGit('push', '-q', 'origin', 'HEAD:refs/heads/clean').status, 0, 'old commits are not checked again');

  // A value that a later commit removes would still be published.
  s.write('new.md', `${MAIL}\n`);
  s.git('add', 'new.md');
  s.git(...quiet, 'commit', '-q', '-m', 'one');
  s.write('new.md', 'clean\n');
  s.git('add', 'new.md');
  s.git(...quiet, 'commit', '-q', '-m', 'two');
  assertFound(s.output(s.tryGit('push', 'origin', 'HEAD:refs/heads/work')), 'new.md, line 1');

  s.git('reset', '-q', '--hard', 'origin/main');
  s.git('tag', '-a', 'v1', '-m', `on ${IP}`);
  assertFound(s.output(s.tryGit('push', 'origin', 'v1')), 'private address: tag message');
  writeFileSync(path.join(s.repo, '.git', 'private-data-terms.txt'), `${WHO}\n`);
  // Git itself repeats the branch name, so only the lines of the check are read here.
  const refused = s.tryGit('push', 'origin', `HEAD:refs/heads/${WHO}`);
  assert.notEqual(refused.status, 0);
  assert.ok(refused.stderr.includes('- owner term: branch or tag name\n'), refused.stderr);
  assert.equal(s.tryGit('push', '-q', 'origin', '--delete', 'clean').status, 0, 'a deletion publishes nothing');
});

test('installed hooks: a second push to a branch, a merge from main and a new allowlist entry all work', (t) => {
  const s = installed(t);
  s.git('branch', 'work');
  s.save('old.md', `${MAIL}\n`, 'on main before the guard');
  s.git('push', '-q', 'origin', 'main');
  s.git('checkout', '-q', 'work');
  assert.equal(s.install().status, 0);
  s.save('b.md', 'one\n');
  s.git('push', '-q', '-u', 'origin', 'work');
  s.save('b.md', 'two\n');
  const second = s.tryGit('push', 'origin', 'work');
  assert.equal(second.status, 0, second.stderr);

  const merge = s.tryGit('merge', '--no-edit', 'origin/main');
  assert.equal(merge.status, 0, merge.stderr);
  assert.equal(s.git('rev-list', '--merges', '--count', 'HEAD'), '1');
  assert.equal(s.tryGit('push', 'origin', 'work').status, 0);

  s.git('checkout', '-q', '-b', 'side', 'HEAD~1');
  s.save('c.md', 'side\n');
  s.git('merge', '-q', '--no-commit', 'origin/main');
  s.write('own.md', `${MAIL}\n`);
  s.git('add', 'own.md');
  const own = s.output(s.tryGit('commit', '-m', 'merge'));
  assertFound(own, 'staged change, own.md, line 1');
  assert.ok(!own.output.includes('old.md'), own.output);

  s.write('scripts/private-data-allowlist.json', JSON.stringify([{ category: 'e-mail address', path: 'own.md', reason: 'made up for this test' }]));
  s.git('add', 'scripts/private-data-allowlist.json');
  assert.equal(s.tryGit('commit', '-m', 'merge').status, 0, 'the entry works on the branch that adds it');
  assert.equal(s.tryGit('push', 'origin', 'side').status, 0);
});

test('installer: works for worktrees, can be repeated and removed, and never replaces other hooks', (t) => {
  const s = installed(t);
  assert.equal(s.install().status, 0);
  const terms = path.join(s.repo, '.git', 'private-data-terms.txt');
  writeFileSync(terms, 'kept\n');
  const again = s.install();
  assert.equal(again.status, 0, 'a second run updates the copy');
  assert.match(again.stdout, /"matcher": "Bash\|[\s\S]*private-data-guard\/scripts\/private-data-agent-hook\.mjs/);
  assert.equal(readFileSync(terms, 'utf8'), 'kept\n');
  const tree = path.join(s.folder, 'tree');
  s.git('worktree', 'add', '-q', '-b', 'other', tree);
  assert.notEqual(spawnSync('git', ['commit', '--allow-empty', '-m', MAIL], { cwd: tree, env: s.env }).status, 0, 'the hook runs in a worktree');
  assert.equal(s.install('--remove').status, 0);
  assert.equal(s.tryGit('commit', '--allow-empty', '-m', MAIL).status, 0, 'off after --remove');

  mkdirSync(path.join(s.repo, '.git', 'hooks'), { recursive: true });
  writeFileSync(path.join(s.repo, '.git', 'hooks', 'pre-commit'), '#!/bin/sh\n');
  assert.equal(s.install().status, 1);
  assert.equal(s.tryGit('config', '--get', 'core.hooksPath').stdout, '');
  s.git('config', 'core.hooksPath', 'elsewhere');
  assert.equal(s.install().status, 1);
  assert.equal(s.git('config', '--get', 'core.hooksPath'), 'elsewhere');
});

test('the files of the guard pass their own check', () => {
  const files = ['scripts/check-private-data.mjs', 'scripts/private-data-allowlist.json', 'scripts/install-private-data-guard.mjs', 'scripts/tests/check-private-data.test.mjs', '.githooks/commit-msg', '.githooks/pre-push', '.github/workflows/private-data.yml', '.github/workflows/private-data-text.yml', 'scripts/private-data-agent-hook.mjs', 'scripts/tests/private-data-agent-hook.test.mjs', '.claude/settings.json', '.github/hooks/private-data.json'];
  for (const file of files) assert.deepEqual(scanText(readFileSync(path.join(ROOT, file), 'utf8')), [], file);
});
