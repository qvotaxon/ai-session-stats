// Checks the changelog text in a pull request body: the commit override block that release-please reads
// instead of the title. The rules are under "Changelog text" in AGENTS.md.
//
// A problem fails the check when the pull request is not a draft, or its body starts with a closing keyword;
// otherwise it is a notice. A merged pull request without a text gets a notice: its title is used then.
//
// The title and body are untrusted input. They reach this script through the event file only, and it never
// prints any part of them: every message below is a fixed string.

import { realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

import { readPullRequest } from './pull-request-event.mjs';

const BEGIN = 'BEGIN_COMMIT_OVERRIDE';
const END = 'END_COMMIT_OVERRIDE';
const NESTED = ['BEGIN_NESTED_COMMIT', 'END_NESTED_COMMIT'];
const CHANGELOG_TYPES = ['feat', 'fix', 'perf'];

// The pattern of the pr-title workflow; keep the two the same.
const TITLE =
  /^(feat|fix|perf|deps|revert|docs|style|chore|refactor|test|build|ci)(?:\([a-z0-9._/-]+\))?(!?): [^ \t\n\v\f\r].*$/s;

const HIDDEN = /^chore: changelog text is in #([1-9]\d*) \(#([1-9]\d*)\)$/;
const CLOSING = /^(?:close[sd]?|fix(?:es|ed)?|resolve[sd]?):?\s+(?:[\w.-]+\/[\w.-]+)?#\d+/i;
const READ_TIMEOUT_MS = 10_000;

const SEE = ' See "Changelog text" in AGENTS.md.';
const PROBLEMS = {
  input: 'The check did not receive the title, number, draft flag or merged flag of the pull request.',
  'hidden-form':
    'The hidden line must have exactly the form "chore: changelog text is in #<first> (#<this pull request>)" and be the only entry.',
  'hidden-breaking': 'A pull request with "!" in its title needs its own changelog text, not the hidden line.',
  'hidden-self': 'The hidden line must name another pull request, not this one.',
  'hidden-not-merged':
    'The hidden line must name a pull request of this repository that is merged into main. If that happens later, run the newest run of this check again.',
  'hidden-unreadable':
    'GitHub could not be read, so the hidden line could not be checked. Run the newest run of this check again.',
  banned:
    'This type of pull request gets no changelog text, but its body contains a changelog marker word. Remove it, also from quoted text, comments and code blocks.',
  missing: 'This feat, fix or perf pull request has no changelog text. Add it under "## Changelog text" in the body.',
  markers:
    'The begin and end markers must each appear exactly once in the whole body, also counting comments and code blocks, with the begin marker first.',
  empty: 'There is no text between the markers, so the changelog would show the title.',
  layout: 'Between the markers only entries of one line are allowed, with exactly one empty line between two entries.',
  scope: 'An entry has no scope: write "fix: ...", not "fix(area): ...".',
  form: 'An entry must have the form "<type>: <Text> (#<this pull request>)", without spaces in front.',
  number: 'An entry must end in the number of this pull request.',
  'first-type': 'The first entry must have the same type as the title.',
  'first-breaking': 'The first entry must have a "!" exactly when the title has one.',
  'later-breaking': 'Only the first entry may have a "!".',
  'later-type': 'A later entry must be fix or perf, or feat under a feat title.',
  placeholder: 'An entry contains "<", ">", TODO or TBD.',
  nested: 'An entry contains a nested commit marker.',
  capital:
    'The text of an entry must start with a capital letter, A to Z. If it starts with a code name, a digit or a product name in lower case, put a verb first, for example "Update the npm packages".',
};

const green = (code, message) => ({ level: 'ok', code, message });
const problem = (code, level = 'error', message = PROBLEMS[code]) => ({ level, code, message: `${message}${SEE}` });

const NO_TEXT_YET =
  'No changelog text yet. Write it after the review has passed, in the edit that changes Refs to Fixes.';
const MERGED_WITHOUT_TEXT = 'This merged pull request has no changelog text, so the changelog shows its title.';

const count = (text, part) => text.split(part).length - 1;

// The same cut as release-please: between the first markers, trimmed.
const blockOf = (body) => body.split(BEGIN)[1].split(END)[0].trim();

// The rules for the entries, in the order in which problems are reported. Each looks at every entry before
// the next one starts.
function entryProblem(lines, { type, breaking, number }) {
  if (lines.some((line) => /^\s*[a-z]+\([^)]*\)!?:/.test(line))) return 'scope';

  const parsed = lines.map((line) => /^([a-z]+)(!?): (.*)$/.exec(line));
  const suffix = ` (#${number})`;
  if (parsed.some((entry) => !entry || entry[3].trim() === '' || /^\(#\d+\)$/.test(entry[3]))) return 'form';
  if (lines.some((line) => !line.endsWith(suffix))) return 'number';

  const entries = parsed.map(([, entryType, bang, rest]) => ({
    type: entryType,
    breaking: bang === '!',
    text: rest.slice(0, -suffix.length),
  }));
  const [first, ...later] = entries;
  if (first.type !== type) return 'first-type';
  if (first.breaking !== breaking) return 'first-breaking';
  if (later.some((entry) => entry.breaking)) return 'later-breaking';
  const laterTypes = type === 'feat' ? ['feat', 'fix', 'perf'] : ['fix', 'perf'];
  if (later.some((entry) => !laterTypes.includes(entry.type))) return 'later-type';
  if (entries.some((entry) => /[<>]|TODO|TBD/.test(entry.text))) return 'placeholder';
  if (entries.some((entry) => NESTED.some((marker) => entry.text.includes(marker)))) return 'nested';
  if (entries.some((entry) => !/^[A-Z]/.test(entry.text))) return 'capital';
  return null;
}

// Is `first` a pull request of this repository that is merged into main? Returns the code of the problem, or
// null. Only a 404 means "no such pull request"; anything else that goes wrong is "unreadable".
async function mergedIntoMain(first, { repository, token, fetch = globalThis.fetch }) {
  if (!repository) return 'hidden-unreadable';
  try {
    const response = await fetch(`https://api.github.com/repos/${repository}/pulls/${first}`, {
      headers: {
        Accept: 'application/vnd.github+json',
        'User-Agent': 'check-pr-changelog',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      signal: AbortSignal.timeout(READ_TIMEOUT_MS),
    });
    if (response.status === 404) return 'hidden-not-merged';
    if (!response.ok) return 'hidden-unreadable';
    const pull = await response.json();
    if (typeof pull?.merged !== 'boolean') return 'hidden-unreadable';
    return pull.merged && pull.base?.ref === 'main' ? null : 'hidden-not-merged';
  } catch {
    return 'hidden-unreadable';
  }
}

async function hiddenProblem(entries, { breaking, number }, github) {
  const match = entries.length === 1 ? HIDDEN.exec(entries[0]) : null;
  if (!match || Number(match[2]) !== number) return 'hidden-form';
  if (breaking) return 'hidden-breaking';
  if (Number(match[1]) === number) return 'hidden-self';
  return mergedIntoMain(Number(match[1]), github);
}

// The first problem with a changelog text, or what makes it fine.
async function findProblem({ title, number, body }, github) {
  const heading = TITLE.exec(title);
  if (!heading) return green('title', 'pr-title reports this title');
  const [, type, bang] = heading;

  const text = body ?? '';
  const begins = count(text, BEGIN);
  const ends = count(text, END);
  if (!CHANGELOG_TYPES.includes(type)) {
    return begins + ends > 0 ? problem('banned') : green('none-needed', 'ok: this type needs no changelog text');
  }
  if (begins + ends === 0) return problem('missing');
  if (begins !== 1 || ends !== 1 || text.indexOf(END) < text.indexOf(BEGIN)) return problem('markers');

  const block = blockOf(text);
  if (block === '') return problem('empty');
  const lines = block.split(/\r?\n/);
  const entries = lines.filter((_, index) => index % 2 === 0);
  const layoutOk =
    lines.length % 2 === 1 &&
    lines.every((line, index) =>
      index % 2 === 1 ? line === '' : line.trim() !== '' && !/[\r\u2028\u2029]/.test(line),
    );
  if (!layoutOk) return problem('layout');

  const breaking = bang === '!';
  // An entry of type chore can only be meant as the hidden line, which has rules of its own.
  if (entries.some((entry) => /^\s*chore\b/.test(entry))) {
    const code = await hiddenProblem(entries, { breaking, number }, github);
    return code ? problem(code) : green('hidden', 'ok: the hidden line names a merged pull request');
  }
  const code = entryProblem(entries, { type, breaking, number });
  return code ? problem(code) : green('valid', 'ok: the changelog text is valid');
}

// `github` is what the hidden line is looked up with: repository, token and, in tests, fetch.
export async function checkChangelog({ title, number, body, draft, merged }, github = {}) {
  if (!title || !Number.isInteger(number) || number < 1 || typeof draft !== 'boolean' || typeof merged !== 'boolean') {
    return problem('input');
  }
  const result = await findProblem({ title, number, body }, github);
  if (result.level === 'ok') return result;
  if (merged && result.code === 'missing') return problem('missing', 'notice', MERGED_WITHOUT_TEXT);

  const strict = !draft || CLOSING.test((body ?? '').trimStart());
  if (strict) return result;
  return result.code === 'missing' ? problem('missing', 'notice', NO_TEXT_YET) : { ...result, level: 'notice' };
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const { title, number, body, draft, merged } = readPullRequest(process.env);
  const result = await checkChangelog(
    { title, number, body: body ?? '', draft, merged },
    { repository: process.env.REPOSITORY, token: process.env.GITHUB_TOKEN },
  );
  console.log(result.level === 'ok' ? result.message : `::${result.level} title=Changelog text::${result.message}`);
  if (result.level === 'error') process.exitCode = 1;
}
