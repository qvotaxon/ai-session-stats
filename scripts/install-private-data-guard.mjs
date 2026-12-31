// Installs the private data guard for this clone and all its worktrees (issue 128, ADR-0034). The owner runs it, once
// and again after the guard has changed:
//
//   node scripts/install-private-data-guard.mjs
//   node scripts/install-private-data-guard.mjs --remove
//
// It copies the scanner and the git hooks to a folder inside git's own shared folder, so the hooks also work in
// worktrees whose branch is older than the guard, and points core.hooksPath of this repository at the copy. It makes
// an empty list for the owner's terms next to it. It writes nothing else: no user or system configuration. For the
// hook of the AI tools in worktrees with an older branch it prints an entry that the owner can add there.

import { execFileSync } from 'node:child_process';
import { chmodSync, copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

import { TERMS_FILE } from './check-private-data.mjs';

const SOURCE = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const FILES = ['scripts/check-private-data.mjs', 'scripts/private-data-agent-hook.mjs', 'scripts/private-data-allowlist.json', '.githooks/commit-msg', '.githooks/pre-push'];

const TERMS_TEMPLATE = `# Your own terms for the private data guard, one per line: names, user and machine names, employer, clients.
# This file is inside git's own folder, so git never commits or pushes it.
# Upper and lower case do not matter, and "Jane Example" also finds "jane.example" and "JaneExample".
`;

const git = (...args) => execFileSync('git', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();

function hooksPath() {
  try {
    return git('config', '--get', 'core.hooksPath');
  } catch {
    return ''; // not set
  }
}

// Without shell variables, so that every shell reads it the same way.
function userEntry(target) {
  const project = JSON.parse(readFileSync(path.join(SOURCE, '.claude', 'settings.json'), 'utf8')).hooks.PreToolUse[0];
  const script = path.join(target, 'scripts', 'private-data-agent-hook.mjs').replaceAll('\\', '/');
  return { matcher: project.matcher, hooks: [{ type: 'command', command: `node "${script}"`, timeout: 30 }] };
}

function main(args) {
  const common = path.resolve(git('rev-parse', '--git-common-dir'));
  const target = path.join(common, 'private-data-guard');
  const hooks = path.join(target, '.githooks').replaceAll('\\', '/');
  const current = hooksPath();

  if (args[0] === '--remove') {
    if (current !== hooks) throw new Error('The guard is not installed here; nothing was changed.');
    git('config', '--local', '--unset', 'core.hooksPath');
    console.log('The git hooks of the guard are off. The copy and your list of terms were kept.');
    return;
  }
  if (args.length > 0) throw new Error('usage: install-private-data-guard.mjs [--remove]');
  if (current !== '' && current !== hooks) throw new Error('core.hooksPath already points somewhere else. Nothing was changed; decide first which hooks you want.');
  const own = path.join(common, 'hooks');
  const active = existsSync(own) ? readdirSync(own).filter((name) => !name.endsWith('.sample')) : [];
  if (current === '' && active.length > 0) throw new Error(`This clone has its own git hooks (${active.join(', ')}), which the guard would switch off. Nothing was changed.`);

  for (const file of FILES) {
    const to = path.join(target, file);
    mkdirSync(path.dirname(to), { recursive: true });
    copyFileSync(path.join(SOURCE, file), to);
    if (file.startsWith('.githooks/')) chmodSync(to, 0o755);
  }
  const terms = path.join(common, TERMS_FILE);
  if (!existsSync(terms)) writeFileSync(terms, TERMS_TEMPLATE, { mode: 0o600 });
  git('config', '--local', 'core.hooksPath', hooks);

  console.log(`The guard now checks every commit and push of this clone and its worktrees.

Next, put your own terms in this file, one per line:
  ${terms}

Run this script again after a change of the guard. Turn the guard off with --remove.

Optional: the hook for Claude Code and Copilot works in every branch that has .claude/settings.json. To have it in
older branches as well, add this entry to the list hooks.PreToolUse in the settings.json of your own .claude folder:

${JSON.stringify(userEntry(target), null, 2)}`);
}

try {
  main(process.argv.slice(2));
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
