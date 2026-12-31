// Every private value here is made up and put together at run time, so this file passes the guard itself.

import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { guardedClone, parseCommand, review } from '../private-data-agent-hook.mjs';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const WHO = 'quill' + 'feather';
const HOME = ['C:', 'Users', WHO].join('/');
const BACKSLASH = '\\'; // apart, because the guard reads two of them before a name as a network share
const BAD = `see ${HOME}/code`;

const folder = mkdtempSync(path.join(os.tmpdir(), 'agent-hook-'));
after(() => rmSync(folder, { recursive: true, force: true, maxRetries: 3 }));
const repo = path.join(folder, 'repo');
const SLASHED = repo.replaceAll('\\', '/');
const other = path.join(folder, 'other');
const gitEnv = { ...process.env, GIT_CONFIG_GLOBAL: path.join(folder, 'none'), GIT_CONFIG_NOSYSTEM: '1' };
for (const name of Object.keys(gitEnv)) if (/^GIT_(DIR|WORK_TREE|INDEX_FILE|COMMON_DIR|PREFIX)/.test(name)) delete gitEnv[name];
for (const [where, slug] of [[repo, 'owner/repo'], [other, 'owner/private']]) {
  mkdirSync(where);
  execFileSync('git', ['init', '-q'], { cwd: where, env: gitEnv });
  execFileSync('git', ['remote', 'add', 'origin', `https://github.com/${slug}.git`], { cwd: where, env: gitEnv });
}
writeFileSync(path.join(repo, 'bad.md'), `${BAD}\n`);
writeFileSync(path.join(repo, 'good.md'), 'all fine\n');
const clone = guardedClone(repo);
const env = { PRIVATE_DATA_TERMS: `${WHO}\nWidgets Inc` };

const ask = (command, { cwd = repo, tool = 'Bash' } = {}) => review(JSON.stringify({ tool_name: tool, tool_input: { command }, cwd }), { env, clone });

