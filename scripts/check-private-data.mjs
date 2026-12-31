// Looks for private environment details in text that is about to be published (issue 128, ADR-0034): local profile
// paths, synced-folder names, network shares, e-mail addresses, private addresses and hosts, tokens, and the owner's
// own list of terms.
//
// Two promises hold in every mode, and the tests check them:
// - a finding names its category and its location, never the value it matched;
// - an error never counts as clean: the exit code is 0 (clean, or only a warning about a line that was
//   removed again), 1 (findings) or 2 (the check could not run).
//
// The guard lowers the risk. It does not catch everything; see "Private data guard" in CONTRIBUTING.md.

import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, realpathSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
export const ALLOWLIST_PATH = path.join(HERE, 'private-data-allowlist.json');
const ALLOWLIST_IN_REPOSITORY = 'scripts/private-data-allowlist.json';
export const TERMS_FILE = 'private-data-terms.txt';

export const TERM_CATEGORY = 'owner term';

// Names that stand for "any user", "any organisation" or "any server" in documentation and tests.
const ANYONE = new Set(
  ('me you u user username users name yourname your_name your-name someone somebody anyone other x y test tester ' +
    'testuser dev developer public default runner runneradmin vsts contoso fabrikam acme org organisation organization ' +
    'tenant company server host hostname fileserver nas share localhost wsl$ wsl.localhost 127.0.0.1 jdoe elsewhere hosta hostb').split(' '),
);

// A name is a placeholder when it is in the list, says so itself, or holds a sign of a variable or a pattern.
const isPlaceholder = (name) => /^(example|sentinel|made-up|fake|dummy|your)|^\.|[%$!*?()[\]\u007b\u007d]/i.test(name) || ANYONE.has(name.toLowerCase().replace(/[.,;:)\]]+$/, ''));

const RESERVED_DOMAIN = /(^|\.)(example\.(com|org|net)|example|invalid|test|localhost)$/i;
const PUBLIC_ADDRESS = /^(.+@users\.noreply\.github\.com|noreply@(github|anthropic)\.com|(support|git)@github\.com)$/i;
// "name-@notes.txt" and "logo@2x.webp" are file names, not addresses.
const FILE_ENDING = /\.(jpe?g|gif|webp|avif|ico|bmp|pdf|woff2?|xml|toml|txt|md|json|jsonl|js|mjs|ts|tsx|cs|ps1|yml|yaml|png|svg|css|html|exe|dll|zip|log)$/i;
const isPublicAddress = (address) => {
  const domain = address.slice(address.lastIndexOf('@') + 1);
  return PUBLIC_ADDRESS.test(address) || RESERVED_DOMAIN.test(domain) || FILE_ENDING.test(domain);
};

const NAME = String.raw`([^\\/"'\x60<>|:\s,;]+)`;
const HOST_LABEL = '([a-z0-9][a-z0-9-]*)';

