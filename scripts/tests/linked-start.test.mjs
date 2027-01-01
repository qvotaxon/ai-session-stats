// Every script that runs its main code only when it is the started file must also do its work when it is started through a
// linked folder. Otherwise it prints nothing and exits with 0, which reads as a pass (#846).

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, symlinkSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');

// What each script says without any input. No path to `gh` and no variable is passed on, so none of them can reach GitHub.
const SCRIPTS = {
  'apps/frontend/scripts/release-sbom.mjs': { says: /usage: release-sbom\.mjs/ },
  'scripts/cancel-waiting-releases.mjs': { says: /GITHUB_REPOSITORY must be owner\/name/ },
  'scripts/check-adr-headings.mjs': { args: ['adr'], says: /1 ADRs checked, all conform/ },
  'scripts/check-pr-changelog.mjs': {},
  'scripts/check-pr-privacy.mjs': {},
  'scripts/ci-changes.mjs': {},
  'scripts/claim-cleanup.mjs': { says: /REPOSITORY must be owner\/name/ },
  'scripts/issue-housekeeping.mjs': { says: /usage: issue-housekeeping\.mjs/ },
  'scripts/issue-planning.mjs': { says: /planning failed/ },
  'scripts/issue-triage.mjs': { says: /usage: issue-triage\.mjs/ },
  'scripts/release-please.mjs': { says: /release-please failed/ },
  'scripts/unblock-issues.mjs': { says: /REPOSITORY must be owner\/name/ },
};

const MADE_UP_ADR = [
  '# ADR-0001 – Made up',
  '## Status',
  'Accepted (2026-01-10)',
  '## Prologue (Summary)',
  'Made up.',
  '## Discussion (Context)',
  'Made up.',
  '## Solution (Decision)',
  'Made up.',
  '## Consequences (Results)',
  'Made up.',
  '',
].join('\n\n');

let folder;
let linked;

before(() => {
  folder = mkdtempSync(path.join(tmpdir(), 'linked-start-'));
  mkdirSync(path.join(folder, 'adr'));
  writeFileSync(path.join(folder, 'adr', '0001-made-up.md'), MADE_UP_ADR);
  linked = path.join(folder, 'linked');
  // A junction needs no rights on Windows; on Linux the type is ignored and a symbolic link is made.
  symlinkSync(ROOT, linked, 'junction');
});

after(() => {
  // The link goes first and on its own, so that nothing can follow it into the repository.
  unlinkSync(linked);
  rmSync(folder, { recursive: true });
});

const start = (file, args = []) => {
  const { status, stdout, stderr } = spawnSync(process.execPath, [file, ...args], {
    cwd: folder,
    encoding: 'utf8',
    env: { SystemRoot: process.env.SystemRoot ?? '', PATH: '' },
  });
  return { status, output: stdout + stderr };
};

for (const [script, { args, says = /./ }] of Object.entries(SCRIPTS)) {
  test(`${script} does its work through a linked folder, and nothing when it is imported`, () => {
    const direct = start(path.join(ROOT, script), args);
    assert.match(direct.output, says);

    const throughLink = start(path.join(linked, script), args);
    assert.match(throughLink.output, says);
    assert.equal(throughLink.status, direct.status);

    const importer = path.join(folder, 'importer.mjs');
    writeFileSync(importer, `await import(${JSON.stringify(pathToFileURL(path.join(ROOT, script)).href)});\n`);
    assert.deepEqual(start(importer), { status: 0, output: '' });
  });
}
