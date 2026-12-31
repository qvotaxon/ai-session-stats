// Pre-tool hook for Claude Code and Copilot (issue 128, ADR-0034). It reads the tool call from standard input and
// refuses one that would publish private data on GitHub, before the call runs: `gh` and `curl` writes, commit
// messages, and the tools of a GitHub MCP server. It also refuses a call that switches the git hooks of the guard off.
//
// It looks only at text that gets published. The path of a body file is an argument on this computer and is no
// finding; what the file holds is.
//
// Exit code 0 says nothing about the call and lets it go on. Exit code 2 refuses it. An error while a publishing call
// is checked refuses it too. The hook reads the command as text: it does not see what a script it starts will publish.

import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, realpathSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

import { loadTerms, scanText } from './check-private-data.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));

const SHELL_TOOLS = new Set(['bash', 'powershell', 'monitor']);
const HTTP_TOOLS = new Set(['curl', 'wget', 'irm', 'iwr', 'invoke-restmethod', 'invoke-webrequest']);
const SHELLS = new Set(['bash', 'sh', 'zsh', 'pwsh', 'powershell', 'cmd', 'eval', 'iex', 'invoke-expression', 'wsl']);

// gh groups that publish nothing, and verbs that only read.
const QUIET_GROUPS = new Set(['auth', 'secret', 'variable', 'config', 'search', 'alias', 'extension', 'cache', 'status', 'help', 'completion', 'browse', 'codespace', '--version']);
const READ_VERBS = new Set(['list', 'ls', 'view', 'status', 'diff', 'checks', 'checkout', 'co', 'clone', 'download', 'watch', 'rerun', 'cancel', 'delete', 'ready', 'item-list', 'field-list']);

// The value after one of these is published as it stands, also when it looks like a path.
const TEXT_OPTIONS = new Set(['--body', '-b', '--title', '-t', '--notes', '-n', '--message', '-m', '--comment', '-c', '--description', '-d', '--desc', '--subject', '--name', '--label', '-l', '--data', '--data-raw', '-body']);
const FILE_OPTIONS = new Set(['--body-file', '--notes-file', '--input', '--file', '-F', '-infile']);

const REMEDY = 'Replace the value with a placeholder such as "example" and try again. Never quote the value. See "Private data guard" in CONTRIBUTING.md.';

const baseName = (word) => word.replace(/^.*[\\/]/, '').replace(/\.exe$/i, '').toLowerCase();
const isPath = (word) => !/\s/.test(word) && /^(?:[A-Za-z]:[\\/]|[\\/]|~[\\/]|\.{1,2}[\\/])/.test(word);

