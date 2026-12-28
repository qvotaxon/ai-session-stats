// Tests tools/signing/check-signed-sbom.mjs (#824): the bill of materials of a signed package holds the hash of each
// signed file. The bill of materials is made up, in the shape of the one of a release: `files[]` with the name
// `app/<name>` and `checksums[]`, where an assembly of our own can have only an all-zero SHA1 and no SHA256.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const SCRIPT = fileURLToPath(new URL('../../tools/signing/check-signed-sbom.mjs', import.meta.url));
const LISTED = [
  { path: 'app/Example.exe', maker: 'ours' },
  { path: 'app/Example.Library.dll', maker: 'ours' },
  { path: 'app/Other.Library.dll', maker: 'other' },
];
const content = (path) => `signed ${path}`;
const digest = (algorithm, text) => createHash(algorithm).update(text).digest('hex');

// The entry of a file as the generator writes it.
const entry = (path, sha256 = digest('sha256', content(path))) => ({
  fileName: path,
  SPDXID: `SPDXRef-File-${path.replace(/[^A-Za-z0-9]/g, '-')}`,
  checksums: [
    { algorithm: 'SHA1', checksumValue: digest('sha1', content(path)) },
    ...(sha256 === null ? [] : [{ algorithm: 'SHA256', checksumValue: sha256 }]),
  ],
});
const zeroEntry = (path) => ({ fileName: path, checksums: [{ algorithm: 'SHA1', checksumValue: '0'.repeat(40) }] });

function fixture(t, files, { listed = LISTED, missing = [] } = {}) {
  const work = mkdtempSync(join(tmpdir(), 'check-signed-sbom-'));
  t.after(() => rmSync(work, { recursive: true, force: true }));
  const release = join(work, 'release');
  for (const { path } of listed) {
    if (missing.includes(path)) continue;
    const file = join(release, ...path.split('/'));
    mkdirSync(dirname(file), { recursive: true });
    writeFileSync(file, content(path));
  }
  const sbom = join(work, 'sbom.spdx.json');
  writeFileSync(sbom, JSON.stringify({ spdxVersion: 'SPDX-2.3', files }));
  const list = join(work, 'list.json');
  writeFileSync(list, JSON.stringify(listed));
  return { work, sbom, list, release };
}

function run(paths) {
  const result = spawnSync(process.execPath, [SCRIPT, paths.sbom, paths.list, paths.release], { encoding: 'utf8' });
  return { status: result.status, output: `${result.stdout}${result.stderr}` };
}

function assertRefused(paths, message) {
  const { status, output } = run(paths);
  assert.equal(status, 1, output);
  assert.match(output, message);
  assert.ok(!output.includes(paths.work), 'the message holds a folder of the runner');
}

const good = () => LISTED.map(({ path }) => entry(path));
const replaced = (path, other) => good().map((file) => (file.fileName === path ? other : file));

test('every listed file once with its own hash passes', (t) => {
  const { status, output } = run(fixture(t, [...good(), entry('app/Untouched.dll', 'f'.repeat(64))]));
  assert.equal(status, 0, output);
  assert.match(output, /3 listed files/);
  assert.doesNotMatch(output, /no SHA256/);
});

test('a hash in capitals is the same hash', (t) => {
  const path = 'app/Example.exe';
  const { status, output } = run(fixture(t, replaced(path, entry(path, digest('sha256', content(path)).toUpperCase()))));
  assert.equal(status, 0, output);
});

test('an assembly of our own without a SHA256 passes and is named', (t) => {
  const { status, output } = run(fixture(t, replaced('app/Example.Library.dll', zeroEntry('app/Example.Library.dll'))));
  assert.equal(status, 0, output);
  assert.match(output, /no SHA256[\s\S]*app\/Example\.Library\.dll/);
});

test('another hash stops', (t) => {
  const path = 'app/Other.Library.dll';
  assertRefused(fixture(t, replaced(path, entry(path, digest('sha256', 'the unsigned file')))), /app\/Other\.Library\.dll: has another SHA256/);
});

test('a second SHA256 that differs stops', (t) => {
  const path = 'app/Example.exe';
  const twice = entry(path);
  twice.checksums.push({ algorithm: 'SHA256', checksumValue: '0'.repeat(64) });
  assertRefused(fixture(t, replaced(path, twice)), /app\/Example\.exe: has another SHA256/);
});

test('a listed file that the bill of materials does not have stops', (t) => {
  const files = good().filter((file) => file.fileName !== 'app/Example.exe');
  assertRefused(fixture(t, files), /app\/Example\.exe: is 0 times in the bill of materials/);
});

test('a listed file that is in it twice stops', (t) => {
  assertRefused(fixture(t, [...good(), entry('app/Example.exe')]), /app\/Example\.exe: is 2 times in the bill of materials/);
});

test('a name in another case is another file', (t) => {
  assertRefused(fixture(t, replaced('app/Example.exe', entry('app/example.exe'))), /app\/Example\.exe: is 0 times/);
});

test('no SHA256 stops for a file of another maker', (t) => {
  const path = 'app/Other.Library.dll';
  assertRefused(fixture(t, replaced(path, zeroEntry(path))), /app\/Other\.Library\.dll: has no SHA256/);
});

test('no SHA256 stops for a program of our own', (t) => {
  const path = 'app/Example.exe';
  assertRefused(fixture(t, replaced(path, zeroEntry(path))), /app\/Example\.exe: has no SHA256/);
});

test('a listed file that is not in the package stops', (t) => {
  assertRefused(fixture(t, good(), { missing: ['app/Example.exe'] }), /app\/Example\.exe: could not be read from the package/);
});

test('an empty list or a bill of materials without files stops', (t) => {
  assertRefused(fixture(t, good(), { listed: [] }), /the list of files to sign is empty/);
  assertRefused(fixture(t, undefined), /the bill of materials has no list of files/);
});

// A path with a link in it: Node then knows the module by another path than the one it was started with.
test('started through a link it still runs its check, and never ends without one', (t) => {
  const folder = mkdtempSync(join(tmpdir(), 'linked-script-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  mkdirSync(join(folder, 'real'));
  copyFileSync(SCRIPT, join(folder, 'real', 'check-signed-sbom.mjs'));
  symlinkSync(join(folder, 'real'), join(folder, 'linked'), 'junction');
  const result = spawnSync(process.execPath, [join(folder, 'linked', 'check-signed-sbom.mjs'), 'no-sbom', 'no-list', 'no-release'], {
    encoding: 'utf8',
    env: { ...process.env, GH_TOKEN: '' },
  });
  assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
  assert.match(result.stdout + result.stderr, /::error::/);
});
