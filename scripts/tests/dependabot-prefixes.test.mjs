import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const read = (file) => readFileSync(new URL(`../../${file}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');

// Which Dependabot commit prefixes must start a release, and which must not.
const EXPECTED = {
  npm: { prefix: 'deps', development: 'chore(deps-dev)' },
  nuget: { prefix: 'deps' },
  'dotnet-sdk': { prefix: 'deps' },
  'github-actions': { prefix: 'chore(ci)' },
};

// One production package gives a whole group the deps prefix, so the npm groups must stay split.
const EXPECTED_NPM_GROUPS = ['development', 'production'];

const entries = Object.fromEntries(
  read('.github/dependabot.yml')
    .split(/^  - package-ecosystem: /m)
    .slice(1)
    .map((block) => [
      /^"([^"]+)"/.exec(block)[1],
      {
        prefix: /^ +prefix: "([^"]+)"$/m.exec(block)?.[1],
        groups: /^    groups:\n((?: {6}.*\n)+)/m.exec(block)?.[1],
        development: /^ +prefix-development: "([^"]+)"$/m.exec(block)?.[1],
      },
    ]),
);

const releasing = new Set(
  JSON.parse(read('release-please-config.json'))['changelog-sections']
    .filter((section) => !section.hidden)
    .map((section) => section.type),
);

test('each Dependabot ecosystem has the expected prefix', () => {
  assert.deepEqual(Object.keys(entries).sort(), Object.keys(EXPECTED).sort());
  for (const [ecosystem, { prefix, development }] of Object.entries(EXPECTED)) {
    assert.equal(entries[ecosystem].prefix, prefix, ecosystem);
    assert.equal(entries[ecosystem].development, development, ecosystem);
  }
});

test('the npm groups keep production and development packages apart', () => {
  const names = entries.npm.groups.match(/^ {6}[\w-]+:$/gm);
  const types = [...entries.npm.groups.matchAll(/^ {8}dependency-type: "([^"]+)"$/gm)].map((match) => match[1]);
  assert.equal(names.length, EXPECTED_NPM_GROUPS.length);
  assert.deepEqual(types.sort(), EXPECTED_NPM_GROUPS);
});

// release-please's simple strategy ignores deps unless changelog-sections shows it.
test('release-please releases app changes and dependency updates only', () => {
  assert.deepEqual([...releasing].sort(), ['deps', 'feat', 'fix', 'perf', 'revert']);
});

test('titles with these prefixes pass the pr-title check', () => {
  const types = /types='([^']+)'/.exec(read('.github/workflows/pr-title.yml'))[1];
  const title = new RegExp(`^(${types})(\\([a-z0-9._/-]+\\))?!?: [^\\s].*$`);
  for (const { prefix, development } of Object.values(entries)) {
    for (const value of [prefix, development].filter(Boolean)) {
      assert.match(`${value}: Bump example from 1.0.0 to 1.0.1`, title);
    }
  }
});