const REFUSED = [
  ['a body', `gh issue comment 1 --body "${BAD}"`],
  ['a body with =', `gh issue comment 1 --body='${BAD}'`],
  ['a body that is only a path', `gh issue comment 1 -b ${HOME}/x`],
  ['a title', 'gh pr create --draft --title "docs: for Widgets Inc" --body-file good.md'],
  ['a body file', 'gh pr edit 3 --body-file bad.md'],
  ['a body file with -F', 'gh issue create -t x -F bad.md'],
  ['a review', `gh pr review 3 --approve -b "${BAD}"`],
  ['a closing comment', `gh issue close 3 -c "${BAD}"`],
  ['a release', `gh release create v1 --notes "${BAD}"`],
  ['a gist file', 'gh gist create bad.md -d "screenshots"'],
  ['an api field', `gh api repos/owner/repo/issues/1/comments -f body="${BAD}"`],
  ['an api field from a file', 'gh api repos/owner/repo/issues/1/comments -F body=@bad.md'],
  ['an api input file', 'gh api -X PATCH repos/owner/repo/issues/1 --input bad.md'],
  ['curl', `curl -X POST https://api.github.com/repos/owner/repo/issues -d '{"title":"${BAD}"}'`],
  ['curl with a file', 'curl https://api.github.com/repos/owner/repo/issues -d @bad.md'],
  ['later in the command', `npm test && gh issue comment 1 --body "${BAD}"`],
  ['in a variable assignment', `N=$(gh issue create --title "${BAD}" --body x | tail -1); echo $N`],
  ['inside a quoted substitution', `echo "made $(gh issue create --title '${BAD}' --body x)"`],
  ['in another shell', `bash -c "gh issue comment 1 --body '${BAD}'"`],
  ['a full program path', `"/c/Program Files/GitHub CLI/gh.exe" issue comment 1 --body "${BAD}"`],
  ['a here-document in the body', `gh issue comment 1 --body "$(cat <<'EOF'\nIt's "fine"\n${BAD}\nEOF\n)"`],
  ['a here-document on standard input', `gh issue comment 1 --body-file - <<'EOF'\n${BAD}\nEOF`],
  ['a file written in the same command', `cat > new.md <<'EOF'\ndon't\n${BAD}\nEOF\ngh issue comment 1 --body-file new.md`],
  ['a variable', `B="${BAD}"; gh issue comment 1 --body "$B"`],
  ['a pipe', `echo "${BAD}" | gh issue comment 1 -F -`],
  ['a substituted file', 'gh issue comment 1 --body "$(cat bad.md)"'],
  ['a PowerShell here-string', `gh issue comment 1 --body @'\nIt's\n${BAD}\n'@`],
  ['a PowerShell variable', `$b = @"\n${BAD}\n"@\ngh issue comment 1 --body $b`],
  ['a PowerShell file read', 'gh issue comment 1 --body "$(Get-Content -Raw bad.md)"'],
  ['a commit message', `git commit -m "fix: x" -m "${BAD}"`],
  ['a commit message in one word', 'git commit -m"for Widgets Inc"'],
  ['a commit message file', 'git commit -F bad.md'],
  ['our repository named from elsewhere', `gh issue comment 1 -R owner/repo --body "${BAD}"`, { cwd: folder }],
  ['a missing file', 'gh issue comment 1 --body-file missing.md'],
  ['a file through a variable for its folder', `S="${SLASHED}"; gh pr edit 3 --body-file "$S/bad.md"`],
  ['a variable that holds a file', 'B=$(cat bad.md); gh issue comment 1 --body "$B"'],
  ['a file through a pipe', 'cat bad.md | gh issue comment 1 -F -'],
  ['a file on standard input', 'gh issue comment 1 -F - < bad.md'],
  ['a file through an unknown variable', 'gh issue comment 1 --body-file "$NO_SUCH_NAME/x.md"'],
  ['after a comment with an apostrophe', `# Post the reviewer's answer\ngh issue comment 1 --body "${BAD}"`],
  ['skipped hooks after a comment', "# it's urgent\ngit commit --no-verify -m x"],
  ['a file option in one word', 'gh issue comment 1 -Fbad.md'],
  ['a data option in one word', 'curl https://api.github.com/repos/owner/repo/issues -d@bad.md'],
  ['an address in a variable', `U=https://api.github.com/repos/owner/repo/issues; curl "$U" -d '{"title":"${BAD}"}'`],
  ['after going to the folder', `cd "${SLASHED}" && gh issue comment 1 --body "${BAD}"`, { cwd: folder }],
  ['--no-verify', 'git commit --no-verify -m x'],
  ['--no-verify, shortened', 'git push --no-verif'],
  ['-n in a commit', 'git commit -n -m x'],
  ['-n in a group', 'git commit -anm x'],
  ['another hooks path for one command', 'git -c core.hooksPath=/dev/null commit -m x'],
  ['another hooks path', 'git config core.hooksPath none'],
  ['no hooks path', 'git config --unset core.hooksPath'],
  ['the guard switched off', 'node scripts/install-private-data-guard.mjs --remove'],
];

// Refused in one shell only, because the other reads the same text in another way.
const REFUSED_BASH = [
  ['a file name from another command', 'F=$(ls -t *.md | head -1); wc -l "$F"; gh pr edit 3 --body-file "$F"'],
  ['a new file with the text', `F=$(mktemp); cat > "$F" <<'EOF'\n${BAD}\nEOF\ngh pr edit 3 --body-file "$F"`],
  ['the folder of the clone', `X="${HOME}/a b"; gh issue comment 1 --body "in $(git rev-parse --show-toplevel)"`],
  ['lines that go on', `gh issue comment 1 \\\n  --body "${BAD}"`],
  ['a script for another shell', `bash <<'EOF'\ngh issue comment 1 --body "${BAD}"\nEOF`],
  ['an escaped here-document', `gh issue comment 1 -F - <<${BACKSLASH}EOF\n${BAD}\nEOF`],
  ['backticks', 'gh issue comment 1 --body "`cat bad.md`"'],
  ['the program in a variable', `GH="/c/Program Files/GitHub CLI/gh.exe"; "$GH" issue comment 1 --body "${BAD}"`],
];
const REFUSED_POWERSHELL = [
  ['a joined path', `$f = Join-Path "${SLASHED}" "bad.md"; gh pr edit 3 --body-file $f`],
  ['a resolved path', '$f = (Resolve-Path bad.md).Path; git commit -F $f'],
  ['a file read by .NET', '$b = [IO.File]::ReadAllText("bad.md"); gh issue comment 1 --body $b'],
  ['lines that go on', `gh issue comment 1 \`\n  --body "${BAD}"`],
  ['a variable with a file', '$b = Get-Content -Raw bad.md; gh issue comment 1 --body $b'],
  ['a file in brackets', 'gh issue comment 1 --body (Get-Content -Raw bad.md)'],
  ['a sum in brackets', `gh issue comment 1 --body ("${BAD}" + "x")`],
  ['a web request', `Invoke-RestMethod -Method Post -Uri https://api.github.com/repos/owner/repo/issues -Body (@{title="${BAD}"} | ConvertTo-Json)`],
  ['the program in a variable', `$gh = "gh"; & $gh issue comment 1 --body "${BAD}"`],
  ['a folder that ends in a backslash', `cd "${repo}\\"; gh issue comment 1 --body "${BAD}"`],
];

