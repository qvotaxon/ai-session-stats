// Keeps the facts that README.md states about the app in step with the code that decides them. Each check reads its
// value from the source of truth and fails if the README says something else, or if a source can no longer be read
// (so a refactor cannot make a check pass by matching nothing).
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8').replace(/\r\n/g, '\n');
const readme = read('README.md');

// The first capture group of `pattern` in `file`; fails when the pattern no longer matches.
function extract(file, pattern) {
  const match = pattern.exec(read(file));
  assert.ok(match, `${file} no longer matches ${pattern}; update this test together with the README`);
  return match[1];
}

const integer = text => Number(text.replace(/[_,]/g, ''));

test('the statusLine command in the README is the one the status line check expects', () => {
  const backend = 'apps/backend/src/Infrastructure/Claude/ClaudeStatusLineChecker.cs';
  const scriptName = extract(backend, /public const string ScriptName = "([^"]+)";/);
  const prefix = extract(backend, /ExpectedCommand\(\) =>\s*\$"([^"{]*)\\"\{fs\.Path\.Combine\(layout\.AppPath, ScriptName\)\}\\""/);
  const installDir = extract('scripts/installer/SessionInsights.iss', /^DefaultDirName=\{localappdata\}\\(.+)$/m);

  const block = /```json\n(\{\n\s*"statusLine"[\s\S]*?)```/.exec(readme);
  assert.ok(block, 'README.md has no json block with a statusLine');
  const command = JSON.parse(block[1]).statusLine.command;

  const appPath = `C:\\Users\\YOUR_NAME\\AppData\\Local\\${installDir}`;
  assert.equal(command, `${prefix.replace(/\\\\/g, '\\')}"${appPath}\\${scriptName}"`);
});

test('the prompt limits in the README match Evolve and the Copilot report digest', () => {
  const evolve = 'apps/backend/src/Infrastructure/Sessions/SkillAnalyzer.cs';
  const digest = 'apps/backend/src/Infrastructure/Reports/CopilotReportDigestBuilder.cs';
  const rows = {
    Evolve: {
      count: integer(extract(evolve, /const int MaxRequests = ([\d_]+);/)),
      length: integer(extract(evolve, /const int MaxPromptLength = ([\d_]+);/)),
    },
    'A report on a Copilot session': {
      count: integer(extract(digest, /const int MaxPrompts = ([\d_]+);/)),
      length: integer(extract(digest, /const int MaxPromptLength = ([\d_]+);/)),
    },
  };

  const section = /^### What happens when you do ask AI\n([\s\S]*?)^### /m.exec(readme);
  assert.ok(section, 'README.md has no section "What happens when you do ask AI"');
  for (const [row, limits] of Object.entries(rows)) {
    const line = section[1].split('\n').find(text => text.startsWith(`| **${row}** |`));
    assert.ok(line, `README.md has no table row for ${row}`);
    const stated = /up to ([\d,]+) of your prompts \(first ([\d,]+) characters each\)/i.exec(line);
    assert.ok(stated, `the README row for ${row} no longer states the prompt limits`);
    assert.deepEqual({ count: integer(stated[1]), length: integer(stated[2]) }, limits, row);
  }
});

test('the log retention in the README matches the logger configuration', () => {
  const days = integer(extract('apps/backend/src/Web/Program.cs', /retainedFileCountLimit: (\d+),/));
  const stated = /at most (\d+) daily files/.exec(readme);
  assert.ok(stated, 'README.md no longer states the log retention');
  assert.equal(integer(stated[1]), days);
});

test('the version example that release-please updates is the current release', () => {
  const version = JSON.parse(read('.release-please-manifest.json'))['.'];
  const config = JSON.parse(read('release-please-config.json'));
  const extraFiles = config.packages['.']['extra-files'] ?? [];
  assert.ok(
    extraFiles.some(entry => entry.type === 'generic' && entry.path === 'README.md'),
    'release-please-config.json must list README.md as a generic extra file',
  );

  const marked = readme.split('\n').filter(line => line.includes('x-release-please-version'));
  assert.equal(marked.length, 1, 'README.md must have exactly one x-release-please-version line');
  const versions = marked[0].match(/\d+\.\d+\.\d+/g) ?? [];
  assert.deepEqual(versions, [version], 'the marked line must name only the current release');
});
