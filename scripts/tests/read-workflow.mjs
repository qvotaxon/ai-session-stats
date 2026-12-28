// Issue 824. Reads a workflow of this repository without a YAML parser and runs the text of a step, for the tests of
// the release workflows. It knows only the shape these workflows have: `needs`, `if`, `runs-on` and `environment` on
// one line, step keys at 8 spaces, and multi-line values with `|`.

import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = fileURLToPath(new URL('../../', import.meta.url));

export const readText = (file) => readFileSync(path.join(ROOT, file), 'utf8').replace(/\r\n/g, '\n');

export const isComment = (line) => /^\s*#/.test(line);

// The keys at one indent, each with its value and the deeper lines below it.
function keysAt(lines, indent) {
  const keys = new Map();
  let current;
  for (const line of lines) {
    if (line.trim() === '' || isComment(line)) continue;
    const match = new RegExp(`^ {${indent}}([\\w-]+):(?: (.*))?$`).exec(line);
    if (match) {
      current = { value: (match[2] ?? '').trim(), lines: [] };
      keys.set(match[1], current);
    } else if (current && line.startsWith(' '.repeat(indent + 1))) {
      current.lines.push(line);
    } else {
      current = undefined;
    }
  }
  return keys;
}

// The value of a key, or the text of its block (`|`).
function textOf(entry, indent) {
  if (!entry) return undefined;
  if (entry.value !== '|') return entry.value;
  return entry.lines.map((line) => line.slice(indent)).join('\n');
}

const mapOf = (entry, indent) =>
  Object.fromEntries([...keysAt(entry?.lines ?? [], indent)].map(([key, value]) => [key, textOf(value, indent + 2)]));

function readStep(lines) {
  const keys = keysAt([`        ${lines[0].slice(8)}`, ...lines.slice(1)], 8);
  return {
    name: keys.get('name')?.value,
    id: keys.get('id')?.value,
    uses: keys.get('uses')?.value.split(' ')[0],
    shell: keys.get('shell')?.value,
    run: textOf(keys.get('run'), 10),
    if: keys.get('if')?.value,
    continueOnError: keys.get('continue-on-error')?.value,
    timeout: keys.get('timeout-minutes')?.value,
    env: mapOf(keys.get('env'), 10),
    with: mapOf(keys.get('with'), 10),
  };
}

export function readWorkflow(name) {
  const text = readText(`.github/workflows/${name}`);
  const lines = text.split('\n');
  const bodies = new Map();
  let body;
  for (const line of lines.slice(lines.indexOf('jobs:') + 1)) {
    const header = /^ {2}([\w-]+):$/.exec(line);
    if (header) {
      body = [];
      bodies.set(header[1], body);
    } else {
      body?.push(line);
    }
  }
  const jobs = new Map(
    [...bodies].map(([id, jobLines]) => {
      const keys = keysAt(jobLines, 4);
      const steps = [];
      let step;
      for (const line of keys.get('steps')?.lines ?? []) {
        if (/^ {6}- /.test(line)) {
          step = [line];
          steps.push(step);
        } else {
          step?.push(line);
        }
      }
      return [
        id,
        {
          name: keys.get('name')?.value,
          needs: keys.get('needs')?.value,
          if: keys.get('if')?.value,
          environment: keys.get('environment')?.value,
          timeout: keys.get('timeout-minutes')?.value,
          concurrency: mapOf(keys.get('concurrency'), 6),
          permissions: mapOf(keys.get('permissions'), 6),
          runsOn: keys.get('runs-on')?.value,
          uses: keys.get('uses')?.value,
          outputs: mapOf(keys.get('outputs'), 6),
          steps: steps.map(readStep),
        },
      ];
    }),
  );
  return { text, jobs };
}

export function inFolder(body) {
  const folder = mkdtempSync(path.join(tmpdir(), 'workflow-step-'));
  try {
    return body(folder);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

// On Windows, `bash` on the path can be the one of WSL, so the one of Git is named.
const BASH =
  process.platform === 'win32'
    ? path.resolve(execFileSync('git', ['--exec-path'], { encoding: 'utf8' }).trim(), '../../../bin/bash.exe')
    : 'bash';

// As GitHub runs a step with `shell: bash`.
export const bash = (script, cwd, env) =>
  spawnSync(BASH, ['--noprofile', '--norc', '-eo', 'pipefail', '-c', script], { cwd, env: { ...process.env, ...env }, encoding: 'utf8' });

// As GitHub runs a step without `shell:`: `bash -e`, and so without pipefail.
export const bashByDefault = (script, cwd, env) =>
  spawnSync(BASH, ['--noprofile', '--norc', '-e', '-c', script], { cwd, env: { ...process.env, ...env }, encoding: 'utf8' });

export const sha256 = (file) => createHash('sha256').update(readFileSync(file)).digest('hex');

// The `name=value` lines of a GITHUB_OUTPUT file. Windows PowerShell starts the file with a byte order mark.
export const readOutputs = (file) =>
  Object.fromEntries(
    readFileSync(file, 'utf8')
      .replace(/^\uFEFF/, '')
      .trim()
      .split(/\r?\n/)
      .map((line) => line.split('=')),
  );

// As GitHub runs a step with `shell: powershell` or `shell: pwsh`: stop on the first error, and end with the exit code
// of the last program. Where there is no Windows PowerShell, PowerShell 7 stands in for it.
export function powershell(step, cwd, env) {
  const script = path.join(cwd, 'step.ps1');
  writeFileSync(
    script,
    `$ErrorActionPreference = 'Stop'\n${step.run}\nif ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) { exit $LASTEXITCODE }\n`,
  );
  const own = { ...process.env, ...env };
  const desktop = step.shell === 'powershell' && process.platform === 'win32';
  // A Windows PowerShell started from PowerShell 7 would inherit its module folders.
  if (desktop) delete own.PSModulePath;
  return spawnSync(desktop ? 'powershell' : 'pwsh', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', script], {
    cwd,
    env: own,
    encoding: 'utf8',
  });
}