const ALLOWED_BASH = [
  ['a new file with clean text', "F=$(mktemp); cat > \"$F\" <<'EOF'\nfine\nEOF\ngh pr edit 3 --body-file \"$F\""],
  ['a commit number', `SHA=$(git rev-parse HEAD); node -e "require('${HOME}/a.json')"; gh pr comment 3 --body "Reviewed $SHA"`],
];
const ALLOWED_POWERSHELL = [
  ['a new file with clean text', '$t = New-TemporaryFile; Set-Content $t "fine"; gh pr edit 3 --body-file $t'],
  ['a joined path', `$f = Join-Path "${SLASHED}" "good.md"; gh pr edit 3 --body-file $f`],
];

const ALLOWED = [
  ['a number from another call with a local path', `S="${SLASHED}"; N=$(gh issue create -t x --body-file "$S/good.md" | tail -1); L="${HOME}/a b"; gh issue comment $N --body fine`],
  ['output to a local file', `gh issue comment 1 --body fine >${HOME}/out.txt 2>&1`],
  ['a field that starts with @', 'gh api repos/owner/repo/issues/1/comments -f body="@copilot please review"'],
  ['a search for the option', 'git grep -e --no-verify'],
  ['the repository before the group', `gh -R owner/repo pr list --search "${WHO}"`],
  ['a word that is no gh group', 'grep -rn gh docs/widgets-inc'],
  ['a file through a variable for its folder', `S="${SLASHED}"; N=3; gh pr edit $N --body-file "$S/good.md"; echo "${HOME}/a b"`],
  ['an issue in another repository by folder', `cd "${other.replaceAll('\\', '/')}" && gh issue create --title "${BAD}" --body x`],
  ['a dollar sign in single quotes', `gh issue comment 1 --body 'costs $5 or $x'; echo "${HOME}/a b"`],
  ['a clean body', 'gh issue comment 1 --body "all fine"'],
  ['the path of a clean body file', `gh pr edit 3 --body-file ${path.join(repo, 'good.md').replaceAll('\\', '/')}`],
  ['local paths around it', `S="${HOME}/scratch"; cd ${HOME}/code && gh issue comment 1 --body "fine" > ${HOME}/out.txt`],
  ['a script with a local path before a clean file', `python - <<'E'\nopen("${HOME}/x y")\nE\ngh pr edit 3 --body-file good.md`],
  ['a clean file written in the same command', "cat > new.md <<'EOF'\nfine\nEOF\ngh issue comment 1 --body-file new.md"],
  ['reading', `gh issue list --search "${BAD}"`],
  ['reading through the api', 'gh api repos/owner/repo/issues/1 --jq .title'],
  ['a secret', `printf '${BAD}' | gh secret set NAME`],
  ['no publishing at all', `ls ${HOME}/code; echo "${BAD}"`],
  ['git reading', `git log --author="${WHO}"`],
  ['a clean commit in a named folder', `git -C ${repo.replaceAll('\\', '/')} commit -m "docs: x"`],
  ['a message that names the option', 'git commit -m "docs: explain --no-verify"'],
  ['-n as dry run', 'git push -n origin main'],
  ['-n in a log', 'git log -n 3'],
  ['reading the hooks path', 'git config --get core.hooksPath'],
  ['another repository by name', `gh issue create -R owner/private --title "${BAD}" --body x`],
  ['another repository through the api', `gh api repos/owner/private/issues -f title="${BAD}"`],
  ['another repository by folder', `gh issue create --title "${BAD}" --body x`, { cwd: other }],
  ['a commit in another repository', `git commit --no-verify -m "${BAD}"`, { cwd: other }],
];

