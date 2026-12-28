// Tests tools/signing/overlay-signed-files.mjs (#824): the signed files replace the built ones only when the folder that
// was handed over holds exactly the listed files. All files are small and made up.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const SCRIPT = fileURLToPath(new URL('../../tools/signing/overlay-signed-files.mjs', import.meta.url));
const LISTED = ['app/Example.exe', 'app/sub/Example.Library.dll'];
const BUILT = { 'app/Example.exe': 'built example', 'app/sub/Example.Library.dll': 'built library', 'app/Untouched.dll': 'untouched' };
const SIGNED = { 'app/Example.exe': 'signed example', 'app/sub/Example.Library.dll': 'signed library' };

function write(folder, files) {
  for (const [name, content] of Object.entries(files)) {
    const file = join(folder, ...name.split('/'));
    mkdirSync(dirname(file), { recursive: true });
    writeFileSync(file, content);
  }
}

// A fresh list, signed folder and package folder, removed after the test.
function fixture(t, { listed = LISTED, signed = SIGNED, built = BUILT } = {}) {
  const work = mkdtempSync(join(tmpdir(), 'overlay-signed-files-'));
  t.after(() => rmSync(work, { recursive: true, force: true }));
  const list = join(work, 'list.json');
  writeFileSync(list, JSON.stringify(listed.map((path) => ({ path, maker: 'ours' }))));
  const signedFolder = join(work, 'signed');
  const packageFolder = join(work, 'package');
  mkdirSync(signedFolder);
  mkdirSync(packageFolder);
  write(signedFolder, signed);
  write(packageFolder, built);
  return { work, list, signed: signedFolder, package: packageFolder };
}

function run(paths) {
  const result = spawnSync(process.execPath, [SCRIPT, paths.list, paths.signed, paths.package], { encoding: 'utf8' });
  return { status: result.status, output: `${result.stdout}${result.stderr}` };
}

const read = (folder, name) => readFileSync(join(folder, ...name.split('/')), 'utf8');

// Nothing was copied: every built file is as it was.
function assertUntouched(paths, built = BUILT) {
  for (const [name, content] of Object.entries(built)) assert.equal(read(paths.package, name), content, name);
}

function assertRefused(paths, message, built) {
  const { status, output } = run(paths);
  assert.equal(status, 1, output);
  assert.match(output, message);
  assert.ok(!output.includes(paths.work), 'the message holds a folder of the runner');
  assertUntouched(paths, built);
}

test('the listed files replace the built ones and nothing else changes', (t) => {
  const paths = fixture(t);
  const { status, output } = run(paths);
  assert.equal(status, 0, output);
  assert.equal(read(paths.package, 'app/Example.exe'), 'signed example');
  assert.equal(read(paths.package, 'app/sub/Example.Library.dll'), 'signed library');
  assert.equal(read(paths.package, 'app/Untouched.dll'), 'untouched');
  assert.deepEqual(readdirSync(join(paths.package, 'app')).sort(), ['Example.exe', 'Untouched.dll', 'sub']);
});

test('a missing signed file stops before anything is copied', (t) => {
  const paths = fixture(t, { signed: { 'app/Example.exe': 'signed example' } });
  assertRefused(paths, /app\/sub\/Example\.Library\.dll: is listed but was not handed over/);
});

test('an extra file stops before anything is copied', (t) => {
  const paths = fixture(t, { signed: { ...SIGNED, 'app/Untouched.dll': 'sneaked in' } });
  assertRefused(paths, /app\/Untouched\.dll: was handed over but is not listed/);
});

test('a file that the package does not have is not added', (t) => {
  const built = { 'app/Example.exe': 'built example' };
  const paths = fixture(t, { built });
  assertRefused(paths, /app\/sub\/Example\.Library\.dll: is not in the package/, built);
});

test('a handed-over name in another case is not the listed file', (t) => {
  const paths = fixture(t, { signed: { 'app/example.exe': 'signed example', 'app/sub/Example.Library.dll': 'signed library' } });
  assertRefused(paths, /app\/example\.exe: was handed over but is not listed/);
});

test('a package file in another case is not replaced', (t) => {
  const built = { 'app/example.exe': 'built example', 'app/sub/Example.Library.dll': 'built library' };
  const paths = fixture(t, { built });
  assertRefused(paths, /app\/Example\.exe: is not in the package/, built);
});

// A junction needs no rights on Windows; on Linux the type is ignored and a symbolic link is made.
test('a link in the handed-over folder stops', (t) => {
  const paths = fixture(t, { signed: { 'app/Example.exe': 'signed example' } });
  const elsewhere = join(paths.work, 'elsewhere');
  write(elsewhere, { 'Example.Library.dll': 'from elsewhere' });
  symlinkSync(elsewhere, join(paths.signed, 'app', 'sub'), 'junction');
  assertRefused(paths, /app\/sub: is a link/);
});

test('a link in the package is not written through', (t) => {
  const paths = fixture(t, { built: { 'app/Example.exe': 'built example' } });
  const elsewhere = join(paths.work, 'elsewhere');
  write(elsewhere, { 'Example.Library.dll': 'outside the package' });
  symlinkSync(elsewhere, join(paths.package, 'app', 'sub'), 'junction');
  const { status, output } = run(paths);
  assert.equal(status, 1, output);
  assert.match(output, /app\/sub\/Example\.Library\.dll: is not in the package/);
  assert.equal(read(elsewhere, 'Example.Library.dll'), 'outside the package');
  assert.equal(read(paths.package, 'app/Example.exe'), 'built example');
});

test('a listed path outside the folders stops', (t) => {
  for (const path of ['../outside.dll', 'app/../../outside.dll', '/outside.dll', 'C:/outside.dll', 'app\\Example.exe', 'app//Example.exe', '']) {
    const paths = fixture(t, { listed: [path] });
    assertRefused(paths, /entry 1 of the list is not a relative path inside the package/);
  }
});

test('an empty list stops', (t) => {
  const paths = fixture(t, { listed: [], signed: {} });
  assertRefused(paths, /the list of files to sign is empty/);
});

test('a missing handed-over folder stops', (t) => {
  const paths = fixture(t);
  rmSync(paths.signed, { recursive: true, force: true });
  assertRefused(paths, /the folder that was handed over could not be read/);
});

// A path with a link in it: Node then knows the module by another path than the one it was started with.
test('started through a link it still runs its check, and never ends without one', (t) => {
  const folder = mkdtempSync(join(tmpdir(), 'linked-script-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  mkdirSync(join(folder, 'real'));
  copyFileSync(SCRIPT, join(folder, 'real', 'overlay-signed-files.mjs'));
  symlinkSync(join(folder, 'real'), join(folder, 'linked'), 'junction');
  const result = spawnSync(process.execPath, [join(folder, 'linked', 'overlay-signed-files.mjs'), 'no-list', 'no-signed', 'no-package'], {
    encoding: 'utf8',
    env: { ...process.env, GH_TOKEN: '' },
  });
  assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
  assert.match(result.stdout + result.stderr, /::error::/);
});
