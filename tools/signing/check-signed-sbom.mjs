// Checks that the bill of materials of a signed package describes the signed files (#824): each file of the list is in
// `files[]` exactly once, with the SHA256 of the file in the package. The generator gives some of our own assemblies no
// SHA256; only those may lack it, and their names are printed.
//
//   node tools/signing/check-signed-sbom.mjs <SPDX file> <list> <package folder>
//
// Workflow logs are public: a message holds a path inside the package and never a folder of the runner.

import { createHash } from 'node:crypto';
import { readFileSync, realpathSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

class Refused extends Error {}

function readJson(file, what) {
  try {
    return JSON.parse(readFileSync(file, 'utf8'));
  } catch {
    throw new Refused(`${what} could not be read`);
  }
}

export function checkSignedSbom(sbomFile, listFile, packageFolder) {
  const list = readJson(listFile, 'the list of files to sign');
  if (!Array.isArray(list) || list.length === 0) throw new Refused('the list of files to sign is empty');
  const { files } = readJson(sbomFile, 'the bill of materials') ?? {};
  if (!Array.isArray(files)) throw new Refused('the bill of materials has no list of files');

  const problems = [];
  const without = [];
  for (const { path, maker } of list) {
    const entries = files.filter((file) => file?.fileName === path);
    if (entries.length !== 1) {
      problems.push(`${path}: is ${entries.length} times in the bill of materials instead of once`);
      continue;
    }
    let actual;
    try {
      actual = createHash('sha256').update(readFileSync(join(packageFolder, ...path.split('/')))).digest('hex');
    } catch {
      problems.push(`${path}: could not be read from the package`);
      continue;
    }
    const hashes = (entries[0].checksums ?? []).filter((checksum) => checksum?.algorithm === 'SHA256');
    if (hashes.length === 0) {
      if (maker === 'ours' && path.endsWith('.dll')) without.push(path);
      else problems.push(`${path}: has no SHA256 in the bill of materials`);
    } else if (hashes.some((checksum) => String(checksum.checksumValue).toLowerCase() !== actual)) {
      problems.push(`${path}: has another SHA256 in the bill of materials than the file in the package`);
    }
  }
  if (problems.length > 0) throw new Refused(problems.join('; '));
  return { listed: list.length, without };
}

function main() {
  const [sbomFile, listFile, packageFolder] = process.argv.slice(2);
  try {
    const { listed, without } = checkSignedSbom(sbomFile, listFile, packageFolder);
    console.log(`The bill of materials matches the ${listed} listed files.`);
    if (without.length > 0) console.log(`Our own assemblies with no SHA256 in it: ${without.join(', ')}`);
  } catch (error) {
    // Another error can hold a folder in its text, so only its code is printed.
    console.log(`::error::${error instanceof Refused ? error.message : `the check could not be done (${error.code ?? error.name})`}.`);
    process.exitCode = 1;
  }
}

// Both paths are resolved: a path with a link in it would otherwise end this script with success and without a check.
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) main();