// Splits a Bash or PowerShell command into simple commands, each a list of words. The text of here-documents and
// here-strings is taken out first, because it follows no quoting rules. It does not try to be a full parser: an
// unclosed quote takes the rest of the command as one word.
export function parseCommand(source) {
  const texts = [];
  const hold = (text) => `\u0001${texts.push(text) - 1}\u0002`;
  let command = String(source)
    .replace(/\r\n/g, '\n')
    .replace(/@(['"])\n([\s\S]*?)\n\1@/g, (_, quote, text) => hold(text))
    .replace(/<<-?[ \t]*(['"]?)([\w-]+)\1([^\n]*)\n([\s\S]*?)(?:\n)?^[ \t]*\2[ \t]*$/gm, (_, quote, tag, rest, text) => ` ${hold(text)}${rest}`);
  // A line that goes on after a backslash or a backtick.
  command = command.replace(/[\\`]\n/g, ' ');

  const commands = [[]];
  let word = null;
  const add = (text) => { word = (word ?? '') + text; };
  const endWord = () => {
    if (word !== null) commands.at(-1).push(word);
    word = null;
  };
  const endCommand = () => {
    endWord();
    if (commands.at(-1).length > 0) commands.push([]);
  };
  for (let i = 0; i < command.length; i += 1) {
    const char = command[i];
    if (char === "'") {
      const end = command.indexOf("'", i + 1);
      add(command.slice(i + 1, end === -1 ? undefined : end));
      i = end === -1 ? command.length : end;
    } else if (char === '"') {
      add('');
      let depth = 0;
      for (i += 1; i < command.length && (command[i] !== '"' || depth > 0); i += 1) {
        if ((command[i] === '\\' || command[i] === '`') && /["$`\\]/.test(command[i + 1] ?? '') && depth === 0) i += 1;
        else if (command[i] === '$' && command[i + 1] === '(') depth += 1;
        else if (command[i] === ')' && depth > 0) depth -= 1;
        add(command[i]);
      }
    } else if (char === '$' && command[i + 1] === '(') {
      add('$()');
      endCommand();
      i += 1;
    } else if (/[;&|\n()]/.test(char)) endCommand();
    else if (/\s/.test(char)) endWord();
    else if (char === '\\' && /[\s"'$;&|()]/.test(command[i + 1] ?? '')) {
      i += 1;
      add(command[i]);
    } else add(char);
  }
  endWord();
  return { commands: commands.filter((words) => words.length > 0), texts };
}

function gitOut(args, cwd) {
  try {
    return execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
  } catch {
    return '';
  }
}

const commonDir = (cwd) => {
  const found = cwd && existsSync(cwd) ? gitOut(['rev-parse', '--git-common-dir'], cwd) : '';
  return found === '' ? null : realpathSync.native(path.resolve(cwd, found));
};

const SLUG = /^(?:https?:\/\/)?(?:[\w.-]+\/)?([\w.-]+\/[\w.-]+?)(?:\.git)?$/;

// The clone this file guards: the one it was installed in, or the one it is a file of.
export function guardedClone(here = HERE) {
  const installed = path.resolve(here, '..');
  const common = path.basename(installed) === 'private-data-guard' ? realpathSync.native(path.dirname(installed)) : commonDir(here);
  const slug = common && /[:/]([\w.-]+\/[\w.-]+?)(?:\.git)?$/.exec(gitOut(['config', '--get', 'remote.origin.url'], common))?.[1].toLowerCase();
  return { common, slug: slug || null };
}

// Finds out what a tool call publishes. Returns { refuse } with a reason, or { texts } with [label, text] pairs.
class Reading {
  constructor(cwd, clone) {
    this.cwd = cwd;
    this.clone = clone;
    this.texts = [];
    this.refuse = null;
    this.publishes = false;
  }

  inClone(folder = this.cwd) {
    const target = path.resolve(this.cwd, folder);
    // An unknown folder gets no benefit of the doubt.
    return this.clone.common === null || !existsSync(target) || commonDir(target) === this.clone.common;
  }

  isOurs(slug) {
    return this.clone.slug === null || slug.toLowerCase() === this.clone.slug;
  }

  text(label, value) {
    this.texts.push([label, value]);
  }

  file(name, whole) {
    if (name === '-' || /[$\u0001]/.test(name)) return this.elsewhere(whole);
    const target = path.resolve(this.cwd, name.replace(/^\/([a-z])\//i, '$1:/').replace(/^~(?=[\\/])/, process.env.HOME ?? process.env.USERPROFILE ?? '~'));
    const file = existsSync(target) ? target : path.resolve(this.cwd, name);
    // Named twice: this same command also writes it, so what it holds now may be old.
    if (whole.source.split(name).length > 2) this.elsewhere(whole);
    else if (!existsSync(file)) this.refuse ??= 'The file with the text to publish could not be read. Write it in one call, and publish it in the next with its full path.';
    if (existsSync(file)) this.text('the text file', readFileSync(file, 'utf8'));
  }

  // The published text is made somewhere else in the command, so all text in the command counts.
  elsewhere(whole) {
    if (whole.counted) return;
    whole.counted = true;
    for (const text of whole.texts) this.text('text in the command', text);
    for (const words of whole.commands) {
      for (const word of words) if (!isPath(word.replace(/^[\w-]+=/, ''))) this.text('text in the command', word);
    }
  }

  value(label, value, whole) {
    const holder = /\u0001(\d+)\u0002/g;
    for (const match of value.matchAll(holder)) this.text(label, whole.texts[Number(match[1])]);
    // "$(cat notes.md)" publishes the file, not its path.
    const plain = value.replace(holder, '').replace(/\$\(\s*(?:cat|type|gc|Get-Content(?:\s+-Raw)?|<)\s+["']?([^"')\s]+)["']?(?:\s+-Raw)?\s*\)/gi, (_, name) => {
      this.file(name, whole);
      return '';
    });
    if (/\$[\w({]/.test(plain) && !/^\$\(cat\s*\)?$/.test(plain.trim())) this.elsewhere(whole);
    this.text(label, plain);
  }

  command(source, depth = 0) {
    const whole = { source, ...parseCommand(source), counted: false };
    for (const words of whole.commands) {
      if (depth < 3) {
        const shell = SHELLS.has(baseName(words[0]));
        for (const word of words) {
          if (shell && /\s/.test(word)) this.command(word, depth + 1);
          else for (const [, inner] of word.matchAll(/\$\(((?:[^()]|\([^()]*\))*)\)/g)) if (inner.trim() !== '') this.command(inner, depth + 1);
        }
      }
      const at = words.findIndex((word) => ['gh', 'git'].includes(baseName(word)) || HTTP_TOOLS.has(baseName(word)));
      if (at !== -1) {
        const program = baseName(words[at]);
        const args = words.slice(at + 1);
        const env = words.slice(0, at);
        if (program === 'git') this.git(args, whole);
        else if (program === 'gh') this.gh(args, env, whole);
        else if (args.some((word) => /\bapi\.github\.com\b/i.test(word))) this.http(args, whole);
      }
      if (words.some((word) => baseName(word) === 'install-private-data-guard.mjs') && words.includes('--remove')) {
        this.refuse ??= 'Only the owner turns the private data guard off.';
      }
    }
  }

  git(args, whole) {
    let folder = this.cwd;
    let at = 0;
    let hooksPath = false;
    while (at < args.length && args[at].startsWith('-')) {
      if (args[at] === '-C') folder = path.resolve(folder, (args[at + 1] ?? '').replace(/^\/([a-z])\//i, '$1:/'));
      if (args[at] === '-c' && /^core\.hookspath/i.test(args[at + 1] ?? '')) hooksPath = true;
      at += ['-C', '-c', '--git-dir', '--work-tree', '--namespace'].includes(args[at]) ? 2 : 1;
    }
    const verb = args[at];
    const rest = args.slice(at + 1);
    if (verb === 'config' && rest.some((word) => /^core\.hookspath/i.test(word)) && !rest.some((word) => /^(--get(-all)?|get|--list|-l)$/.test(word))) {
      // `git config core.hooksPath` with nothing after it only reads.
      hooksPath = rest.some((word) => /^(--unset(-all)?|unset|set)$/.test(word)) || !/^core\.hookspath$/i.test(rest.at(-1));
    }
    const options = rest.slice(0, rest.includes('--') ? rest.indexOf('--') : undefined);
    const skips = options.some((word, index) => {
      if (/^--no-v(e(r(i(f(y)?)?)?)?)?$/.test(word)) return true;
      // -n is "no verify" for a commit only, also inside a group such as -anm. After m, F, C, c or t a value starts.
      return verb === 'commit' && /^-[a-zA-Z]+$/.test(word) && !/^-[mFCct]$/.test(options[index - 1] ?? '') && /^-[^mFCctSu]*n/.test(word);
    });
    if (!(hooksPath || skips || ['commit', 'tag', 'merge', 'notes'].includes(verb)) || !this.inClone(folder)) return;
    if (hooksPath || skips) {
      this.publishes = true;
      this.refuse ??= 'Agents never skip or move the git hooks of the private data guard. Run the command without that option.';
      return;
    }
    const base = this.cwd;
    this.cwd = folder;
    this.options(rest, whole, 'the commit message');
    this.cwd = base;
  }

  gh(args, env, whole) {
    const [group, verb] = args.filter((word) => !word.startsWith('-') || word === '--version');
    if (group === undefined || QUIET_GROUPS.has(group) || (group !== 'api' && READ_VERBS.has(verb))) return;
    const named = [];
    args.forEach((word, index) => {
      if (word === '-R' || word === '--repo') named.push(args[index + 1] ?? '');
      else if (/^(--repo=|-R.)/.test(word)) named.push(word.replace(/^(--repo=|-R=?)/, ''));
    });
    for (const word of env) if (word.startsWith('GH_REPO=')) named.push(word.slice(8));
    if (group === 'api') named.push(...args.flatMap((word) => /^\/?repos\/([\w.-]+\/[\w.-]+)/.exec(word)?.[1] ?? []));
    const slugs = named.map((name) => SLUG.exec(name)?.[1]).filter(Boolean);
    if (slugs.length > 0 ? !slugs.some((slug) => this.isOurs(slug)) : !this.inClone()) return;
    this.options(args, whole, `the text of gh ${group}`, { fields: group === 'api', files: group === 'gist' ? args.slice(args.indexOf(verb) + 1) : [] });
  }

  http(args, whole) {
    const slug = /api\.github\.com\/repos\/([\w.-]+\/[\w.-]+)/i.exec(args.join(' '))?.[1];
    if (slug && !this.isOurs(slug)) return;
    this.options(args, whole, 'the text of the web request', { fields: true });
  }

  options(args, whole, label, { fields = false, files = [] } = {}) {
    this.publishes = true;
    args.forEach((word, index) => {
      const before = args[index - 1] ?? '';
      const [, option, attached] = /^(--?[A-Za-z][\w-]*)=([\s\S]*)$/.exec(word) ?? [];
      const name = option ?? before;
      const value = attached ?? word;
      const fromFile = fields ? /^(?:[\w[\].-]+=)?@([\s\S]+)$/.exec(value)?.[1] : undefined;
      if (fromFile !== undefined) this.file(fromFile, whole);
      else if (FILE_OPTIONS.has(fields && name === '-F' ? '' : name)) this.file(value, whole);
      else if (option === undefined && word.startsWith('-') && !/\s/.test(word)) {
        // An option by itself, or -m"text" in one word.
        if (/^-[bmtnd]./.test(word)) this.value(label, word.slice(2), whole);
      } else if (files.includes(word) && !TEXT_OPTIONS.has(before) && existsSync(path.resolve(this.cwd, word))) this.file(word, whole);
      else if (!isPath(value) || TEXT_OPTIONS.has(name)) this.value(label, value, whole);
    });
  }

  tool(name, input) {
    const repository = typeof input.owner === 'string' && typeof input.repo === 'string';
    if (repository ? !this.isOurs(`${input.owner}/${input.repo}`) : !/gist/i.test(name) || !this.inClone()) return;
    this.publishes = true;
    const walk = (value) => {
      if (typeof value === 'string') this.text('the input of the GitHub tool', value);
      else if (value !== null && typeof value === 'object') Object.values(value).forEach(walk);
    };
    walk(input);
  }
}

// Returns null to let the call go on, or the reason to refuse it. The reason never holds a value that was found.
export function review(raw, { env = process.env, clone } = {}) {
  let reading;
  try {
    const call = JSON.parse(raw.replace(/^\uFEFF/, ''));
    const name = String(call.tool_name ?? call.toolName ?? '');
    let input = call.tool_input ?? call.toolArgs ?? {};
    if (typeof input === 'string') input = JSON.parse(input);
    const shell = SHELL_TOOLS.has(name.toLowerCase());
    if (shell && !/\b(gh|git|api\.github\.com|install-private-data-guard)\b/i.test(String(input?.command ?? ''))) return null;

    const cwd = typeof call.cwd === 'string' && call.cwd !== '' ? call.cwd : process.cwd();
    reading = new Reading(cwd, clone ?? guardedClone());
    if (shell) reading.command(String(input.command));
    else reading.tool(name, input ?? {});
    if (reading.refuse) return reading.refuse;
    if (!reading.publishes) return null;

    const terms = loadTerms(env, { cwd: reading.clone.common ?? cwd });
    const found = new Set(reading.texts.flatMap(([label, text]) => scanText(text, terms).map(({ category }) => `${category} in ${label}`)));
    return found.size === 0 ? null : `This would publish private data: ${[...found].join('; ')}. ${REMEDY}`;
  } catch (error) {
    // The message of a JSON or system error can hold text of the call or a path.
    return `The private data check could not read this call (${error.code ?? error.name}), so it was refused.`;
  }
}

function isMain() {
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  } catch {
    if (process.argv[1] !== undefined) process.exitCode = 2;
    return false;
  }
}

// The settings files start the hook through this function, because each tool uses another shell to start it.
export function main() {
  const reason = review(readFileSync(0, 'utf8'));
  if (reason === null) return;
  // Claude Code reads the reason from standard error, Copilot from the JSON.
  console.log(JSON.stringify({ permissionDecision: 'deny', permissionDecisionReason: reason }));
  console.error(reason);
  process.exitCode = 2;
}

if (isMain()) main();
