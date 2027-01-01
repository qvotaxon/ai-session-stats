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
import { existsSync, readFileSync, realpathSync, statSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

import { loadTerms, scanText } from './check-private-data.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));

const SHELL_TOOLS = new Set(['bash', 'powershell', 'monitor']);
const HTTP_TOOLS = new Set(['curl', 'wget', 'irm', 'iwr', 'invoke-restmethod', 'invoke-webrequest']);
const SHELLS = new Set(['bash', 'sh', 'zsh', 'pwsh', 'powershell', 'cmd', 'eval', 'iex', 'invoke-expression', 'wsl']);
const READERS = new Set(['cat', 'type', 'gc', 'get-content', 'head', 'tail', 'sed', 'awk', 'jq', 'tr', 'envsubst', 'grep']);
const WRITERS = new Set(['tee', 'set-content', 'sc', 'add-content', 'out-file', 'cp', 'copy', 'copy-item', 'mv', 'move-item']);
const FOLDER_CHANGES = new Set(['cd', 'pushd', 'sl', 'set-location', 'push-location']);

// The gh groups that can publish, and the verbs that only read. A label of a finding uses these names only.
const PUBLISHING_GROUPS = new Set(['issue', 'pr', 'release', 'gist', 'api', 'repo', 'label', 'project', 'discussion', 'workflow', 'agent-task']);
const READ_VERBS = new Set(['list', 'ls', 'view', 'status', 'diff', 'checks', 'checkout', 'co', 'clone', 'download', 'watch', 'delete', 'ready', 'item-list', 'field-list']);

// The value after one of these is published as it stands, also when it looks like a path.
const TEXT_OPTIONS = new Set(['--body', '-b', '--title', '-t', '--notes', '-n', '--message', '-m', '--comment', '-c', '--description', '-d', '--desc', '--subject', '--name', '--label', '-l', '-Body', '-body']);
const FILE_OPTIONS = new Set(['--body-file', '--notes-file', '--input', '--file', '-F', '-InFile', '-infile']);
// For gh api and web requests. Only the second set reads a file after "@".
const PLAIN_FIELDS = new Set(['-f', '--raw-field', '--data-raw']);
const FILE_FIELDS = new Set(['-F', '--field', '-d', '--data', '--data-binary', '--data-urlencode', '--json']);

// What these print is a commit, a branch or a date. A path, as from --show-toplevel, is not harmless.
const HARMLESS = /^\s*(?:git (?:rev-parse|branch --show-current|describe)(?!.*--(?:show-(?:toplevel|cdup|superproject)|git|absolute))|date)\b[^|;&]*$/;

const REMEDY = 'Replace the value with a placeholder such as "example" and try again. Never quote the value. See "Private data guard" in CONTRIBUTING.md.';
const IN_COMMAND = 'text in the command';
const MIXED = ' If the value is in another part of the command and is not published, write the text to a file in one call and publish it in the next.';
const UNREADABLE = 'The file with the text to publish could not be read. Write it in one call, and publish it in the next with its full path, without a variable.';

const baseName = (word) => word.replace(/^.*[\\/]/, '').replace(/\.exe$/i, '').toLowerCase();
const isPath = (word) => !/\s/.test(word) && /^(?:[A-Za-z]:[\\/]|[\\/]|~[\\/]|\.{1,2}[\\/])/.test(word);

// Marks inside a word: a taken-out text \u0001<number>\u0002, a dollar sign that the shell does not expand, and the
// two redirections, which are words of their own.
const TAKEN = /\u0001(\d+)\u0002/g;
const DOLLAR = '\u0003';
const TO = '\u0004>';
const FROM = '\u0004<';
const plainText = (word) => word.replaceAll(DOLLAR, '$');

// The index of the bracket that closes the one at `start`, or the end of the text.
function closing(text, start) {
  let depth = 0;
  for (let i = start; i < text.length; i += 1) {
    if (text[i] === '(') depth += 1;
    else if (text[i] === ')') {
      depth -= 1;
      if (depth === 0) return i;
    } else if (text[i] === "'" || text[i] === '"') {
      const end = text.indexOf(text[i], i + 1);
      if (end === -1) return text.length;
      i = end;
    }
  }
  return text.length;
}

// Every "$(...)" in a word: [whole, inner].
function substitutions(word) {
  const found = [];
  for (let at = word.indexOf('$('); at !== -1; at = word.indexOf('$(', at)) {
    const end = closing(word, at + 1);
    found.push([word.slice(at, end + 1), word.slice(at + 2, end)]);
    at = end;
  }
  return found;
}

// Here-documents and here-strings follow no quoting rules, so their text is taken out first.
function takeOut(source, texts) {
  const hold = (lines) => `\u0001${texts.push(lines.join('\n')) - 1}\u0002`;
  const lines = source.replace(/\r\n/g, '\n').split('\n');
  const ends = new Map();
  lines.forEach((line, index) => {
    const mark = /^\s*(['"]@)/.exec(line)?.[1] ?? line.trim();
    if (!ends.has(mark)) ends.set(mark, []);
    ends.get(mark).push(index);
  });
  const next = (mark, after) => {
    const list = ends.get(mark) ?? [];
    while (list.length > 0 && list[0] <= after) list.shift();
    return list[0];
  };
  const kept = [];
  for (let i = 0; i < lines.length; i += 1) {
    let line = lines[i];
    const quote = /@(['"])$/.exec(line)?.[1];
    const until = quote && next(`${quote}@`, i);
    if (until !== undefined) {
      line = line.slice(0, -2) + hold(lines.slice(i + 1, until)) + lines[until].trimStart().slice(2);
      i = until;
    }
    line = line.replace(/<<-?[ \t]*(?:\\|(['"]?))([\w-]+)\1/g, (match, _, tag) => {
      const end = next(tag, i);
      if (end === undefined) return match;
      const text = hold(lines.slice(i + 1, end));
      i = end;
      return ` ${text} `;
    });
    kept.push(line);
  }
  return kept.join('\n');
}

// Splits a Bash or PowerShell command into simple commands, each a list of words. "$(...)" stays inside its word, and
// so does a PowerShell argument in brackets, written the same way. It does not try to be a full parser: an unclosed
// quote takes the rest of the command as one word.
export function parseCommand(source, { posix = true, texts = [] } = {}) {
  const escape = posix ? '\\' : '`';
  const command = takeOut(String(source), texts).replace(posix ? /\\\n/g : /`\n/g, ' ');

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
  // Adds "$(...)" or, in Bash, `...`, and returns the index of its last character, or -1.
  const substitution = (i) => {
    if (command[i] === '$' && command[i + 1] === '(') {
      const end = closing(command, i + 1);
      add(`$(${command.slice(i + 2, end)})`);
      return end;
    }
    if (!posix || command[i] !== '`') return -1;
    const end = command.indexOf('`', i + 1);
    if (end === -1) return -1;
    add(`$(${command.slice(i + 1, end)})`);
    return end;
  };
  for (let i = 0; i < command.length; i += 1) {
    const char = command[i];
    const jump = substitution(i);
    if (jump !== -1) i = jump;
    else if (char === '#' && word === null) {
      const end = command.indexOf('\n', i);
      i = end === -1 ? command.length : end - 1;
    } else if (char === "'") {
      const end = command.indexOf("'", i + 1);
      add(command.slice(i + 1, end === -1 ? undefined : end).replaceAll('$', DOLLAR));
      i = end === -1 ? command.length : end;
    } else if (char === '"') {
      add('');
      for (i += 1; i < command.length && command[i] !== '"'; i += 1) {
        const inner = substitution(i);
        if (inner !== -1) i = inner;
        else if (command[i] === escape && /["$`\\]/.test(command[i + 1] ?? '')) {
          i += 1;
          add(command[i] === '$' ? DOLLAR : command[i]);
        } else add(command[i]);
      }
    } else if (char === escape && i + 1 < command.length && (posix ? /[^\w.]/ : /./).test(command[i + 1])) {
      i += 1;
      add(command[i] === '$' ? DOLLAR : command[i]);
    } else if (char === '>' || char === '<' || (char === '&' && command[i + 1] === '>')) {
      if (/^\d$/.test(word ?? '')) word = null;
      endWord();
      while (/[<>&]/.test(command[i + 1] ?? '')) i += 1;
      // "2>&1" names no file.
      if (command[i] === '&') while (/[\d-]/.test(command[i + 1] ?? '')) i += 1;
      else commands.at(-1).push(char === '<' ? FROM : TO);
    } else if (char === '(' && commands.at(-1).length > 0 && (word === null || word === '@')) {
      const end = closing(command, i);
      word = null;
      add(`$(${command.slice(i + 1, end)})`);
      i = end;
    } else if (char === '(' && !posix && /::\w+$/.test(word ?? '')) {
      // A PowerShell method, such as [IO.File]::ReadAllText("notes.md").
      const end = closing(command, i);
      word = `$(${word}${command.slice(i, end + 1)})`;
      i = end;
    } else if (/[;&|\n()]/.test(char)) endCommand();
    else if (/\s/.test(char)) endWord();
    else add(char);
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

// A path as the tool on this computer sees it. Git Bash writes C:/ as /c/ and has the temporary folder at /tmp.
function localPath(name, folder) {
  let target = name.replace(/^~(?=[\\/]|$)/, os.homedir());
  if (process.platform === 'win32') target = target.replace(/^\/([a-z])(?=\/|$)/i, '$1:/').replace(/^\/tmp(?=\/|$)/, os.tmpdir());
  return path.resolve(folder, target);
}

// Finds out what a tool call publishes: `texts` holds [label, text] pairs, and `refuse` a reason that needs no scan.
class Reading {
  constructor(cwd, clone, posix = true) {
    this.cwd = cwd;
    this.clone = clone;
    this.posix = posix;
    this.texts = [];
    this.refuse = null;
    this.publishes = false;
  }

  inClone(folder = this.cwd) {
    // An unknown folder gets no benefit of the doubt.
    return this.clone.common === null || !existsSync(folder) || commonDir(folder) === this.clone.common;
  }

  isOurs(slug) {
    return this.clone.slug === null || slug.toLowerCase() === this.clone.slug;
  }

  text(label, value) {
    this.texts.push([label, plainText(value)]);
  }

  start(source) {
    const whole = { source, texts: [], commands: [], names: new Map(), counted: false };
    this.command(source, whole, 0);
  }

  // Fills in the variables that this same command sets, and those of the environment.
  expand(word, whole) {
    return word.replace(/\$(?:\{(?:env:)?(\w+)\}|(?:env:)?(\w+))/gi, (match, braced, bare) => {
      const name = braced ?? bare;
      return whole.names.get(name.toLowerCase()) ?? process.env[name] ?? match;
    });
  }

  remember(words, whole) {
    const set = (name, value) => whole.names.set(name.toLowerCase(), value);
    for (const word of words[0] === 'export' ? words.slice(1) : words) {
      const [, name, value] = /^(\w+)=([\s\S]*)$/.exec(word) ?? [];
      if (name === undefined) break;
      set(name, this.expand(value, whole));
    }
    const [, name] = /^\$(\w+)$/.exec(words[0]) ?? [];
    if (name === undefined || words[1] !== '=') return;
    const rest = words.slice(2).map((word) => this.expand(word, whole));
    // `$b = Get-Content notes.md` holds what the file holds.
    set(name, rest.length > 1 ? `$(${rest.join(' ')})` : (rest[0] ?? ''));
  }

  file(name, whole, original = name) {
    if (name === '-' || name === '/dev/stdin' || /\u0001/.test(name)) return this.elsewhere(whole);
    const [, folder, rest] = /^\$\(\s*Join-Path\s+["']?([^\s"'$()]+)["']?\s+["']?([^\s"'$()]+)["']?\s*\)$/i.exec(name) ?? [];
    if (folder !== undefined) return this.file(path.join(folder, rest), whole, original);
    const target = localPath(plainText(name), this.cwd);
    // Named twice: this same command also writes it, so what it holds now may be old.
    // A name that is not known, such as one from mktemp, needs a write that can be seen.
    const unknown = name.includes('$');
    const writtenHere = unknown ? this.writes(original, whole) : whole.source.split(original).length > 2;
    if (writtenHere) this.elsewhere(whole);
    if (unknown || !existsSync(target)) {
      if (!writtenHere) this.refuse ??= UNREADABLE;
    } else this.text('the text file', readFileSync(target, 'utf8'));
  }

  writes(name, whole) {
    return whole.commands.some(({ words }) => words.some((word, index) => word === name && (words[index - 1] === TO || (index > 0 && WRITERS.has(baseName(words[0]))))));
  }

  // The published text comes from somewhere else in the command, so all text in the command counts, and every file that
  // it reads.
  elsewhere(whole) {
    if (whole.counted) return;
    whole.counted = true;
    for (const text of whole.texts) this.text(IN_COMMAND, text);
    for (const { words, folder } of whole.commands) {
      const reads = READERS.has(baseName(words[0]));
      words.forEach((word, index) => {
        let value = word.replace(TAKEN, ' ');
        for (const [all] of substitutions(value)) value = value.replace(all, ' ');
        if (value !== FROM && value !== TO && !isPath(value.replace(/^\w+=/, ''))) this.text(IN_COMMAND, value);
        if (!(reads && index > 0) && words[index - 1] !== FROM) return;
        const target = localPath(plainText(this.expand(value, whole)), folder);
        if (words[index - 1] !== TO && existsSync(target) && statSync(target).isFile()) this.text('a file that the command reads', readFileSync(target, 'utf8'));
      });
    }
  }

  value(label, word, whole, { source = false } = {}) {
    let value = this.expand(word, whole);
    for (const match of value.matchAll(TAKEN)) this.text(label, whole.texts[Number(match[1])]);
    value = value.replace(TAKEN, ' ');
    for (const [all, inner] of substitutions(value)) {
      // "$(cat notes.md)" publishes the file, not its path.
      const read = /^\s*(?:cat|type|gc|Get-Content|<)\s+(?:-Raw\s+)?(?:-(?:Literal)?Path\s+)?["']?([^"'|;&]+?)["']?(?:\s+-Raw)?(?:\s+-Encoding\s+\w+)?\s*$/i.exec(inner) ?? /ReadAllText\(\s*["']?([^"',)]+)/i.exec(inner);
      if (read) {
        this.file(read[1], whole);
        value = value.replace(all, ' ');
      } else if (!source) value = value.replace(all, ' '); // an issue number from another call, for example
      else if (inner.trim() !== '' && inner.trim() !== 'cat' && !HARMLESS.test(inner)) this.elsewhere(whole);
    }
    if (source && /\$\w|\$\{/.test(value)) this.elsewhere(whole);
    this.text(label, value);
  }

  command(source, whole, depth) {
    const { commands } = parseCommand(source, { posix: this.posix, texts: whole.texts });
    const base = this.cwd;
    // First all of them, because a pipe or a variable can bring text from any of them.
    const list = commands.map((words) => ({ words, folder: this.cwd }));
    whole.commands.push(...list);
    for (const entry of list) {
      entry.folder = this.cwd;
      this.remember(entry.words, whole);
      const words = entry.words.map((word) => this.expand(word, whole));
      const program = baseName(words[0]);
      if (FOLDER_CHANGES.has(program)) {
        const to = words.slice(1).find((word) => !/^-\w+$/.test(word) && word !== '/d');
        if (to !== undefined && !to.includes('$')) this.cwd = localPath(plainText(to), this.cwd);
      }
      if (depth < 4) {
        for (const word of entry.words) {
          for (const [, inner] of substitutions(word)) this.command(inner, whole, depth + 1);
          if (!SHELLS.has(program)) continue;
          for (const match of word.matchAll(TAKEN)) this.command(whole.texts[Number(match[1])], whole, depth + 1);
          if (/\s/.test(word)) this.command(plainText(word), whole, depth + 1);
        }
      }
      const at = words.findIndex((word) => ['gh', 'git'].includes(baseName(word)) || HTTP_TOOLS.has(baseName(word)));
      if (at !== -1) {
        const args = words.slice(at + 1);
        const originals = entry.words.slice(at + 1);
        if (baseName(words[at]) === 'git') this.git(args, originals, whole);
        else if (baseName(words[at]) === 'gh') this.gh(args, originals, words.slice(0, at), whole);
        else this.http(args, originals, whole);
      }
      if (words.some((word) => baseName(word) === 'install-private-data-guard.mjs') && words.includes('--remove')) {
        this.refuse ??= 'Only the owner turns the private data guard off.';
      }
    }
    if (depth > 0) this.cwd = base;
  }

  git(args, originals, whole) {
    let folder = this.cwd;
    let at = 0;
    let hooksPath = false;
    while (at < args.length && args[at].startsWith('-')) {
      if (args[at] === '-C') folder = localPath(plainText(args[at + 1] ?? ''), folder);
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
    const skips = ['commit', 'push', 'merge', 'rebase', 'am', 'pull'].includes(verb) && options.some((word, index) => {
      if (/^(-m|-F|--message|--file)$/.test(options[index - 1] ?? '')) return false;
      if (/^--no-v(e(r(i(f(y)?)?)?)?)?$/.test(word)) return true;
      // -n is "no verify" for a commit only, also inside a group such as -anm. After m, F, C, c or t a value starts.
      return verb === 'commit' && /^-[a-zA-Z]+$/.test(word) && !/^-[Cct]$/.test(options[index - 1] ?? '') && /^-[^mFCctSu]*n/.test(word);
    });
    if (!(hooksPath || skips || ['commit', 'tag', 'merge', 'notes'].includes(verb)) || !this.inClone(folder)) return;
    if (hooksPath || skips) {
      this.refuse ??= 'Agents never skip or move the git hooks of the private data guard. Run the command without that option.';
      return;
    }
    const base = this.cwd;
    this.cwd = folder;
    this.options(rest, originals.slice(at + 1), whole, 'the commit message');
    this.cwd = base;
  }

  gh(args, originals, env, whole) {
    const named = env.filter((word) => word.startsWith('GH_REPO=')).map((word) => word.slice(8));
    const plain = [];
    for (let i = 0; i < args.length; i += 1) {
      if (args[i] === '-R' || args[i] === '--repo') named.push(args[(i += 1)] ?? '');
      else if (args[i] === '--hostname') i += 1;
      else if (/^(--repo=|-R.)/.test(args[i])) named.push(args[i].replace(/^(--repo=|-R=?)/, ''));
      else if (!args[i].startsWith('-')) plain.push(args[i]);
    }
    const [group, verb] = plain;
    if (!PUBLISHING_GROUPS.has(group) || (group !== 'api' && READ_VERBS.has(verb))) return;
    if (group === 'api') named.push(...args.flatMap((word) => /^\/?repos\/([\w.-]+\/[\w.-]+)/.exec(word)?.[1] ?? []));
    const slugs = named.map((name) => SLUG.exec(name)?.[1]).filter(Boolean);
    if (slugs.length > 0 ? !slugs.some((slug) => this.isOurs(slug)) : !this.inClone()) return;
    this.options(args, originals, whole, `the text of gh ${group}`, { fields: group === 'api', files: group === 'gist' ? args.slice(args.indexOf(verb) + 1) : [] });
  }

  http(args, originals, whole) {
    const address = args.find((word) => /\bapi\.github\.com\b/i.test(word));
    if (address === undefined) return;
    const slug = /api\.github\.com\/repos\/([\w.-]+\/[\w.-]+)/i.exec(address)?.[1];
    if (slug && !this.isOurs(slug)) return;
    this.options(args, originals, whole, 'the text of the web request', { fields: true });
  }

  options(args, originals, whole, label, { fields = false, files = [] } = {}) {
    this.publishes = true;
    args.forEach((arg, index) => {
      const before = args[index - 1] ?? '';
      if (arg === TO || arg === FROM || before === TO || before === FROM) return;
      // --name=value, or a short option with its value in the same word.
      let [, option, value] = /^(--[A-Za-z][\w-]*)=([\s\S]*)$/.exec(arg) ?? (fields ? /^(-[fFd])=?([\s\S]+)$/ : /^(-[bmtndcF])=?([\s\S]+)$/).exec(arg) ?? [];
      if (option !== undefined && !TEXT_OPTIONS.has(option) && !FILE_OPTIONS.has(option) && !PLAIN_FIELDS.has(option) && !FILE_FIELDS.has(option) && isPath(value)) return;
      if (option === undefined) {
        if (arg.startsWith('-') && arg !== '-' && !/\s/.test(arg)) return;
        option = before;
        value = arg;
      }
      if (fields && (PLAIN_FIELDS.has(option) || FILE_FIELDS.has(option))) {
        const name = FILE_FIELDS.has(option) ? /^(?:[\w[\].-]+=)?@([\s\S]+)$/.exec(value)?.[1] : undefined;
        if (name !== undefined) this.file(name, whole);
        else this.value(label, value, whole, { source: true });
      } else if (FILE_OPTIONS.has(option)) this.file(value, whole, originals[index].replace(/^(--[\w-]+=|-F(?=.))/, ''));
      else if (TEXT_OPTIONS.has(option)) this.value(label, value, whole, { source: true });
      else if (files.includes(value) && existsSync(localPath(value, this.cwd))) this.file(value, whole);
      else if (files.includes(value) && value === '-') this.elsewhere(whole);
      else if (!isPath(value)) this.value(label, value, whole);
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
  try {
    const call = JSON.parse(raw.replace(/^\uFEFF/, ''));
    const name = String(call.tool_name ?? call.toolName ?? '');
    let input = call.tool_input ?? call.toolArgs ?? {};
    if (typeof input === 'string') input = JSON.parse(input);
    const shell = SHELL_TOOLS.has(name.toLowerCase());
    if (shell && !/\b(gh|git|api\.github\.com|install-private-data-guard)\b/i.test(String(input?.command ?? ''))) return null;

    const cwd = typeof call.cwd === 'string' && call.cwd !== '' ? call.cwd : process.cwd();
    // On Windows Copilot runs PowerShell and calls it Bash here. Only its call has a time stamp.
    const posix = name.toLowerCase() !== 'powershell' && !(process.platform === 'win32' && call.timestamp !== undefined);
    const reading = new Reading(cwd, clone ?? guardedClone(), posix);
    if (shell) reading.start(String(input.command));
    else reading.tool(name, input ?? {});
    if (reading.refuse) return reading.refuse;
    if (!reading.publishes) return null;

    const terms = loadTerms(env, { cwd: reading.clone.common ?? cwd });
    const found = new Set(reading.texts.flatMap(([label, text]) => scanText(text, terms).map(({ category }) => `${category} in ${label}`)));
    return found.size === 0 ? null : `This would publish private data: ${[...found].join('; ')}. ${REMEDY}${[...found].some((text) => text.endsWith(IN_COMMAND)) ? MIXED : ''}`;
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