// Every rule describes a shape. A value that belongs to the owner never goes in this file: it goes in the terms list.
// `accept` gets the match and says whether it is a finding.
const RULES = [
  { category: 'profile path', pattern: new RegExp(String.raw`(?<![A-Za-z])[A-Za-z]:[\\/]+Users[\\/]+` + NAME, 'gi'), accept: (m) => !isPlaceholder(m[1]) },
  { category: 'profile path', pattern: new RegExp(String.raw`(?<![\w.])/(?:mnt/)?[a-z]/Users/` + NAME, 'gi'), accept: (m) => !isPlaceholder(m[1]) },
  { category: 'profile path', pattern: new RegExp(String.raw`(?<![\w.:~*}\])>-])/(?:home|Users)/` + NAME, 'g'), accept: (m) => !isPlaceholder(m[1]) },
  // The folder name Claude Code derives from a project path.
  { category: 'profile path', pattern: /(?<![A-Za-z])[A-Za-z]--Users-([A-Za-z0-9_]+)/g, accept: (m) => !isPlaceholder(m[1]) },
  { category: 'synced folder', pattern: /(?:OneDrive|SharePoint) - ([A-Z][\w&.]+)/g, accept: (m) => !isPlaceholder(m[1]) },
  { category: 'synced folder', pattern: /Dropbox \(([^)\s]+)/g, accept: (m) => !isPlaceholder(m[1]) },
  // As written, and as escaped in a string literal.
  { category: 'network share', pattern: /(?<![\\\w:.])\\\\([A-Za-z0-9][\w.$-]+)\\(?!\\)[\w$-]{2,}/g, accept: (m) => !isPlaceholder(m[1]) && !RESERVED_DOMAIN.test(m[1]) },
  { category: 'network share', pattern: /(?<![\\\w:.])\\\\\\\\([A-Za-z0-9][\w.$-]+)\\\\(?!\\)[\w$-]{2,}/g, accept: (m) => !isPlaceholder(m[1]) && !RESERVED_DOMAIN.test(m[1]) },
  { category: 'e-mail address', pattern: /(?<![A-Za-z0-9._%+[\]-])[A-Za-z0-9._%+[\]-]{0,63}[A-Za-z0-9_%+\]-]@(?:[A-Za-z0-9-]+\.)+[A-Za-z]{2,}(?![\w-])/g, accept: (m) => !isPublicAddress(m[0]) },
  {
    category: 'private address',
    pattern: /(?<![\d.])(?:10(?:\.\d{1,3}){3}|172\.(?:1[6-9]|2\d|3[01])(?:\.\d{1,3}){2}|192\.168(?:\.\d{1,3}){2})(?![\d.]*\d)(\/\d+)?/g,
    // The ranges themselves are public knowledge, and four numbers above 255 are a version.
    accept: (m) => !/\.0\.0(\/\d+)?$/.test(m[0]) && m[0].split('/')[0].split('.').every((part) => Number(part) <= 255),
  },
  { category: 'internal host', pattern: /:\/\/(?:[^\s/@"'`]+@)?((?:[a-z0-9-]+\.)+(?:local|internal|corp|lan|intranet|home\.arpa))(?![\w.-])/gi, accept: (m) => !isPlaceholder(m[1].split('.')[0]) },
  { category: 'tenant host', pattern: new RegExp(`(?<![\\w.-])${HOST_LABEL}\\.(?:sharepoint\\.com|onmicrosoft\\.com|atlassian\\.net|visualstudio\\.com)(?![\\w-])`, 'gi'), accept: (m) => !isPlaceholder(m[1]) && !/^(www|marketplace|code|docs|login)$/i.test(m[1]) },
  { category: 'tenant host', pattern: /dev\.azure\.com\/([A-Za-z0-9][\w-]*)/gi, accept: (m) => !isPlaceholder(m[1]) },
  { category: 'token', pattern: /(?<![A-Za-z0-9_])(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|glpat-[\w-]{20,}|npm_[A-Za-z0-9]{36}|sk-ant-[\w-]{20,}|sk-(?:proj-)?[A-Za-z0-9]{32,}|xox[abeoprs]-[\w-]{10,}|AKIA[0-9A-Z]{16}|AIza[\w-]{35}|eyJ[\w-]{10,}\.eyJ[\w-]{10,}\.[\w-]{10,})/g, accept: () => true },
  { category: 'token', pattern: /-----BEGIN (?:[A-Z]+ )*PRIVATE KEY-----/g, accept: () => true },
];

export const CATEGORIES = [...new Set(RULES.map((rule) => rule.category))];

const escapeForPattern = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

// One term per line; empty lines and lines that start with # are skipped. "Jane Doe" also finds "jane.doe", "jane-doe"
// and "JaneDoe". A term of one or two characters would match everywhere and is only counted.
export function parseTerms(text) {
  const lines = String(text ?? '').normalize('NFC').split(/\r?\n/).map((line) => line.trim()).filter((line) => line !== '' && !line.startsWith('#'));
  const values = lines.filter((line) => line.length >= 3);
  const patterns = values.map((value) => new RegExp(`(?<![\\p{L}\\p{N}])${value.split(/\s+/).map(escapeForPattern).join('[\\s._-]*')}(?![\\p{L}\\p{N}])`, 'giu'));
  return { values, patterns, tooShort: lines.length - values.length };
}

const NO_TERMS = parseTerms('');

// UTF-16 text read as UTF-8 has a NUL next to every plain letter, and starts with a damaged mark. A line that is mostly
// damaged is not text at all, such as a line of an image, and would only give chance hits.
function readable(raw) {
  const line = raw.replaceAll('\0', '').replace(/^\uFFFD\uFFFD/, '');
  const damaged = line.split('\uFFFD').length - 1;
  return damaged > line.length / 10 ? '' : line.normalize('NFC');
}

// Pure. Returns [{ category, line }] with a line number that starts at 1, and never the matched text.
export function scanText(text, terms = NO_TERMS) {
  const findings = [];
  String(text ?? '').split(/\r?\n/).forEach((raw, index) => {
    const line = readable(raw);
    const categories = new Set();
    for (const rule of RULES) {
      for (const match of line.matchAll(rule.pattern)) if (rule.accept(match)) categories.add(rule.category);
    }
    if (terms.patterns.some((pattern) => line.search(pattern) !== -1)) categories.add(TERM_CATEGORY);
    for (const category of categories) findings.push({ category, line: index + 1 });
  });
  return findings;
}

// The allowlist is public too, so it holds a category, an exact path and a reason, and is scanned itself.
export function parseAllowlist(text, terms = NO_TERMS) {
  let entries;
  try {
    entries = JSON.parse(text);
  } catch {
    throw new Error('the allowlist is not valid JSON'); // the parser's own message quotes the text
  }
  if (!Array.isArray(entries)) throw new Error('the allowlist is not a list');
  if (scanText(text, terms).length > 0) throw new Error('the allowlist itself holds a private value');
  for (const entry of entries) {
    if (entry.category === TERM_CATEGORY) throw new Error('an owner term cannot be allowlisted');
    if (!CATEGORIES.includes(entry.category)) throw new Error('an allowlist entry has an unknown category');
    if (typeof entry.path !== 'string' || entry.path === '' || /[*?\\]/.test(entry.path)) throw new Error('an allowlist entry needs one exact path with forward slashes');
    if (typeof entry.reason !== 'string' || entry.reason.trim() === '') throw new Error('an allowlist entry needs a reason');
  }
  return entries;
}

// Pure. Reads the output of `git diff` or `git log -p` and returns the added lines and the new paths. It follows the
// line counts of each hunk, so an added line that looks like a header stays content.
export function addedLines(diff) {
  const added = [];
  const files = new Set();
  let file = null;
  let next = 0;
  let oldLeft = 0;
  let newLeft = 0;
  for (const line of diff.split('\n')) {
    if (oldLeft > 0 || newLeft > 0) {
      if (line.startsWith('+')) {
        added.push({ file, line: next, text: line.slice(1).replace(/\r$/, '') });
        next += 1;
        newLeft -= 1;
      } else if (line.startsWith('-')) {
        oldLeft -= 1;
      } else if (!line.startsWith('\\')) {
        next += 1;
        oldLeft -= 1;
        newLeft -= 1;
      }
      continue;
    }
    const hunk = /^@@ -\d+(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/.exec(line);
    if (hunk) {
      oldLeft = Number(hunk[1] ?? 1);
      next = Number(hunk[2]);
      newLeft = Number(hunk[3] ?? 1);
      continue;
    }
    const target = /^(?:\+\+\+ "?b\/|rename to "?|copy to "?)(.*?)"?\t?\r?$/.exec(line);
    if (target) {
      file = target[1];
      files.add(file);
      continue;
    }
    // An empty or binary file has no +++ line.
    const header = /^diff --git .* "?b\/(.*?)"?\r?$/.exec(line);
    if (header) {
      file = header[1];
      files.add(file);
    }
  }
  return { added, files: [...files] };
}

// Collects findings and keeps every location free of private values.
export class Report {
  constructor({ terms = NO_TERMS, allowlist = [] } = {}) {
    this.terms = terms;
    this.allowlist = allowlist;
    this.findings = [];
    this.seen = new Set(); // what was found in a diff, only to compare two reports; never printed
  }

  text(location, text) {
    for (const { category, line } of scanText(text, this.terms)) this.findings.push({ category, location: `${location}, line ${line}` });
  }

  // For a name that is itself published, such as a branch: the location never repeats it.
  name(location, value) {
    for (const { category } of scanText(value, this.terms)) this.findings.push({ category, location });
  }

  keep(category, what, location) {
    const key = JSON.stringify([category, ...what]);
    this.seen.add(key);
    this.findings.push({ category, key, location });
  }

  diff(source, diff) {
    const { added, files } = addedLines(diff);
    const shown = new Map(files.map((file) => [file, scanText(file, this.terms).length > 0 ? '(path withheld)' : file]));
    for (const file of files) for (const { category } of scanText(file, this.terms)) this.keep(category, [file], `${source}, a file path`);
    for (const { file, line, text } of added) {
      for (const { category } of scanText(text, this.terms)) {
        if (this.allowlist.some((entry) => entry.category === category && entry.path === file)) continue;
        this.keep(category, [file, text], `${source}, ${shown.get(file) ?? '(unknown file)'}, line ${line}`);
      }
    }
  }
}

function git(args, { cwd } = {}) {
  try {
    return execFileSync('git', ['-c', 'core.quotepath=off', '-c', 'log.showSignature=false', ...args], {
      cwd,
      encoding: 'utf8',
      maxBuffer: 1024 * 1024 * 1024,
      stdio: ['ignore', 'pipe', 'ignore'],
    });
  } catch {
    // Git's own message can hold a path, so only the subcommand is named.
    throw new Error(`git ${args[0]} failed`);
  }
}

function has(object, options) {
  try {
    git(['cat-file', '-e', object], options);
    return true;
  } catch {
    return false;
  }
}

// The allowlist of the version that is checked, so that a new entry works on the branch that adds it. A branch that is
// older than the guard has none and gets the one next to this script.
function useAllowlistOf(report, version, options) {
  const object = `${version}:${ALLOWLIST_IN_REPOSITORY}`;
  report.allowlist = parseAllowlist(has(object, options) ? git(['show', object], options) : readFileSync(ALLOWLIST_PATH, 'utf8'), report.terms);
}

// --text also shows files that git calls binary, such as UTF-16 text.
const DIFF = ['--text', '--no-color', '--no-ext-diff', '--no-textconv', '--src-prefix=a/', '--dst-prefix=b/', '-U0', '-M'];
const COMMIT_ID = /^[0-9a-f]{40,64}$/;

// `names` is off in CI: a commit made on the web carries the public profile name, which is the owner's own choice, and
// nobody can change it there.
function commitTexts(report, commits, options, { names = true } = {}) {
  for (const id of commits) {
    const [author, authorMail, committer, committerMail, ...message] = git(['show', '-s', '--no-color', '--format=%an%n%ae%n%cn%n%ce%n%B', id], options).split('\n');
    const label = `commit ${id.slice(0, 10)}`;
    report.name(`${label}, author`, names ? `${author} <${authorMail}>` : authorMail);
    report.name(`${label}, committer`, names ? `${committer} <${committerMail}>` : committerMail);
    report.text(`${label}, message`, message.join('\n'));
  }
}

// Every commit by itself. For a merge this shows only what the merge itself changed.
function commitDiffs(report, commits, options) {
  for (const id of commits) report.diff(`commit ${id.slice(0, 10)}`, git(['show', '--format=', '--remerge-diff', ...DIFF, id], options));
}

const list = (output) => output.split('\n').filter((line) => line !== '');

export function scanCommitMessage(report, file, options) {
  // With `commit -v` the diff follows a scissors line; the staged lines are read from git below.
  const message = readFileSync(file, 'utf8').split(/^# -+ >8 -+$/m)[0];
  report.text('commit message', message);
  report.name('commit author', git(['var', 'GIT_AUTHOR_IDENT'], options));
  report.name('committer', git(['var', 'GIT_COMMITTER_IDENT'], options));
  useAllowlistOf(report, '', options);
  // In a merge the staged lines include everything the other branch brings. Only a line that is new to every parent is
  // written here.
  const mergeFile = path.resolve(options?.cwd ?? '.', git(['rev-parse', '--git-path', 'MERGE_HEAD'], options).trim());
  const others = existsSync(mergeFile) ? list(readFileSync(mergeFile, 'utf8').replace(/\r/g, '')) : [];
  const own = [[], ...others.map((id) => [id])].map((parent) => {
    const part = new Report({ terms: report.terms, allowlist: report.allowlist });
    part.diff('staged change', git(['diff', '--cached', ...DIFF, ...parent], options));
    return part.findings;
  });
  const same = (a) => (b) => a.category === b.category && a.location === b.location;
  report.findings.push(...own[0].filter((finding) => own.every((findings) => findings.some(same(finding)))));
}

// `updates` is what git gives a pre-push hook on standard input.
export function scanPush(report, remote, updates, options) {
  const remotes = list(git(['remote'], options));
  for (const line of list(updates.replace(/\r/g, ''))) {
    const [, localId, remoteRef, remoteId] = line.split(' ');
    if (!COMMIT_ID.test(localId ?? '') || remoteRef === undefined) throw new Error('the list of refs to push is unreadable');
    if (/^0+$/.test(localId)) continue; // a deletion publishes nothing
    report.name('branch or tag name', remoteRef);
    if (git(['cat-file', '-t', localId], options).trim() === 'tag') report.text('tag message', git(['cat-file', 'tag', localId], options));
    // Only what the remote does not have yet. An unknown remote (a bare address) gets no benefit of the doubt.
    const known = remotes.includes(remote) ? [`--remotes=${remote}`] : [];
    if (COMMIT_ID.test(remoteId ?? '') && !/^0+$/.test(remoteId) && has(remoteId, options)) known.push(remoteId);
    const commits = list(git(['rev-list', localId, ...(known.length > 0 ? ['--not', ...known] : [])], options));
    commitTexts(report, commits, options);
    // A line that a later commit removes is published all the same.
    useAllowlistOf(report, localId, options);
    commitDiffs(report, commits, options);
  }
}

function readEvent(env) {
  try {
    return JSON.parse(readFileSync(env.GITHUB_EVENT_PATH, 'utf8')) ?? {};
  } catch {
    throw new Error('the event could not be read'); // the parser's own message quotes the text
  }
}

// An issue, a comment or a review that was just published. The workflow starts this for text of the owner only.
export function scanPublishedText(report, env) {
  const event = readEvent(env);
  const number = Number((event.issue ?? event.pull_request)?.number);
  const item = event.comment ?? event.review ?? event.issue;
  if (!item || !Number.isInteger(number)) throw new Error('the event holds no issue, comment or review');
  const kind = event.comment ? 'comment' : event.review ? 'review' : 'issue';
  const label = kind === 'issue' ? `issue ${number}` : `${kind} ${Number(item.id)} on ${number}`;
  if (kind === 'issue') report.text(`${label}, title`, item.title);
  report.text(`${label}, body`, item.body);
}

// The text comes from the event file and never from env:, because the log of a job prints the environment of each step.
// Returns warnings: lines that a later commit of the same pull request removed again. They are published, but the
// branch cannot repair them, so they do not fail the check.
export function scanPullRequest(report, env, options) {
  const pull = readEvent(env).pull_request;
  const base = pull?.base?.sha ?? '';
  const head = pull?.head?.sha ?? '';
  if (!COMMIT_ID.test(base) || !COMMIT_ID.test(head)) throw new Error('the base or head commit of the pull request is missing');
  useAllowlistOf(report, head, options);
  report.text('pull request title', pull.title);
  report.name('branch name', pull.head.ref ?? '');
  const commits = list(git(['rev-list', `${base}..${head}`], options));
  // Dependabot quotes the public release notes of other projects, which nobody here can edit.
  if (pull.user?.login !== 'dependabot[bot]') {
    report.text('pull request body', pull.body);
    commitTexts(report, commits, options, { names: false });
  }
  report.diff('changed files', git(['diff', ...DIFF, `${base}...${head}`], options));
  const each = new Report({ terms: report.terms, allowlist: report.allowlist });
  commitDiffs(each, commits, options);
  return each.findings.filter(({ key }) => !report.seen.has(key));
}

export function scanTree(report, options) {
  const root = git(['rev-parse', '--show-toplevel'], options).trim();
  for (const file of git(['ls-files', '-z'], { cwd: root }).split('\0').filter(Boolean)) {
    const full = path.join(root, file);
    if (!existsSync(full)) continue;
    let bytes;
    try {
      bytes = readFileSync(full);
    } catch (error) {
      if (error.code === 'EISDIR') continue; // a submodule or a link to a folder
      throw new Error('a tracked file could not be read');
    }
    const lines = bytes.toString('utf8').split('\n');
    report.diff('tracked file', [`+++ b/${file}`, `@@ -0,0 +1,${lines.length} @@`, ...lines.map((line) => `+${line}`)].join('\n'));
  }
}

export function loadTerms(env, options) {
  const parts = [env.PRIVATE_DATA_TERMS ?? ''];
  let file = env.PRIVATE_DATA_TERMS_FILE;
  if (file) {
    if (!existsSync(file)) throw new Error('PRIVATE_DATA_TERMS_FILE names a file that does not exist');
  } else {
    file = path.join(path.resolve(options?.cwd ?? '.', git(['rev-parse', '--git-common-dir'], options).trim()), TERMS_FILE);
  }
  if (existsSync(file)) {
    const text = readFileSync(file, 'utf8');
    // Windows PowerShell 5.1 writes UTF-16 with ">". Read as UTF-8 no term would ever match.
    if (/[\0\uFFFD]/.test(text)) throw new Error('the list of owner terms is not UTF-8 text');
    parts.push(text);
  }
  return parseTerms(parts.join('\n'));
}

const USAGE = 'usage: check-private-data.mjs --tree | --pull-request | --published-text | --commit-msg <file> | --pre-push <remote>';

// Returns { code, lines }. `read` gives the standard input, only for --pre-push.
export function run(args, env, { cwd, read = () => readFileSync(0, 'utf8') } = {}) {
  const options = { cwd };
  const lines = [];
  let warnings = [];
  try {
    const terms = loadTerms(env, options);
    const report = new Report({ terms, allowlist: parseAllowlist(readFileSync(ALLOWLIST_PATH, 'utf8'), terms) });
    const [mode, value] = args;
    if (mode === '--tree') scanTree(report, options);
    else if (mode === '--pull-request') warnings = scanPullRequest(report, env, options);
    else if (mode === '--published-text') scanPublishedText(report, env);
    else if (mode === '--commit-msg' && value) scanCommitMessage(report, path.resolve(cwd ?? '.', value), options);
    else if (mode === '--pre-push' && value) scanPush(report, value, read(), options);
    else throw new Error(USAGE);

    if (terms.values.length === 0) lines.push('Note: there is no list of owner terms here, so only the general shapes were checked.');
    if (terms.tooShort > 0) lines.push(`Note: ${terms.tooShort} owner term(s) are shorter than 3 characters and were skipped.`);
    const describe = (findings) => [...new Set(findings.map(({ category, location }) => `${category}: ${location}`))];
    for (const text of describe(warnings)) lines.push(`${env.GITHUB_ACTIONS === 'true' ? '::warning::' : 'Warning: '}Removed again, but already published. Tell the owner. ${text}`);
    const unique = describe(report.findings).map((text) => `- ${text}`);
    if (unique.length === 0) return { code: 0, lines: [...lines, warnings.length > 0 ? 'No private data is left in the final version.' : 'No private data found.'], terms };
    return {
      code: 1,
      terms,
      lines: [
        ...lines,
        `Private data found in ${unique.length} place(s). The values are left out on purpose:`,
        ...unique,
        'Replace each value with a placeholder such as "example". See "Private data guard" in CONTRIBUTING.md.',
        ...(mode === '--published-text' ? ['An edit of a body keeps the old text in the edit history, where the owner can delete that revision. An old title stays visible in the timeline.'] : []),
      ],
    };
  } catch (error) {
    // A system error can hold a path; an Error made above cannot.
    return { code: 2, lines: [...lines, `The private data check could not run: ${error.code ?? error.message}.`] };
  }
}

function isMain() {
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  } catch {
    if (process.argv[1] !== undefined) process.exitCode = 2; // cannot tell, so never a silent pass
    return false;
  }
}

if (isMain()) {
  const { code, lines, terms } = run(process.argv.slice(2), process.env);
  if (process.env.GITHUB_ACTIONS === 'true') for (const value of terms?.values ?? []) console.log(`::add-mask::${value}`);
  (code === 0 ? console.log : console.error)(lines.join('\n'));
  process.exitCode = code;
}