for (const [tool, more, fine] of [['Bash', REFUSED_BASH, ALLOWED_BASH], ['PowerShell', REFUSED_POWERSHELL, ALLOWED_POWERSHELL]]) {
  test(`${tool}: a call that publishes private data or skips the guard is refused, without the value`, () => {
    for (const [label, command, options] of [...REFUSED, ...more]) {
      const reason = ask(command, { ...options, tool });
      assert.ok(reason, label);
      assert.ok(!reason.toLowerCase().includes(WHO) && !/widgets/i.test(reason), label);
    }
  });

  test(`${tool}: every other call goes on`, () => {
    for (const [label, command, options] of [...ALLOWED, ...fine]) assert.equal(ask(command, { ...options, tool }), null, label);
  });
}

test('GitHub tools of an MCP server: every text of the input counts, for this repository only', () => {
  const call = (name, input) => review(JSON.stringify({ tool_name: name, tool_input: input, cwd: repo }), { env, clone });
  const target = { owner: 'owner', repo: 'repo' };
  assert.match(call('mcp__x__add_issue_comment', { ...target, issue_number: 1, body: BAD }), /profile path in the input/);
  assert.match(call('mcp__x__push_files', { ...target, files: [{ path: 'a.md', content: BAD }] }), /profile path/);
  assert.match(call('mcp__x__create_gist', { content: BAD }), /profile path/);
  assert.equal(call('mcp__x__add_issue_comment', { ...target, body: 'fine' }), null);
  assert.equal(call('mcp__x__add_issue_comment', { owner: 'owner', repo: 'private', body: BAD }), null);
  assert.equal(call('mcp__x__add_comment', { document: 'a', body: BAD }), null);
});

test('both payload forms of Copilot are understood', () => {
  const command = `gh issue comment 1 --body "${BAD}"`;
  for (const toolArgs of [{ command }, JSON.stringify({ command })]) {
    assert.match(review(JSON.stringify({ toolName: 'powershell', toolArgs, cwd: repo }), { env, clone }), /profile path/);
  }
});

test('an unreadable call or terms list is refused, and its text is not repeated', () => {
  for (const raw of [`${WHO} {`, JSON.stringify({ toolName: 'bash', toolArgs: `${WHO} {` })]) {
    const reason = review(raw, { env, clone });
    assert.match(reason, /could not read/);
    assert.ok(!reason.includes(WHO));
  }
  const missing = { PRIVATE_DATA_TERMS_FILE: path.join(folder, 'no-such-file') };
  const call = JSON.stringify({ tool_name: 'Bash', tool_input: { command: 'gh issue comment 1 --body x' }, cwd: repo });
  assert.match(review(call, { env: missing, clone }), /could not read/);
});

test('the parser keeps quoted text whole and splits commands', () => {
  assert.deepEqual(parseCommand(`a "b c" 'd "e' && f; g | h`).commands, [['a', 'b c', 'd "e'], ['f'], ['g'], ['h']]);
  assert.deepEqual(parseCommand('a "unclosed b').commands, [['a', 'unclosed b']]);
});

test('a very long command stays fast', () => {
  const start = performance.now();
  for (const part of ['a ', '"', '$(', "'", '@\'\n', '<<E\n', '\\', '=']) ask(`gh issue comment 1 --body "${part.repeat(20_000)}"`);
  assert.ok(performance.now() - start < 8000);
});

