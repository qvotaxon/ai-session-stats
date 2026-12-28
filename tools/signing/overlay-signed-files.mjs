// Puts the signed files of the signing job over the built ones (#824). The folder that was handed over must hold exactly
// the files of the list, and each of them must already be in the package. Everything is checked before the first copy.
//
//   node tools/signing/overlay-signed-files.mjs <list> <signed folder> <package folder>
//
// Workflow logs are public: a message holds a path inside the package and never a folder of the runner.

import { copyFileSync, lstatSync, readFileSync, readdirSync, realpathSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

class Refused extends Error {}

// Forward slashes, no empty part, no `.` or `..`, no drive.
const isInside = (path) =>
  typeof path === 'string' && !/[\\:]/.test(path) && path.split('/').every((part) => part !== '' && part !== '.' && part !== '..');

function readList(file) {
  const entries = JSON.parse(readFileSync(file, 'utf8'));
  if (!Array.isArray(entries) || entries.length === 0) throw new Refused('the list of files to sign is empty');
  return entries.map((entry, index) => {
    if (!isInside(entry?.path)) throw new Refused(`entry ${index + 1} of the list is not a relative path inside the package`);
    return entry.path;
  });
}

// The relative paths of all files under a folder. A link, or anything else that is no file or folder, is a problem.
function walk(folder, problems, prefix = '') {
  const files = [];
  for (const item of readdirSync(folder, { withFileTypes: true })) {
    const name = prefix + item.name;
    if (item.isDirectory()) files.push(...walk(join(folder, item.name), problems, `${name}/`));
    else if (item.isFile()) files.push(name);
    else problems.push(`${name}: is a link or no ordinary file`);
  }
  return files;
}

// Whether the folder has this file, with every part in the same case and no link on the way. The directory is listed,
// because a file system can find a name in another case.
function hasFile(folder, path) {
  const parts = path.split('/');
  let current = folder;
  for (const [index, part] of parts.entries()) {
    if (!readdirSync(current).includes(part)) return false;
    current = join(current, part);
    const stats = lstatSync(current);
    if (index < parts.length - 1 ? !stats.isDirectory() : !stats.isFile()) return false;
  }
  return true;
}

export function overlay(listFile, signedFolder, packageFolder) {
  const listed = readList(listFile);
  const problems = [];
  let handed;
  try {
    handed = walk(signedFolder, problems);
  } catch {
    throw new Refused('the folder that was handed over could not be read');
  }
  for (const name of handed) if (!listed.includes(name)) problems.push(`${name}: was handed over but is not listed`);
  for (const name of listed) {
    if (!handed.includes(name)) problems.push(`${name}: is listed but was not handed over`);
    if (!hasFile(packageFolder, name)) problems.push(`${name}: is not in the package`);
  }
  if (problems.length > 0) throw new Refused(problems.join('; '));
  for (const name of listed) copyFileSync(join(signedFolder, ...name.split('/')), join(packageFolder, ...name.split('/')));
  return listed.length;
}

function main() {
  const [listFile, signedFolder, packageFolder] = process.argv.slice(2);
  try {
    console.log(`${overlay(listFile, signedFolder, packageFolder)} signed files put into the package.`);
  } catch (error) {
    // Another error can hold a folder in its text, so only its code is printed.
    console.log(`::error::${error instanceof Refused ? error.message : `the files could not be copied (${error.code ?? error.name})`}.`);
    process.exitCode = 1;
  }
}

// Both paths are resolved: a path with a link in it would otherwise end this script with success and without a check.
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) main();