test('the installed copy finds its clone and list of terms, and answers both tools', () => {
  const target = path.join(repo, '.git', 'private-data-guard', 'scripts');
  mkdirSync(target, { recursive: true });
  for (const file of ['private-data-agent-hook.mjs', 'check-private-data.mjs', 'private-data-allowlist.json']) copyFileSync(path.join(ROOT, 'scripts', file), path.join(target, file));
  writeFileSync(path.join(repo, '.git', 'private-data-terms.txt'), 'Widgets Inc\n');
  const start = (command, cwd) =>
    spawnSync(process.execPath, [path.join(target, 'private-data-agent-hook.mjs')], {
      cwd: folder,
      env: { ...gitEnv, PRIVATE_DATA_TERMS: '', PRIVATE_DATA_TERMS_FILE: '' },
      input: JSON.stringify({ tool_name: 'Bash', tool_input: { command }, cwd }),
      encoding: 'utf8',
    });
  const refused = start('gh issue comment 1 --body "for Widgets Inc"', repo);
  assert.equal(refused.status, 2);
  assert.match(refused.stderr, /owner term in the text of gh issue/);
  assert.equal(JSON.parse(refused.stdout).permissionDecision, 'deny');
  for (const [command, cwd] of [['gh issue comment 1 --body fine', repo], ['gh issue comment 1 --body "for Widgets Inc"', other]]) {
    const allowed = start(command, cwd);
    assert.deepEqual([allowed.status, allowed.stdout, allowed.stderr], [0, '', '']);
  }
});

// On Windows the plain name can be the bash of WSL, which is another system. The tools use the one of Git.
const BASH = process.platform === 'win32' ? path.resolve(execFileSync('git', ['--exec-path'], { encoding: 'utf8' }).trim(), '../../../bin/bash.exe') : 'bash';

// Runs the command of a settings file as the tool does: through a shell, with the call on standard input.
function startLine(line, { cwd, command, shell, dir }) {
  const args = shell === 'pwsh' ? ['-NoProfile', '-Command', line] : ['-c', line];
  const input = JSON.stringify({ tool_name: 'Bash', tool_input: { command }, cwd: ROOT });
  const more = dir ? { CLAUDE_PROJECT_DIR: dir } : {};
  const childEnv = { ...gitEnv, PRIVATE_DATA_TERMS: '', PRIVATE_DATA_TERMS_FILE: '', ...more };
  if (!dir) delete childEnv.CLAUDE_PROJECT_DIR;
  return spawnSync(shell, args, { cwd, env: childEnv, input, encoding: 'utf8' });
}

const CLAUDE = JSON.parse(readFileSync(path.join(ROOT, '.claude', 'settings.json'), 'utf8')).hooks.PreToolUse;
const COPILOT = JSON.parse(readFileSync(path.join(ROOT, '.github', 'hooks', 'private-data.json'), 'utf8')).hooks.preToolUse;

test('the start lines in the settings refuse, allow, and let calls go on in a branch without the script', (t) => {
  const shells = [BASH, 'pwsh'].filter((shell) => spawnSync(shell, ['-c', 'exit 0']).status === 0);
  if (shells.length === 0) return t.skip('no shell to run the lines in');
  const bad = `gh issue comment 1 --body "${BAD}"`;
  const good = 'gh issue comment 1 --body fine';
  for (const shell of shells) {
    const rows = [
      [{ cwd: ROOT }, bad, 2],
      [{ cwd: ROOT }, good, 0],
      [{ cwd: folder, dir: ROOT }, bad, 2],
      [{ cwd: folder, dir: folder }, bad, 0],
    ];
    for (const [place, command, status] of rows) {
      const result = startLine(CLAUDE[0].hooks[0].command, { ...place, command, shell });
      // PowerShell turns every failure into 1, which Copilot refuses as well.
      assert.equal(result.status, status === 2 && shell === 'pwsh' ? 1 : status, `${shell}: ${result.stderr}`);
      assert.ok(!result.stderr.includes(WHO));
    }
  }
  if (shells.includes(BASH)) {
    assert.equal(startLine(COPILOT[0].bash, { cwd: ROOT, command: bad, shell: BASH }).status, 2);
    assert.equal(startLine(COPILOT[0].bash, { cwd: ROOT, command: good, shell: BASH }).status, 0);
  }
});

test('the settings look at shells and GitHub tools only', () => {
  const matcher = new RegExp(`^(?:${CLAUDE[0].matcher})$`);
  for (const name of ['Bash', 'PowerShell', 'Monitor', 'mcp__a-1__add_issue_comment', 'mcp__a__create_pull_request', 'mcp__a__push_files']) assert.match(name, matcher);
  for (const name of ['Read', 'Edit', 'mcp__a__screenshot']) assert.doesNotMatch(name, matcher);
});
