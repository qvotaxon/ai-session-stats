// Issue 824. What the release workflow must keep to before, during and after signing: no cache, GitHub's own runners,
// pinned attest actions in one file, one way to build Setup, the order and the limits of the signing job, what each step
// of it is given, and jobs that stop on a missing or other value. The `run` text of a step is run with made-up files and
// stand-ins for the scripts; nothing logs in or signs.

import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';

import { ROOT, bash, bashByDefault, inFolder, isComment, powershell, readOutputs, readText, readWorkflow, sha256 } from './read-workflow.mjs';

const PACKAGE = 'package-release.yml';
const workflow = readWorkflow(PACKAGE);
const release = readWorkflow('release.yml');
const { jobs } = workflow;
const allSteps = [...jobs.values()].flatMap(({ steps }) => steps);

const stepWhere = (job, what, match) => {
  const found = jobs.get(job).steps.filter(match);
  assert.equal(found.length, 1, `${job} has one step ${what}`);
  return found[0];
};
const stepNamed = (job, name) => stepWhere(job, name, (step) => step.name === name);
const indexOf = (job, match) => jobs.get(job).steps.findIndex(match);
const usesAction = (step, name) => step.uses?.startsWith(`${name}@`) ?? false;

test('no step keeps a cache that another run could read', () => {
  const nodes = allSteps.filter((step) => usesAction(step, 'actions/setup-node'));
  assert.ok(nodes.length > 0);
  for (const step of nodes) assert.equal(step.with['package-manager-cache'], 'false');
  for (const step of allSteps) {
    assert.doesNotMatch(step.uses ?? '', /^actions\/cache(\/[\w-]+)?@/);
    assert.ok([undefined, 'false'].includes(step.with.cache), `${step.uses} sets a cache`);
  }
});

test('every job runs on a runner that GitHub hosts', () => {
  for (const [file, { jobs: found }] of Object.entries({ [PACKAGE]: workflow, 'release.yml': release })) {
    for (const [id, job] of found) {
      if (job.uses) continue;
      assert.match(job.runsOn ?? '', /^(ubuntu-24\.04|windows-2025)$/, `${file}, job ${id}`);
    }
  }
});

test('only this workflow attests, with the pinned actions', () => {
  const found = readdirSync(path.join(ROOT, '.github/workflows'))
    .filter((file) => /\.ya?ml$/.test(file))
    .flatMap((file) =>
      readText(`.github/workflows/${file}`)
        .split('\n')
        .filter((line) => !isComment(line) && /uses:\s*['"]?actions\/attest/.test(line))
        .map((line) => `${file} ${line.replace(/^.*uses:\s*/, '').split(' ')[0]}`),
    );
  const provenance = 'actions/attest-build-provenance@4d101475d8b20a2381f78447822ac1eab6504dd8';
  const sbom = 'actions/attest-sbom@c604332985a26aa8cf1bdc465b92731239ec6b9e';
  assert.deepEqual(found, [`${PACKAGE} ${provenance}`, `${PACKAGE} ${sbom}`, `${PACKAGE} ${provenance}`]);
});

test('release.yml calls this workflow of its own commit', () => {
  const calls = [...release.jobs.values()].map((job) => job.uses).filter(Boolean);
  assert.deepEqual(calls, [`./.github/workflows/${PACKAGE}`, `./.github/workflows/${PACKAGE}`]);
});

test('whoever verifies a release names this workflow as the signer', () => {
  const file = `.github/workflows/${PACKAGE}`;
  for (const document of ['README.md', 'docs/user-guide.md']) {
    const named = [...readText(document).matchAll(/--signer-workflow[ =]+([^\s`]+\.yml)/g)].map((match) => match[1]);
    assert.ok(named.length > 0, document);
    for (const value of named) assert.equal(value, `qvotaxon/ai-session-stats/${file}`, document);
  }
  for (const script of ['scripts/install.ps1', 'scripts/update-release.ps1']) {
    const text = readText(script);
    const passed = [...text.matchAll(/'--signer-workflow',\s*(\$\w+|"[^"]*")/g)].map((match) => match[1]);
    assert.ok(passed.length > 0, script);
    for (const value of passed) {
      // A variable is followed to the one place that gives it a value.
      const literal = value.startsWith('$') ? new RegExp(`^\\${value} = (".*")$`, 'm').exec(text)?.[1] : value;
      assert.equal(literal, `"$repository/${file}"`, script);
    }
  }
});

test('build gives the time of the files and the checksums of what compiles Setup, directly after the checkout', () => {
  const { steps, outputs } = jobs.get('build');
  const step = steps[1];
  assert.ok(usesAction(steps[0], 'actions/checkout'));
  assert.equal(step.id, 'setup-inputs');
  assert.equal(step.shell, 'bash');
  for (const name of ['file-time', 'iss-sha256', 'build-setup-sha256']) {
    assert.equal(outputs[name], `\${{ steps.setup-inputs.outputs.${name} }}`);
  }
  inFolder((folder) => {
    const installer = path.join(folder, 'scripts', 'installer');
    mkdirSync(installer, { recursive: true });
    writeFileSync(path.join(installer, 'SessionInsights.iss'), 'script\n');
    writeFileSync(path.join(installer, 'build-setup.ps1'), 'build\n');
    const identity = ['-c', 'user.name=test', '-c', 'user.email=test@example.invalid', '-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=none'];
    execFileSync('git', ['init', '--quiet'], { cwd: folder });
    execFileSync('git', [...identity, 'commit', '--quiet', '--allow-empty', '-m', 'made up'], {
      cwd: folder,
      env: { ...process.env, GIT_COMMITTER_DATE: '2026-01-02T03:04:05+01:00' },
    });
    const result = bash(step.run, folder, { GITHUB_OUTPUT: 'outputs' });
    assert.equal(result.status, 0, result.stderr);
    assert.deepEqual(readOutputs(path.join(folder, 'outputs')), {
      'file-time': '2026-01-02T03:04:05+01:00',
      'iss-sha256': sha256(path.join(installer, 'SessionInsights.iss')),
      'build-setup-sha256': sha256(path.join(installer, 'build-setup.ps1')),
    });
  });
});

test('Inno Setup comes from the one script that pins it', () => {
  const step = stepNamed('installer', 'Install Inno Setup');
  assert.equal(step.shell, 'powershell');
  assert.equal(step.run, '.\\scripts\\installer\\install-inno-setup.ps1');
  assert.doesNotMatch(workflow.text, /innosetup-|ISCC/i);
});

// The step with a stand-in for build-setup.ps1 that records what it is given and, as the first compile does, leaves the
// exit code of a compiler that stopped on purpose.
function buildInstaller(env, { fails = false, silent = false } = {}) {
  const step = stepNamed('installer', 'Build installer');
  return inFolder((folder) => {
    const temp = path.join(folder, 'temp');
    mkdirSync(path.join(folder, 'scripts', 'installer'), { recursive: true });
    mkdirSync(path.join(folder, 'release', 'app'), { recursive: true });
    mkdirSync(temp);
    writeFileSync(path.join(folder, 'release', 'app', 'a'), 'app');
    writeFileSync(
      path.join(folder, 'scripts', 'installer', 'build-setup.ps1'),
      [
        'param([string] $Mode, [string] $Time, [string] $AppVersion)',
        "$tree = Test-Path (Join-Path $env:RUNNER_TEMP 'setup-source/app/a')",
        '"$Mode|$Time|$AppVersion|$tree" | Set-Content -Path (Join-Path $env:RUNNER_TEMP \'asked\')',
        ...(fails ? ["throw 'no Setup'"] : []),
        // Ends without a throw and without a file, with the exit code of a success.
        ...(silent ? ['$global:LASTEXITCODE = 0', 'return'] : []),
        "$built = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP 'built')",
        "[IO.File]::WriteAllText((Join-Path $built 'tree-manifest.txt'), 'manifest')",
        "if ($Mode -eq 'WriteUninstaller') {",
        "  $uninstaller = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP 'setup-uninstaller')",
        "  [IO.File]::WriteAllText((Join-Path $uninstaller 'uninst-made-up.e32'), 'made-up uninstaller')",
        '  $global:LASTEXITCODE = 2',
        '  return',
        '}',
        "[IO.File]::WriteAllText((Join-Path $built 'SessionInsights-Setup.exe'), 'made-up setup')",
      ].join('\n'),
    );
    writeFileSync(path.join(temp, 'outputs'), '');
    const result = powershell(step, folder, { ...env, RUNNER_TEMP: temp, GITHUB_OUTPUT: path.join(temp, 'outputs') });
    const output = path.join(temp, 'installer-output');
    const read = (file) => (existsSync(file) ? readFileSync(file) : undefined);
    const files = existsSync(output) ? readdirSync(output).sort() : [];
    const text = readFileSync(path.join(temp, 'outputs'), 'utf8').replace(/^\uFEFF/, '').trim();
    return {
      status: result.status,
      stderr: result.stderr,
      asked: read(path.join(temp, 'asked'))?.toString().trim(),
      files,
      hashes: Object.fromEntries(files.map((file) => [file, sha256(path.join(output, file))])),
      checksum: read(path.join(output, 'SessionInsights-Setup.exe.sha256')),
      outputs: text,
    };
  });
}

const TIME = '2026-01-02T03:04:05+01:00';
const STABLE = { RELEASE_TAG: 'v1.2.3', PREVIEW: 'false', SIGN_PREVIEW: 'false', FILE_TIME: TIME };
const ORDINARY = { RELEASE_TAG: 'v1.2.3-preview.45', PREVIEW: 'true', SIGN_PREVIEW: 'false', FILE_TIME: TIME };
const SIGNED_PREVIEW = { ...ORDINARY, SIGN_PREVIEW: 'true' };

test('installer: its step is given the time of the files and nothing else', () => {
  const step = stepNamed('installer', 'Build installer');
  assert.equal(step.id, 'build-setup');
  assert.equal(step.shell, 'powershell');
  assert.equal(step.if, undefined);
  assert.deepEqual(step.env, { FILE_TIME: '${{ needs.build.outputs.file-time }}' });
});

test('installer: an ordinary preview compiles a complete Setup without a signature', () => {
  const built = buildInstaller(ORDINARY);
  assert.equal(built.status, 0, built.stderr);
  // The package tree is at its place before the compile. A preview's unique number is only in the tag.
  assert.equal(built.asked, `Unsigned|${TIME}|1.2.3-preview|True`);
  assert.deepEqual(built.files, ['SessionInsights-Setup.exe', 'SessionInsights-Setup.exe.sha256']);
  // One line, without a line end or a byte order mark.
  assert.equal(built.checksum.toString('latin1'), `${built.hashes['SessionInsights-Setup.exe']}  SessionInsights-Setup.exe`);
  assert.equal(built.outputs, '');
});

test('installer: a signed run hands over only the unsigned uninstaller and its checksum', () => {
  for (const [env, version] of [[STABLE, '1.2.3'], [SIGNED_PREVIEW, '1.2.3-preview']]) {
    const built = buildInstaller(env);
    // The first compile leaves a failing exit code on purpose; the step succeeds all the same.
    assert.equal(built.status, 0, built.stderr);
    assert.equal(built.asked, `WriteUninstaller|${TIME}|${version}|True`);
    assert.deepEqual(built.files, ['uninst-made-up.e32']);
    assert.equal(built.outputs, `uninstaller-sha256=${built.hashes['uninst-made-up.e32']}`);
  }
});

test('installer: a failed compile gives no file', () => {
  const built = buildInstaller(STABLE, { fails: true });
  assert.notEqual(built.status, 0);
  assert.deepEqual(built.files, []);
});

// The step sets the exit code back after the compile, so a missing file has to stop it by itself.
test('installer: a compile that leaves no uninstaller or no Setup stops the job', () => {
  for (const [what, env] of [['no uninstaller, stable', STABLE], ['no uninstaller, signed preview', SIGNED_PREVIEW], ['no Setup', ORDINARY]]) {
    const built = buildInstaller(env, { silent: true });
    assert.notEqual(built.status, 0, what);
    assert.deepEqual(built.files, [], what);
    assert.equal(built.outputs, '', what);
  }
  assert.notEqual(buildInstaller(ORDINARY, { fails: true }).status, 0, 'a failed compile of a complete Setup');
});

test('installer: one upload of that folder, kept as long as the repository keeps artifacts', () => {
  const upload = stepWhere('installer', 'that uploads', (step) => usesAction(step, 'actions/upload-artifact'));
  assert.equal(upload.with.path, '${{ runner.temp }}/installer-output');
  assert.equal(upload.with['retention-days'], undefined);
});

test('installer: gives the name of the artifact and every checksum as a job output', () => {
  assert.deepEqual(jobs.get('installer').outputs, {
    artifact: 'unsigned-uninstaller-${{ github.run_attempt }}',
    'uninstaller-sha256': '${{ steps.build-setup.outputs.uninstaller-sha256 }}',
    'list-sha256': '${{ steps.list-hashes.outputs.list-sha256 }}',
    'signer-sha256': '${{ steps.list-hashes.outputs.signer-sha256 }}',
  });
  const step = stepWhere('installer', 'with the id list-hashes', (one) => one.id === 'list-hashes');
  assert.equal(step.shell, 'powershell');
  assert.equal(step.if, undefined);
  assert.equal(step.run, '.\\tools\\signing\\write-list-hashes.ps1');
});

// ---- the head of the workflow ----

test('head: a signed preview is off by default, and the one secret may be left out', () => {
  const head = workflow.text.slice(0, workflow.text.indexOf('\njobs:\n')).split('\n').filter((line) => !isComment(line)).join('\n');
  assert.match(head, /\n      sign_preview:\n        type: boolean\n        default: false\n/);
  assert.match(head, /\n    secrets:\n      CERTUM_ACCOUNT_ADDRESS:\n        required: false\n/);
  assert.equal(head.match(/^      [A-Z_]+:$/gm).length, 1, 'one secret is declared');
  assert.match(head, /\n  SIGN_PREVIEW: \$\{\{ inputs\.sign_preview \}\}(\n|$)/);
});

// ---- the job sign ----

const action = (step) => step.uses?.split('@')[0];
const label = (step) => step.name ?? action(step);
const signSteps = () => jobs.get('sign')?.steps ?? [];
const signStep = (name) => stepNamed('sign', name);
const download = 'actions/download-artifact';
const upload = 'actions/upload-artifact';

// Each step in order, with its limit in minutes and the shell of its `run`.
const SIGN_STEPS = [
  ['actions/checkout', 2, undefined],
  ['Check the rules of the environment', 2, 'bash'],
  ['Check what this job is given', 1, 'pwsh'],
  ['Guard', 1, 'pwsh'],
  [download, 3, undefined],
  [download, 3, undefined],
  ['Check and unpack what was handed over', 2, 'pwsh'],
  ['Install Inno Setup', 3, 'powershell'],
  ['Install SimplySign Desktop', 12, 'pwsh'],
  ['Make the keys', 2, 'pwsh'],
  [upload, 1, undefined],
  ['Sign', 50, 'pwsh'],
  ['Clean up', 5, 'pwsh'],
  ['Collect the signed files', 2, 'powershell'],
  [upload, 3, undefined],
];

test('sign: every step in its order, with a limit, and the limits fit in that of the job', () => {
  assert.deepEqual(signSteps().map((step) => [label(step), Number(step.timeout), step.shell]), SIGN_STEPS);
  const total = signSteps().reduce((sum, step) => sum + Number(step.timeout), 0);
  assert.equal(jobs.get('sign').timeout, '100');
  assert.ok(total < 100, `the steps add up to ${total} minutes`);
  const called = (name) => signStep(name).run;
  assert.equal(called('Check the rules of the environment'), 'node tools/signing/check-environment-rules.mjs signing');
  assert.equal(called('Install Inno Setup'), '.\\scripts\\installer\\install-inno-setup.ps1');
  assert.equal(called('Install SimplySign Desktop'), '.\\tools\\signing\\install-simplysign.ps1');
  assert.equal(called('Make the keys'), '.\\tools\\signing\\prepare-signing.ps1 -Step Keys');
  assert.equal(called('Clean up'), '.\\tools\\signing\\clean-up-signing.ps1');
  assert.equal(called('Collect the signed files'), '.\\tools\\signing\\collect-signed-files.ps1');
});

test('sign: one login at a time, read rights only, and no name of its own', () => {
  const job = jobs.get('sign');
  assert.ok(job, 'the job sign exists');
  assert.equal(job.environment, 'signing');
  assert.deepEqual(job.concurrency, { group: 'signing', 'cancel-in-progress': 'false', queue: 'max' });
  assert.deepEqual(job.permissions, { contents: 'read' });
  // The helper that sends the code finds the job by its id.
  assert.equal(job.name, undefined);
  for (const [id, other] of jobs) assert.doesNotMatch(other.name ?? id, / \/ sign$/);
  assert.equal([...jobs.values()].filter((other) => other.name === 'sign').length, 0);
});

test('sign: the clean-up comes directly after the signing and always runs', () => {
  const steps = signSteps();
  const signing = steps.findIndex((step) => step.name === 'Sign');
  assert.ok(signing >= 0, 'the job has the step Sign');
  assert.equal(steps[signing + 1].name, 'Clean up');
  assert.equal(steps[signing + 1].uses, undefined);
  assert.equal(steps[signing + 1].if, 'always()');
  for (const [at, step] of steps.entries()) {
    assert.equal(step.continueOnError, undefined, label(step));
    if (at !== signing + 1) assert.equal(step.if, undefined, label(step));
  }
});

test('secrets and tokens: only the signing step is given the address, and only two steps of sign a token', () => {
  const given = (match) =>
    signSteps().flatMap((step) =>
      Object.entries({ ...step.env, ...step.with, run: step.run ?? '' })
        .filter(([, value]) => match.test(value ?? ''))
        .map(([name]) => `${label(step)}: ${name}`),
    );
  assert.deepEqual(given(/secrets\./), ['Check what this job is given: ADDRESS_GIVEN', 'Sign: CERTUM_ACCOUNT_ADDRESS']);
  assert.equal(signStep('Check what this job is given').env.ADDRESS_GIVEN, "${{ secrets.CERTUM_ACCOUNT_ADDRESS != '' }}");
  assert.equal(signStep('Sign').env.CERTUM_ACCOUNT_ADDRESS, '${{ secrets.CERTUM_ACCOUNT_ADDRESS }}');
  assert.deepEqual(given(/github\.token|GITHUB_TOKEN/), ['Check the rules of the environment: GH_TOKEN', 'Sign: GH_TOKEN']);
  // Counted in the whole file, so that no other job and no env of a job or of the workflow takes either.
  const lines = workflow.text.split('\n').filter((line) => !isComment(line));
  assert.equal(lines.filter((line) => /secrets\./.test(line)).length, 2);
  assert.doesNotMatch(lines.join('\n'), /secrets: inherit/);
});

// The values that an earlier job gives, by the name of the variable that holds them.
const SIGN_INPUTS = {
  BUILD_ARTIFACT: 'build.outputs.artifact',
  TAR_SHA256: 'build.outputs.tar-sha256',
  FILE_TIME: 'build.outputs.file-time',
  INSTALLER_SCRIPT_SHA256: 'build.outputs.iss-sha256',
  BUILD_SETUP_SHA256: 'build.outputs.build-setup-sha256',
  UNINSTALLER_ARTIFACT: 'installer.outputs.artifact',
  UNINSTALLER_SHA256: 'installer.outputs.uninstaller-sha256',
  LIST_SHA256: 'installer.outputs.list-sha256',
  SIGNER_SHA256: 'installer.outputs.signer-sha256',
};
const fromOutputs = (names) => Object.fromEntries(names.map((name) => [name, `\${{ needs.${SIGN_INPUTS[name]} }}`]));

test('sign: a missing value of an earlier job or a missing secret stops it before the guard', () => {
  const step = signStep('Check what this job is given');
  const { ADDRESS_GIVEN, ...values } = step.env;
  assert.deepEqual(values, fromOutputs(Object.keys(SIGN_INPUTS)));
  const good = { ...Object.fromEntries(Object.keys(SIGN_INPUTS).map((name) => [name, 'given'])), ADDRESS_GIVEN: 'true' };
  inFolder((folder) => {
    const passed = powershell(step, folder, good);
    assert.equal(passed.status, 0, passed.stderr);
    for (const name of Object.keys(good)) {
      const value = name === 'ADDRESS_GIVEN' ? 'false' : '';
      assert.notEqual(powershell(step, folder, { ...good, [name]: value }).status, 0, `${name} is '${value}'`);
    }
  });
});

// Runs a step of sign with a stand-in for one script, which writes what it is given to the file `asked`.
function askedBy(step, script, parameters, env, arrange) {
  return inFolder((folder) => {
    const temp = path.join(folder, 'temp');
    mkdirSync(path.join(folder, 'tools', 'signing'), { recursive: true });
    mkdirSync(temp);
    arrange?.(temp);
    writeFileSync(
      path.join(folder, 'tools', 'signing', script),
      [
        `param(${parameters.map((name) => `[string] $${name}`).join(', ')})`,
        `@(${parameters.map((name) => `$${name}`).join(', ')}) | Set-Content -Path (Join-Path $env:RUNNER_TEMP 'asked')`,
      ].join('\n'),
    );
    const result = powershell(step, folder, { ...env, RUNNER_TEMP: temp });
    assert.equal(result.status, 0, result.stderr);
    return { temp, asked: readFileSync(path.join(temp, 'asked'), 'utf8').replace(/^\uFEFF/, '').trim().split(/\r?\n/) };
  });
}

test('sign: the guard is given the four checksums under their own names', () => {
  const step = signStep('Guard');
  const names = ['BUILD_SETUP_SHA256', 'INSTALLER_SCRIPT_SHA256', 'LIST_SHA256', 'SIGNER_SHA256'];
  assert.deepEqual(step.env, fromOutputs(names));
  const parameters = ['Step', 'BuildSetupSha256', 'InstallerScriptSha256', 'ListSha256', 'ThumbprintSha256'];
  const env = Object.fromEntries(names.map((name) => [name, `value of ${name}`]));
  const { asked } = askedBy(step, 'prepare-signing.ps1', parameters, env);
  assert.deepEqual(asked, ['Guard', ...names.map((name) => `value of ${name}`)]);
});

test('sign: another package or uninstaller than the job outputs say stops it before anything is unpacked', () => {
  const step = signStep('Check and unpack what was handed over');
  assert.deepEqual(step.env, fromOutputs(['TAR_SHA256', 'UNINSTALLER_SHA256']));
  const run = (change) =>
    inFolder((folder) => {
      const temp = path.join(folder, 'temp');
      const handed = path.join(temp, 'unsigned-package');
      mkdirSync(path.join(folder, 'tools', 'signing'), { recursive: true });
      mkdirSync(path.join(temp, 'unsigned-uninstaller'), { recursive: true });
      mkdirSync(path.join(folder, 'content', 'app'), { recursive: true });
      mkdirSync(handed);
      copyFileSync(path.join(ROOT, 'tools', 'signing', 'check-handed-over.ps1'), path.join(folder, 'tools', 'signing', 'check-handed-over.ps1'));
      writeFileSync(path.join(folder, 'content', 'app', 'a'), 'app');
      execFileSync('tar', ['-cf', 'package.tar', '-C', 'content', 'app'], { cwd: folder });
      const tar = path.join(handed, 'unsigned-package.tar');
      const uninstaller = path.join(temp, 'unsigned-uninstaller', 'uninst-made-up.e32');
      copyFileSync(path.join(folder, 'package.tar'), tar);
      writeFileSync(uninstaller, 'made-up uninstaller');
      const env = { TAR_SHA256: sha256(tar), UNINSTALLER_SHA256: sha256(uninstaller), RUNNER_TEMP: temp };
      change?.({ tar, uninstaller, env });
      const result = powershell(step, folder, env);
      return { status: result.status, stderr: result.stderr, unpacked: existsSync(path.join(handed, 'tree', 'app', 'a')) };
    });
  const good = run();
  assert.equal(good.status, 0, good.stderr);
  assert.ok(good.unpacked);
  for (const [what, change] of [
    ['another package', ({ env }) => (env.TAR_SHA256 = '0'.repeat(64))],
    ['another uninstaller', ({ env }) => (env.UNINSTALLER_SHA256 = '0'.repeat(64))],
    ['an empty package output', ({ env }) => (env.TAR_SHA256 = '')],
    ['an empty uninstaller output', ({ env }) => (env.UNINSTALLER_SHA256 = '')],
  ]) {
    const result = run(change);
    assert.notEqual(result.status, 0, what);
    assert.ok(!result.unpacked, what);
  }
});

test('sign: the signing script is given the unpacked package, the uninstaller, the version and the time', () => {
  const step = signStep('Sign');
  assert.deepEqual(step.env, {
    GH_TOKEN: '${{ github.token }}',
    CERTUM_ACCOUNT_ADDRESS: '${{ secrets.CERTUM_ACCOUNT_ADDRESS }}',
    FILE_TIME: '${{ needs.build.outputs.file-time }}',
  });
  const parameters = ['PackagePath', 'UninstallerPath', 'AppVersion', 'Time'];
  for (const [run, version] of [[STABLE, '1.2.3'], [SIGNED_PREVIEW, '1.2.3-preview']]) {
    const env = { RELEASE_TAG: run.RELEASE_TAG, PREVIEW: run.PREVIEW, FILE_TIME: TIME };
    const { temp, asked } = askedBy(step, 'sign-release.ps1', parameters, env, (folder) => {
      mkdirSync(path.join(folder, 'unsigned-uninstaller'));
      writeFileSync(path.join(folder, 'unsigned-uninstaller', 'uninst-made-up.e32'), 'made-up');
    });
    const relative = (value) => path.relative(temp, value).replaceAll('\\', '/');
    assert.deepEqual([relative(asked[0]), relative(asked[1]), asked[2], asked[3]], [
      'unsigned-package/tree',
      'unsigned-uninstaller/uninst-made-up.e32',
      version,
      TIME,
    ]);
  }
});

test('downloads: every job takes artifacts of its own run only, without a token', () => {
  const downloads = allSteps.filter((step) => usesAction(step, download));
  assert.ok(downloads.length > 0);
  for (const step of downloads) {
    for (const key of Object.keys(step.with)) assert.match(key, /^(name|path|pattern|merge-multiple)$/);
  }
  assert.deepEqual(
    signSteps().filter((step) => usesAction(step, download)).map((step) => [step.with.name, step.with.path]),
    [
      ['${{ needs.build.outputs.artifact }}', '${{ runner.temp }}/unsigned-package'],
      ['${{ needs.installer.outputs.artifact }}', '${{ runner.temp }}/unsigned-uninstaller'],
    ],
  );
});

test('sign: no build tool of the app, no other Action and no way for someone to reach the runner', () => {
  const steps = signSteps();
  assert.ok(steps.length > 0, 'the job sign has steps');
  for (const step of steps) {
    if (step.uses) assert.match(action(step), /^actions\/(checkout|download-artifact|upload-artifact)$/);
    assert.doesNotMatch(step.run ?? '', /\b(pnpm|npm|npx|yarn|dotnet|nuget|msbuild|choco|winget|pip)\b/i, label(step));
  }
  // Known words and Actions only; a review covers the rest.
  const code = workflow.text.split('\n').filter((line) => !isComment(line)).join('\n');
  assert.doesNotMatch(code, /tmate|upterm|ngrok|cloudflared|tailscale|PSRemoting|winrm|fDenyTSConnections|sshd|\bssh\b|\brdp\b|\bvnc|anydesk|teamviewer|rustdesk/i);
});

// ---- how long artifacts are kept ----

const RUNS = {
  stable: { preview: false, signPreview: false },
  'signed preview': { preview: true, signPreview: true },
  'ordinary preview': { preview: true, signPreview: false },
};

// The number that an expression of `retention-days` gives in a run.
function days(value, { preview, signPreview }) {
  if (/^\d+$/.test(value ?? '')) return Number(value);
  const code = /^\$\{\{ (.*) \}\}$/.exec(value ?? '')?.[1];
  assert.ok(code, `${value} is a number or an expression`);
  const script = code.replace(/inputs\.sign_preview/g, 'signPreview').replace(/inputs\.preview/g, 'preview').replace(/==/g, '===');
  return new Function('preview', 'signPreview', `return (${script});`)(preview, signPreview);
}

const uploadOf = (job, name) =>
  stepWhere(job, `that uploads ${name}`, (step) => usesAction(step, upload) && step.with.name === name);

test('sign: the public keys are kept for a day, the signed files for 7 days or, in a preview, 1', () => {
  const keys = uploadOf('sign', 'signing-keys-${{ github.run_attempt }}');
  assert.equal(keys.with.path, '${{ runner.temp }}/signing-keys/signing-keys.json');
  assert.equal(keys.with['if-no-files-found'], 'error');
  assert.equal(days(keys.with['retention-days'], RUNS.stable), 1);
  const files = uploadOf('sign', 'signed-files-${{ github.run_attempt }}');
  assert.equal(files.with.path, '${{ runner.temp }}/signed-files');
  assert.equal(files.with['if-no-files-found'], 'error');
  assert.equal(days(files.with['retention-days'], RUNS.stable), 7);
  assert.equal(days(files.with['retention-days'], RUNS['signed preview']), 1);
  assert.equal(jobs.get('sign').outputs.artifact, 'signed-files-${{ github.run_attempt }}');
});

test('package: the archive is kept for 7 days, 1 in a signed preview and the default in an ordinary one', () => {
  const kept = uploadOf('package', 'package-archive').with['retention-days'];
  assert.deepEqual(Object.values(RUNS).map((run) => days(kept, run)), [7, 1, 0]);
});

test('signed: the installer is kept for 7 days, or 1 in a signed preview', () => {
  const kept = uploadOf('signed', 'package-installer').with['retention-days'];
  assert.deepEqual([days(kept, RUNS.stable), days(kept, RUNS['signed preview'])], [7, 1]);
});

// ---- every step of every job ----

const WHEN_SIGNED = 'inputs.preview == false || inputs.sign_preview == true';

// Each step in order as name or Action, shell and condition. A step that is removed, moved or given a condition is seen.
const EVERY_STEP = {
  'build-app': [
    ['Check that the tag is the commit of this run', 'bash', 'inputs.preview == false'],
    ['actions/checkout'],
    ['actions/setup-dotnet'],
    ['Publish the app executable', 'bash'],
    ['actions/upload-artifact'],
  ],
  build: [
    ['actions/checkout'],
    ['Read what Setup is built from', 'bash'],
    ['actions/setup-node'],
    ['pnpm/action-setup'],
    ['actions/setup-dotnet'],
    ['Build frontend'],
    ['Publish self-contained Windows application'],
    ['actions/download-artifact'],
    ['Put the Windows-built app executable in the archive'],
    ['Fetch the pinned verifier tools'],
    ['Ship the runtime and framework notice files'],
    ['Stage the frontend part of the SBOM input'],
    ['Hand over the package tree'],
    ['actions/upload-artifact'],
  ],
  package: [
    ['actions/checkout'],
    ['actions/setup-node'],
    ['Check what the build job hands over', 'bash'],
    ['actions/download-artifact'],
    ['Check and unpack the package tree', 'bash'],
    ['Check what the sign job hands over', 'bash', WHEN_SIGNED],
    ['actions/download-artifact', undefined, WHEN_SIGNED],
    ['Put the signed files over the package tree', undefined, WHEN_SIGNED],
    ['Stage dependency inventory for the SBOM'],
    ['Package release and checksum'],
    ['Generate SBOM'],
    ['Check the SBOM against what ships'],
    ['Check the signed files in the SBOM', undefined, WHEN_SIGNED],
    ['Give the checksum of the archive', 'bash'],
    ['actions/upload-artifact'],
  ],
  'attest-archive': [
    ['actions/download-artifact'],
    ['Verify the archive checksum before attesting'],
    ['Compare the archive with the one the job signed checked', 'bash'],
    ['Attest build provenance for the archive'],
    ['Attest the SBOM for the archive'],
    ['Collect the provenance bundle for offline verification'],
    ['actions/upload-artifact'],
  ],
  sign: SIGN_STEPS.map(([name, , shell]) => [name, shell, name === 'Clean up' ? 'always()' : undefined]),
  installer: [
    ['actions/checkout'],
    ['Check what the build job hands over', 'bash'],
    ['actions/download-artifact'],
    ['Extract the release archive', 'bash'],
    ['Check the signatures in the package', 'powershell'],
    ['Install Inno Setup', 'powershell'],
    ['Build installer', 'powershell'],
    ['Give the checksums of the list of files to sign and of the signer', 'powershell'],
    ['actions/upload-artifact'],
  ],
  signed: [
    ['actions/checkout'],
    ['Check what this job is given', 'powershell'],
    ['actions/download-artifact'],
    ['actions/download-artifact'],
    ['actions/download-artifact'],
    ['actions/download-artifact'],
    ['Check and unpack what was handed over', 'powershell'],
    ['Check the signatures in the signed package', 'powershell'],
    ['Check the signed package against the built one', 'powershell'],
    ['Put the signed uninstaller and Setup in their places', 'powershell'],
    ['Install Inno Setup', 'powershell'],
    ['Build installer', 'powershell'],
    ['Give the checksums of the archive and the installer', 'powershell'],
    ['Check the signed installer', 'powershell'],
    ['Write the checksum of the signed installer', 'powershell'],
    ['actions/upload-artifact'],
  ],
  'attest-installer': [
    ['actions/download-artifact'],
    ['Verify the installer checksum before attesting'],
    ['Compare the installer with the one the job signed checked', 'bash'],
    ['Attest build provenance for the installer'],
    ['Collect the provenance bundle for offline verification'],
    ['actions/upload-artifact'],
  ],
  'check-updater': [
    ['actions/checkout'],
    ['actions/download-artifact'],
    ['actions/download-artifact'],
    ['Check that the updater of 1.12.2 accepts the archive', 'powershell'],
  ],
  publish: [
    ['actions/download-artifact'],
    ['Check the files against the job outputs', 'bash'],
    ['Verify the attestations', 'bash', 'inputs.preview == false'],
    ['Publish completed release'],
  ],
};

test('every job: each step in its order, with its shell and condition, and none that may fail', () => {
  assert.deepEqual([...jobs.keys()].sort(), Object.keys(EVERY_STEP).sort());
  for (const [id, expected] of Object.entries(EVERY_STEP)) {
    const actual = jobs.get(id).steps;
    assert.deepEqual(
      actual.map((step) => [label(step), step.shell, step.if]),
      expected.map(([name, shell, when]) => [name, shell, when]),
      id,
    );
    for (const step of actual) assert.equal(step.continueOnError, undefined, `${id}: ${label(step)}`);
  }
});

// ---- the checks of the job signed ----

// Runs a step with a stand-in for one script and gives the parameters the script got. Paths below RUNNER_TEMP are given
// relative to it.
function calledWith(step, script, parameters, env = {}, arrange) {
  return inFolder((folder) => {
    const temp = path.join(folder, 'temp');
    const file = path.join(folder, ...script.split('/'));
    mkdirSync(path.dirname(file), { recursive: true });
    mkdirSync(temp);
    arrange?.(temp, folder);
    writeFileSync(
      file,
      [
        `param(${parameters.join(', ')})`,
        "$given = @($PSBoundParameters.GetEnumerator() | ForEach-Object { '{0}={1}' -f $_.Key, $_.Value }) + @($args | ForEach-Object { \"extra=$_\" })",
        "$given | Set-Content -Path (Join-Path $env:RUNNER_TEMP 'asked')",
      ].join('\n'),
    );
    const result = powershell(step, folder, { ...env, RUNNER_TEMP: temp });
    assert.equal(result.status, 0, result.stderr);
    const lines = readFileSync(path.join(temp, 'asked'), 'utf8').replace(/^\uFEFF/, '').trim().split(/\r?\n/);
    return Object.fromEntries(
      lines.map((line) => {
        const [name, ...rest] = line.split('=');
        const value = rest.join('=');
        const below = path.isAbsolute(value) ? path.relative(temp, value) : value;
        return [name, below.replaceAll('\\', '/')];
      }),
    );
  });
}

const madeUpUninstaller = (temp) => {
  mkdirSync(path.join(temp, 'unsigned-uninstaller'));
  writeFileSync(path.join(temp, 'unsigned-uninstaller', 'uninst-made-up.e32'), 'made-up');
};

test('signed: it takes the archive, the built tree, the uninstaller and the signed files of this run', () => {
  assert.deepEqual(
    jobs.get('signed').steps.filter((step) => usesAction(step, download)).map((step) => [step.with.name, step.with.path]),
    [
      ['package-archive', '${{ runner.temp }}/package-archive'],
      ['${{ needs.build.outputs.artifact }}', '${{ runner.temp }}/unsigned-package'],
      ['${{ needs.installer.outputs.artifact }}', '${{ runner.temp }}/unsigned-uninstaller'],
      ['${{ needs.sign.outputs.artifact }}', '${{ runner.temp }}/signed-files'],
    ],
  );
});

test('signed: another zip, package or uninstaller than the job outputs say, or an empty output, stops it', () => {
  const step = stepNamed('signed', 'Check and unpack what was handed over');
  assert.deepEqual(step.env, {
    TAR_SHA256: '${{ needs.build.outputs.tar-sha256 }}',
    UNINSTALLER_SHA256: '${{ needs.installer.outputs.uninstaller-sha256 }}',
    ZIP_SHA256: '${{ needs.package.outputs.zip-sha256 }}',
  });
  // The step names a folder with a backslash, which tar on Linux does not read as one.
  const tar = 'function tar { $given = @($args | ForEach-Object { "$_".Replace([string][char]92, "/") }); & (Get-Command tar -CommandType Application | Select-Object -First 1).Source @given }\n';
  const run = (change) =>
    inFolder((folder) => {
      const temp = path.join(folder, 'temp');
      const handed = path.join(temp, 'unsigned-package');
      const archive = path.join(temp, 'package-archive');
      for (const made of [handed, archive, path.join(temp, 'unsigned-uninstaller'), path.join(folder, 'tools', 'signing'), path.join(folder, 'built', 'app'), path.join(folder, 'signed', 'app')]) {
        mkdirSync(made, { recursive: true });
      }
      copyFileSync(path.join(ROOT, 'tools', 'signing', 'check-handed-over.ps1'), path.join(folder, 'tools', 'signing', 'check-handed-over.ps1'));
      writeFileSync(path.join(folder, 'built', 'app', 'a'), 'built');
      writeFileSync(path.join(folder, 'signed', 'app', 'a'), 'signed');
      execFileSync('tar', ['-cf', 'package.tar', '-C', 'built', 'app'], { cwd: folder });
      copyFileSync(path.join(folder, 'package.tar'), path.join(handed, 'unsigned-package.tar'));
      const zipped = powershell(
        { shell: 'pwsh', run: "Add-Type -AssemblyName System.IO.Compression.FileSystem\n[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $PWD 'signed'), (Join-Path $env:RUNNER_TEMP 'package-archive/SessionInsights-win-x64.zip'))" },
        folder,
        { RUNNER_TEMP: temp },
      );
      assert.equal(zipped.status, 0, zipped.stderr);
      const zip = path.join(archive, 'SessionInsights-win-x64.zip');
      const uninstaller = path.join(temp, 'unsigned-uninstaller', 'uninst-made-up.e32');
      writeFileSync(uninstaller, 'made-up uninstaller');
      const env = { TAR_SHA256: sha256(path.join(handed, 'unsigned-package.tar')), UNINSTALLER_SHA256: sha256(uninstaller), ZIP_SHA256: sha256(zip), RUNNER_TEMP: temp };
      change?.(env);
      const result = powershell({ ...step, run: tar + step.run }, folder, env);
      const content = (tree) => {
        const file = path.join(temp, tree, 'app', 'a');
        return existsSync(file) ? readFileSync(file, 'utf8') : undefined;
      };
      return { status: result.status, stderr: result.stderr, signed: content('setup-source'), built: content('built-package') };
    });
  const good = run();
  assert.equal(good.status, 0, good.stderr);
  assert.deepEqual([good.signed, good.built], ['signed', 'built']);
  for (const name of ['ZIP_SHA256', 'TAR_SHA256', 'UNINSTALLER_SHA256']) {
    for (const [what, value] of [['another', '0'.repeat(64)], ['an empty', '']]) {
      const result = run((env) => (env[name] = value));
      assert.notEqual(result.status, 0, `${what} ${name}`);
      assert.deepEqual([result.signed, result.built], [undefined, undefined], `${what} ${name}`);
    }
  }
});

test('signed: the signature check looks at the signed tree, as after signing', () => {
  const step = stepNamed('signed', 'Check the signatures in the signed package');
  assert.deepEqual(calledWith(step, 'tools/signing/check-package-signatures.ps1', ['[string] $Path', '[switch] $AfterSigning']), {
    Path: 'setup-source',
    AfterSigning: 'True',
  });
});

test('signed: the signed tree and uninstaller are compared with the built ones', () => {
  const step = stepNamed('signed', 'Check the signed package against the built one');
  const parameters = ['BuiltPath', 'SignedPath', 'BuiltUninstallerPath', 'SignedUninstallerPath'].map((name) => `[string] $${name}`);
  assert.deepEqual(calledWith(step, 'tools/signing/check-signed-package.ps1', parameters, {}, madeUpUninstaller), {
    BuiltPath: 'built-package',
    SignedPath: 'setup-source',
    BuiltUninstallerPath: 'unsigned-uninstaller/uninst-made-up.e32',
    SignedUninstallerPath: 'signed-files/uninstaller/uninst-made-up.e32',
  });
});

// The checks themselves have their own tests; these show that the workflow does not swallow their refusal (#847).
for (const [name, script] of [
  ['Check the signatures in the signed package', 'tools/signing/check-package-signatures.ps1'],
  ['Check the signed package against the built one', 'tools/signing/check-signed-package.ps1'],
]) {
  test(`signed: a refusal stops the step "${name}"`, () => {
    const step = stepNamed('signed', name);
    inFolder((folder) => {
      const temp = path.join(folder, 'temp');
      mkdirSync(path.join(folder, 'tools', 'signing'), { recursive: true });
      mkdirSync(temp);
      madeUpUninstaller(temp);
      writeFileSync(path.join(folder, ...script.split('/')), "throw 'made-up refusal'");
      const result = powershell(step, folder, { RUNNER_TEMP: temp });
      assert.notEqual(result.status, 0);
      assert.match(result.stderr, /made-up refusal/);
    });
  });
}

test('signed: the signed uninstaller and Setup of the job sign are the ones put in place', () => {
  const step = stepNamed('signed', 'Put the signed uninstaller and Setup in their places');
  inFolder((folder) => {
    const temp = path.join(folder, 'temp');
    for (const [under, name] of [['uninstaller', 'uninst-made-up.e32'], ['setup', 'SessionInsights-Setup.exe']]) {
      mkdirSync(path.join(temp, 'signed-files', under), { recursive: true });
      writeFileSync(path.join(temp, 'signed-files', under, name), `signed ${name}`);
    }
    const result = powershell(step, folder, { RUNNER_TEMP: temp });
    assert.equal(result.status, 0, result.stderr);
    assert.equal(readFileSync(path.join(temp, 'setup-uninstaller', 'uninst-made-up.e32'), 'utf8'), 'signed uninst-made-up.e32');
    assert.equal(readFileSync(path.join(temp, 'signed', 'SessionInsights-Setup.exe'), 'utf8'), 'signed SessionInsights-Setup.exe');
  });
});

test('signed: Setup is compiled with the signed uninstaller and compared with the tree the job sign used', () => {
  const step = stepNamed('signed', 'Build installer');
  assert.deepEqual(step.env, { FILE_TIME: '${{ needs.build.outputs.file-time }}' });
  const parameters = ['Mode', 'Time', 'AppVersion', 'CompareManifestPath'].map((name) => `[string] $${name}`);
  for (const [run, version] of [[STABLE, '1.2.3'], [SIGNED_PREVIEW, '1.2.3-preview']]) {
    assert.deepEqual(calledWith(step, 'scripts/installer/build-setup.ps1', parameters, run), {
      Mode: 'SignedUninstaller',
      Time: TIME,
      AppVersion: version,
      CompareManifestPath: 'signed-files/tree-manifest.txt',
    });
  }
});

test('signed: the checksums it gives are those of the archive of package and of the signed Setup', () => {
  const { outputs } = jobs.get('signed');
  assert.deepEqual(outputs, {
    'zip-sha256': '${{ steps.checksums.outputs.zip-sha256 }}',
    'setup-sha256': '${{ steps.checksums.outputs.setup-sha256 }}',
  });
  const step = stepNamed('signed', 'Give the checksums of the archive and the installer');
  assert.equal(step.id, 'checksums');
  const write = stepNamed('signed', 'Write the checksum of the signed installer');
  const zipFile = ['package-archive', 'SessionInsights-win-x64.zip'];
  const setupFile = ['signed', 'SessionInsights-Setup.exe'];
  const run = (missing) =>
    inFolder((folder) => {
      const temp = path.join(folder, 'temp');
      for (const file of [zipFile, setupFile, ['built', 'SessionInsights-Setup.exe']]) {
        mkdirSync(path.join(temp, file[0]), { recursive: true });
        if (file.join('/') !== missing) writeFileSync(path.join(temp, ...file), `made-up ${file.join('/')}`);
      }
      writeFileSync(path.join(temp, 'outputs'), '');
      const result = powershell(step, folder, { RUNNER_TEMP: temp, GITHUB_OUTPUT: path.join(temp, 'outputs') });
      if (result.status !== 0) return { status: result.status };
      const written = powershell(write, folder, { RUNNER_TEMP: temp });
      return {
        status: written.status,
        outputs: readOutputs(path.join(temp, 'outputs')),
        expected: { 'zip-sha256': sha256(path.join(temp, ...zipFile)), 'setup-sha256': sha256(path.join(temp, ...setupFile)) },
        checksum: readFileSync(`${path.join(temp, ...setupFile)}.sha256`, 'utf8'),
      };
    });
  const good = run();
  assert.equal(good.status, 0);
  assert.deepEqual(good.outputs, good.expected);
  assert.equal(good.checksum, `${good.expected['setup-sha256']}  SessionInsights-Setup.exe`);
  for (const file of [zipFile, setupFile]) assert.notEqual(run(file.join('/')).status, 0, `no ${file.join('/')}`);
});

test('signed: the signed Setup is checked against the built one and the certificate of the repository', () => {
  const step = stepNamed('signed', 'Check the signed installer');
  const parameters = ['BuiltPath', 'SignedPath', 'ExpectedThumbprint'].map((name) => `[string] $${name}`);
  const given = calledWith(step, 'tools/signing/check-signed-file.ps1', parameters, {}, (temp, folder) => {
    mkdirSync(path.join(folder, 'tools', 'signing'), { recursive: true });
    writeFileSync(path.join(folder, 'tools', 'signing', 'certificate-thumbprint.txt'), `${'A'.repeat(40)}\n`);
  });
  assert.deepEqual(given, {
    BuiltPath: 'built/SessionInsights-Setup.exe',
    SignedPath: 'signed/SessionInsights-Setup.exe',
    ExpectedThumbprint: 'A'.repeat(40),
  });
});

test('installer: the signature check looks at the extracted package, before signing', () => {
  const step = stepNamed('installer', 'Check the signatures in the package');
  assert.deepEqual(step.env, {});
  assert.deepEqual(calledWith(step, 'tools/signing/check-package-signatures.ps1', ['[string] $Path', '[switch] $AfterSigning']), {
    Path: 'release',
  });
});

// ---- the signed files in package and signed ----

const SIGNED_RUN = 'inputs.preview == false || inputs.sign_preview == true';

test('package: in a signed run the signed files go over the tree before anything is made of it', () => {
  const at = (what, match) => {
    const found = indexOf('package', match);
    assert.ok(found >= 0, `package has ${what}`);
    return found;
  };
  const named = (name) => at(name, (step) => step.name === name);
  const runs = (script) => at(script, (step) => (step.run ?? '').includes(script));
  const order = [
    named('Check and unpack the package tree'),
    runs('overlay-signed-files.mjs'),
    named('Stage dependency inventory for the SBOM'),
    named('Package release and checksum'),
    named('Generate SBOM'),
    named('Check the SBOM against what ships'),
    runs('check-signed-sbom.mjs'),
    at('the step archive', (step) => step.id === 'archive'),
    at('the upload', (step) => usesAction(step, upload)),
  ];
  assert.deepEqual(order, [...order].sort((a, b) => a - b));
  const steps = jobs.get('package').steps;
  const overlay = steps[runs('overlay-signed-files.mjs')];
  assert.equal(overlay.run, 'node tools/signing/overlay-signed-files.mjs tools/signing/unsigned-files.json signed-files/package release');
  const sbom = steps[runs('check-signed-sbom.mjs')];
  assert.equal(sbom.run, 'node tools/signing/check-signed-sbom.mjs SessionInsights-win-x64.spdx.json tools/signing/unsigned-files.json release');
  const taken = steps[at('the download of the signed files', (step) => step.with.path === 'signed-files')];
  assert.equal(taken.with.name, '${{ needs.sign.outputs.artifact }}');
  for (const step of [overlay, sbom, taken]) assert.equal(step.if, SIGNED_RUN);
});

test('package: an empty name of the signed files stops it before the download', () => {
  const step = stepNamed('package', 'Check what the sign job hands over');
  assert.equal(step.if, SIGNED_RUN);
  assert.equal(step.shell, 'bash');
  assert.deepEqual(step.env, { SIGNED_ARTIFACT: '${{ needs.sign.outputs.artifact }}' });
  assert.ok(indexOf('package', (one) => one.name === step.name) < indexOf('package', (one) => one.with.path === 'signed-files'));
  inFolder((folder) => {
    assert.equal(bash(step.run, folder, { SIGNED_ARTIFACT: 'signed-files-1' }).status, 0);
    assert.notEqual(bash(step.run, folder, { SIGNED_ARTIFACT: '' }).status, 0);
  });
});

test('signed: an empty name or checksum of an earlier job stops it', () => {
  const step = stepNamed('signed', 'Check what this job is given');
  assert.equal(step.shell, 'powershell');
  assert.ok(indexOf('signed', (one) => one.name === step.name) < indexOf('signed', (one) => usesAction(one, download)));
  const given = Object.entries(step.env).map(([name, value]) => [name, /^\$\{\{ needs\.([\w.-]+) \}\}$/.exec(value)?.[1]]);
  const outputs = given.map(([, output]) => output);
  for (const output of [
    'build.outputs.artifact',
    'build.outputs.tar-sha256',
    'build.outputs.file-time',
    'installer.outputs.artifact',
    'installer.outputs.uninstaller-sha256',
    'sign.outputs.artifact',
    'package.outputs.zip-sha256',
  ]) {
    assert.ok(outputs.includes(output), output);
  }
  const good = Object.fromEntries(given.map(([name]) => [name, 'given']));
  inFolder((folder) => {
    assert.equal(powershell(step, folder, good).status, 0);
    for (const name of Object.keys(good)) assert.notEqual(powershell(step, folder, { ...good, [name]: '' }).status, 0, name);
  });
});

test('package gives the checksum of the archive after the SBOM is checked and before the upload', () => {
  const { outputs } = jobs.get('package');
  assert.equal(outputs['zip-sha256'], '${{ steps.archive.outputs.zip-sha256 }}');
  const step = stepWhere('package', 'with the id archive', (one) => one.id === 'archive');
  assert.equal(step.shell, 'bash');
  const at = indexOf('package', (one) => one.id === 'archive');
  assert.ok(at > indexOf('package', (one) => one.name === 'Check the SBOM against what ships'));
  assert.ok(at < indexOf('package', (one) => usesAction(one, 'actions/upload-artifact')));
  inFolder((folder) => {
    writeFileSync(path.join(folder, 'SessionInsights-win-x64.zip'), 'made-up archive');
    const result = bash(step.run, folder, { GITHUB_OUTPUT: 'outputs' });
    assert.equal(result.status, 0, result.stderr);
    assert.deepEqual(readOutputs(path.join(folder, 'outputs')), { 'zip-sha256': sha256(path.join(folder, 'SessionInsights-win-x64.zip')) });
  });
});

test('publish stops on another archive than the job package built, before it touches the release', () => {
  const step = stepNamed('publish', 'Check the files against the job outputs');
  assert.equal(step.shell, 'bash');
  assert.equal(step.if, undefined);
  assert.equal(step.continueOnError, undefined);
  assert.deepEqual(step.env, {
    ZIP_SHA256: '${{ needs.package.outputs.zip-sha256 }}',
    SETUP_SHA256: '${{ needs.signed.outputs.setup-sha256 }}',
  });
  const at = indexOf('publish', (one) => one.name === step.name);
  assert.ok(at > indexOf('publish', (one) => usesAction(one, 'actions/download-artifact')));
  assert.ok(at < indexOf('publish', (one) => one.name === 'Publish completed release'));

  inFolder((folder) => {
    const zip = path.join(folder, 'SessionInsights-win-x64.zip');
    writeFileSync(zip, 'made-up archive');
    for (const file of PREVIEW_FILES.filter((one) => one !== 'SessionInsights-win-x64.zip')) writeFileSync(path.join(folder, file), file);
    const good = sha256(zip);
    const run = (value) => bash(step.run, folder, { ZIP_SHA256: value, SETUP_SHA256: '', PREVIEW: 'true', SIGN_PREVIEW: 'false' });
    assert.equal(run(good).status, 0, run(good).stderr);
    for (const [what, value] of [['another hash', '0'.repeat(64)], ['an empty output', ''], ['a short value', good.slice(1)]]) {
      const result = run(value);
      assert.equal(result.status, 1, what);
      assert.match(result.stdout, /::error::SessionInsights-win-x64\.zip .*nothing was published/, what);
    }
  });
  inFolder((folder) => {
    assert.equal(bash(step.run, folder, { ZIP_SHA256: '0'.repeat(64) }).status, 1, 'a missing archive');
  });
});

// ---- attesting and checking the updater ----

// Each attest job: the one file it attests, the artifact that holds it, the output of signed it compares it with.
const ATTESTED = {
  'attest-archive': ['SessionInsights-win-x64.zip', 'package-archive', 'zip-sha256', 'ZIP_SHA256', 'package-provenance'],
  'attest-installer': ['SessionInsights-Setup.exe', 'package-installer', 'setup-sha256', 'SETUP_SHA256', 'package-installer-provenance'],
};
const attests = (step) => step.uses?.startsWith('actions/attest') ?? false;

test('attest: each job attests its one file and downloads only the artifact that holds it', () => {
  for (const [id, [file, artifact]] of Object.entries(ATTESTED)) {
    const { steps } = jobs.get(id);
    const subjects = steps.filter(attests).map((step) => step.with['subject-path']);
    assert.ok(subjects.length > 0, id);
    for (const subject of subjects) assert.equal(subject, file, id);
    assert.deepEqual(steps.filter((step) => usesAction(step, download)).map((step) => step.with), [{ name: artifact }], id);
  }
});

test('attest: the published bundle is that of the provenance step, never that of the SBOM step', () => {
  for (const [id, [file, , , , bundle]] of Object.entries(ATTESTED)) {
    const { steps } = jobs.get(id);
    const provenance = stepWhere(id, 'that attests the provenance', (step) => usesAction(step, 'actions/attest-build-provenance'));
    assert.equal(provenance.id, id);
    for (const step of steps.filter((one) => usesAction(one, 'actions/attest-sbom'))) assert.equal(step.id, undefined);
    const copy = stepNamed(id, 'Collect the provenance bundle for offline verification');
    assert.equal(copy.run, `cp "\${{ steps.${id}.outputs.bundle-path }}" ${file}.sigstore.json`);
    assert.equal(steps.map((step) => step.run ?? '').join('\n').match(/bundle-path/g).length, 1, id);
    assert.equal(uploadOf(id, bundle).with.path, `${file}.sigstore.json`);
  }
});

test('attest: another file than signed checked, or no checksum from it, stops the job before it attests', () => {
  for (const [id, [file, , output, variable]] of Object.entries(ATTESTED)) {
    const { steps } = jobs.get(id);
    const step = stepWhere(id, 'that is given the checksum of signed', (one) => Object.hasOwn(one.env, variable));
    assert.deepEqual(step.env, { [variable]: `\${{ needs.signed.outputs.${output} }}` });
    assert.equal(step.shell, 'bash');
    for (const one of steps) {
      assert.equal(one.if, undefined, label(one));
      assert.equal(one.continueOnError, undefined, label(one));
    }
    assert.ok(steps.indexOf(step) > steps.findIndex((one) => usesAction(one, download)), id);
    assert.ok(steps.indexOf(step) < steps.findIndex(attests), id);
    inFolder((folder) => {
      writeFileSync(path.join(folder, file), 'made-up file');
      const good = sha256(path.join(folder, file));
      const run = (value) => bash(step.run, folder, { [variable]: value });
      assert.equal(run(good).status, 0, run(good).stderr);
      for (const [what, value] of [['another hash', '0'.repeat(64)], ['an empty output', ''], ['a short value', good.slice(1)]]) {
        const result = run(value);
        assert.equal(result.status, 1, `${id}: ${what}`);
        assert.match(result.stdout, new RegExp(`::error::${file.replaceAll('.', '\\.')} .*not attested`), `${id}: ${what}`);
      }
    });
    inFolder((folder) => {
      assert.equal(bash(step.run, folder, { [variable]: '0'.repeat(64) }).status, 1, `${id}: a missing file`);
    });
  }
});

// A job whose `if` calls no status function runs only when every job before it has succeeded, so a skipped or failed
// signed leaves these jobs out.
test('attest and check-updater: none runs after a job that was skipped or failed', () => {
  for (const id of [...Object.keys(ATTESTED), 'check-updater']) {
    const job = jobs.get(id);
    assert.ok(job, `the job ${id} exists`);
    assert.equal(job.if, 'inputs.preview == false', id);
  }
});

test('check-updater: the old updater rules get the final archive, its checksum and its bundle, without a login', () => {
  const job = jobs.get('check-updater');
  assert.ok(job, 'the job check-updater exists');
  assert.equal(job.timeout, '20');
  assert.equal(job.environment, undefined);
  assert.deepEqual(job.permissions, { contents: 'read' });
  for (const step of job.steps) {
    assert.deepEqual(step.env, {}, label(step));
    assert.equal(step.if, undefined, label(step));
    assert.equal(step.continueOnError, undefined, label(step));
  }
  const folder = '${{ runner.temp }}/release-files';
  assert.deepEqual(job.steps.filter((step) => usesAction(step, download)).map((step) => step.with), [
    { name: 'package-archive', path: folder },
    { name: 'package-provenance', path: folder },
  ]);
  const step = stepNamed('check-updater', 'Check that the updater of 1.12.2 accepts the archive');
  assert.equal(step.shell, 'powershell');
  const parameters = ['ArchivePath', 'ChecksumPath', 'BundlePath', 'Tag', 'Commit'];
  const { temp, asked } = inFolder((root) => {
    const work = path.join(root, 'temp');
    mkdirSync(path.join(root, 'tools', 'signing'), { recursive: true });
    mkdirSync(work);
    writeFileSync(
      path.join(root, 'tools', 'signing', 'check-old-updater.ps1'),
      [
        `param(${parameters.map((name) => `[string] $${name}`).join(', ')})`,
        `@(${parameters.map((name) => `$${name}`).join(', ')}) | Set-Content -Path (Join-Path $env:RUNNER_TEMP 'asked')`,
      ].join('\n'),
    );
    const result = powershell(step, root, { RUNNER_TEMP: work, RELEASE_TAG: 'v1.2.3', GITHUB_SHA: 'a'.repeat(40) });
    assert.equal(result.status, 0, result.stderr);
    return { temp: work, asked: readFileSync(path.join(work, 'asked'), 'utf8').replace(/^\uFEFF/, '').trim().split(/\r?\n/) };
  });
  const relative = (value) => path.relative(temp, value).replaceAll('\\', '/');
  assert.deepEqual([...asked.slice(0, 3).map(relative), ...asked.slice(3)], [
    'release-files/SessionInsights-win-x64.zip',
    'release-files/SessionInsights-win-x64.zip.sha256',
    'release-files/SessionInsights-win-x64.zip.sigstore.json',
    'v1.2.3',
    'a'.repeat(40),
  ]);
});

// ---- publish ----

const PREVIEW_FILES = ['SessionInsights-win-x64.zip', 'SessionInsights-win-x64.zip.sha256', 'SessionInsights-Setup.exe', 'SessionInsights-Setup.exe.sha256'];
const STABLE_FILES = [...PREVIEW_FILES, 'SessionInsights-win-x64.zip.sigstore.json', 'SessionInsights-win-x64.spdx.json', 'SessionInsights-Setup.exe.sigstore.json'];
const COMMIT = 'a'.repeat(40);
const digestOf = (text) => `sha256:${createHash('sha256').update(text).digest('hex')}`;
// What each made-up file holds: its own name, and a checksum file the line for the file beside it.
const contentOf = (name) =>
  name.endsWith('.sha256') ? `${digestOf(name.slice(0, -7)).slice(7)}  ${name.slice(0, -7)}\n` : name;

// The lines that the draft check asks `gh` for: one for each release with the tag, then one for each of its files.
const assetLine = (name, { state = 'uploaded', digest = digestOf(contentOf(name)) } = {}) => `asset ${state} ${digest} ${name}`;
const draftWith = (lines, draft = true) => [`release ${draft}`, ...lines].join('\n');
const goodDraft = () => draftWith(STABLE_FILES.map((name) => assetLine(name)));
const changed = (name, how) => draftWith(STABLE_FILES.map((one) => assetLine(one, one === name ? how : {})));

// Stand-ins: `gh` records each call and answers from the values and files of the run, `sleep` does not wait, and `jq`,
// which only the steps of a preview use, answers whether the preview draft exists.
const STAND_INS = `
gh() {
  printf '%s\\n' "\${*//$'\\n'/ }" >> calls
  case "$1 $2" in
    'attestation verify')
      if [[ "$*" == *--predicate-type* ]]; then [[ -z "$REFUSE_SBOM" ]]; return; fi
      [[ "$3" != "$REFUSE_PROVENANCE" ]]; return ;;
    'pr view') echo '{}' ;;
    'release view') if [[ "$*" == *'--jq .isDraft'* ]]; then echo true; else echo true; fi ;;
    'api --paginate')
      [[ -z "$FAIL_LIST" ]] || return 1
      if [[ "$*" == *--jq* ]]; then
        looks=$(($(cat looks 2>/dev/null || echo 0) + 1))
        echo "$looks" > looks
        if [[ -f "listing-$looks" ]]; then cat "listing-$looks"; else cat listing; fi
      fi ;;
    'api repos/'*) echo "$TAGGED"; [[ -z "$FAIL_TAG" ]] ;;
  esac
}
sleep() { :; }
jq() { cat > /dev/null; [[ "$*" != *'any('* ]] || [[ -n "$HAS_DRAFT" ]]; }
`;

// Runs the steps of publish after the download, in their order and each with its own shell, up to the first that fails.
function publish({ run = STABLE, missing = [], outputs = {}, listings = [goodDraft()], env = {} } = {}) {
  const preview = run.PREVIEW === 'true';
  return inFolder((folder) => {
    for (const file of STABLE_FILES) {
      if (!missing.includes(file)) writeFileSync(path.join(folder, file), contentOf(file));
    }
    listings.forEach((lines, at) => writeFileSync(path.join(folder, at === listings.length - 1 ? 'listing' : `listing-${at + 1}`), `${lines}\n`));
    const given = {
      ZIP_SHA256: digestOf('SessionInsights-win-x64.zip').slice(7),
      SETUP_SHA256: run === ORDINARY ? '' : digestOf('SessionInsights-Setup.exe').slice(7),
      ...outputs,
    };
    const all = {
      GH_REPO: 'owner/repo',
      RELEASE_TAG: run.RELEASE_TAG,
      RELEASE_REF: 'b'.repeat(40),
      PREVIEW: run.PREVIEW,
      SIGN_PREVIEW: run.SIGN_PREVIEW,
      PR_NUMBER: '7',
      GITHUB_SHA: COMMIT,
      TAGGED: COMMIT,
      HAS_DRAFT: '1',
      REFUSE_SBOM: '',
      REFUSE_PROVENANCE: '',
      FAIL_LIST: '',
      FAIL_TAG: '',
      ...given,
      ...env,
    };
    let status = 0;
    let output = '';
    for (const step of jobs.get('publish').steps.filter((one) => one.run)) {
      assert.ok([undefined, 'inputs.preview == false'].includes(step.if), label(step));
      if (step.if && preview) continue;
      const result = (step.shell === 'bash' ? bash : bashByDefault)(`${STAND_INS}\n${step.run}`, folder, all);
      output += result.stdout + result.stderr;
      status = result.status;
      if (status !== 0) break;
    }
    const calls = path.join(folder, 'calls');
    return { status, output, calls: existsSync(calls) ? readFileSync(calls, 'utf8').trim().split('\n') : [] };
  });
}

const callsOf = (result, start) => result.calls.filter((call) => call.startsWith(start));
const uploaded = (result) => callsOf(result, 'release upload').length > 0;
const published = (result) => callsOf(result, 'release edit').length > 0;
const looks = (result) => callsOf(result, 'api --paginate').filter((call) => call.includes('--jq')).length;
const FLAGS = `--repo owner/repo --signer-workflow owner/repo/.github/workflows/package-release.yml --source-ref refs/heads/main --source-digest ${COMMIT} --deny-self-hosted-runners`;

test('publish: the step that publishes has no shell of its own, so these tests run it without pipefail as GitHub does', () => {
  assert.equal(stepNamed('publish', 'Publish completed release').shell, undefined);
  const verify = stepNamed('publish', 'Verify the attestations');
  assert.equal(verify.if, 'inputs.preview == false');
  assert.equal(verify.shell, 'bash');
  assert.deepEqual(verify.env, { GH_TOKEN: '${{ github.token }}' });
});

test('publish: a stable release is verified, uploaded, compared and published, with the tag read directly before', () => {
  const result = publish();
  assert.equal(result.status, 0, result.output);
  assert.deepEqual(result.calls.slice(0, 3), [
    `attestation verify SessionInsights-win-x64.zip --bundle SessionInsights-win-x64.zip.sigstore.json ${FLAGS}`,
    `attestation verify SessionInsights-Setup.exe --bundle SessionInsights-Setup.exe.sigstore.json ${FLAGS}`,
    `attestation verify SessionInsights-win-x64.zip ${FLAGS} --predicate-type https://spdx.dev/Document/v2.3`,
  ]);
  const at = result.calls.findIndex((call) => call.startsWith('release edit'));
  assert.equal(result.calls[at - 1], 'api repos/owner/repo/commits/tags/v1.2.3 --jq .sha');
  assert.match(result.calls[at - 2], /^api --paginate repos\/owner\/repo\/releases --jq /);
  assert.equal(result.calls[at + 1], 'release verify v1.2.3');
});

test('publish: a missing file stops it before any call of gh', () => {
  for (const [run, files] of [[STABLE, STABLE_FILES], [ORDINARY, PREVIEW_FILES], [SIGNED_PREVIEW, PREVIEW_FILES]]) {
    for (const file of files) {
      const result = publish({ run, missing: [file] });
      assert.notEqual(result.status, 0, file);
      assert.deepEqual(result.calls, [], file);
      assert.match(result.output, /::error::.*(expire|kept).*sign|::error::.*nothing was published/i, file);
    }
  }
});

test('publish: another installer than signed checked stops it, and no checksum is right only in an ordinary preview', () => {
  const good = digestOf('SessionInsights-Setup.exe').slice(7);
  for (const run of [STABLE, SIGNED_PREVIEW]) {
    for (const value of ['', '0'.repeat(64), good.slice(1)]) {
      const result = publish({ run, outputs: { SETUP_SHA256: value } });
      assert.notEqual(result.status, 0, `${run.RELEASE_TAG} '${value}'`);
      assert.deepEqual(result.calls, []);
      assert.match(result.output, /::error::SessionInsights-Setup\.exe .*nothing was published/);
    }
  }
  assert.equal(publish({ run: ORDINARY }).status, 0);
  assert.notEqual(publish({ run: ORDINARY, outputs: { SETUP_SHA256: '0'.repeat(64) } }).status, 0);
});

test('publish: a refused or missing attestation stops it before anything is uploaded', () => {
  for (const [what, env] of [
    ['the provenance of the archive', { REFUSE_PROVENANCE: 'SessionInsights-win-x64.zip' }],
    ['the provenance of the installer', { REFUSE_PROVENANCE: 'SessionInsights-Setup.exe' }],
    ['the SBOM attestation', { REFUSE_SBOM: '1' }],
  ]) {
    const result = publish({ env });
    assert.notEqual(result.status, 0, what);
    assert.ok(!uploaded(result) && !published(result), what);
    assert.match(result.output, /::error::.*nothing was published/, what);
    if (env.REFUSE_SBOM) assert.equal(result.calls.filter((call) => call.includes('--predicate-type')).length, 5);
  }
});

test('publish: a draft with another content than the seven checked files is not published', () => {
  const zip = 'SessionInsights-win-x64.zip';
  const sum = 'SessionInsights-Setup.exe.sha256';
  const files = STABLE_FILES.map((name) => assetLine(name));
  for (const [what, listing, times] of [
    ['an extra file', draftWith([...files, assetLine('extra.exe')]), 1],
    ['another archive', changed(zip, { digest: digestOf('other') }), 1],
    ['another checksum file', changed(sum, { digest: digestOf('other') }), 1],
    ['no longer a draft', draftWith(files, false), 1],
    ['two releases with the tag', `${draftWith(files)}\n${draftWith([])}`, 1],
    ['no release with the tag', '', 1],
    ['a missing file', draftWith(files.slice(1)), 6],
    ['a file that did not arrive', changed(zip, { state: 'starter', digest: 'null' }), 6],
    ['a digest that stays away', changed(zip, { digest: 'null' }), 6],
  ]) {
    const result = publish({ listings: [listing] });
    assert.notEqual(result.status, 0, what);
    assert.ok(uploaded(result) && !published(result), what);
    assert.equal(looks(result), times, what);
    assert.match(result.output, /::error::.*nothing was published/, what);
  }
});

test('publish: a digest that comes a moment later does not stop it', () => {
  const late = changed('SessionInsights-Setup.exe', { digest: 'null' });
  const result = publish({ listings: [late, goodDraft()] });
  assert.equal(result.status, 0, result.output);
  assert.equal(looks(result), 2);
  assert.ok(published(result));
});

test('publish: a failed read of gh or a moved tag stops it before publishing', () => {
  for (const [what, env] of [
    ['the list of releases', { FAIL_LIST: '1' }],
    ['the tag', { FAIL_TAG: '1' }],
    ['a moved tag', { TAGGED: 'c'.repeat(40) }],
  ]) {
    const result = publish({ env });
    assert.notEqual(result.status, 0, what);
    assert.ok(!published(result), what);
  }
});

test('publish: a preview makes the calls of gh that it made before', () => {
  const view = (tag) => [
    'pr view 7 --json state,headRefOid',
    'api --paginate repos/owner/repo/releases',
    `release view ${tag} --json isDraft --jq .isDraft`,
    `release upload ${tag} --clobber ${PREVIEW_FILES.join(' ')}`,
  ];
  for (const run of [ORDINARY, SIGNED_PREVIEW]) {
    const result = publish({ run });
    assert.equal(result.status, 0, result.output);
    assert.deepEqual(result.calls.slice(0, 4), view(run.RELEASE_TAG));
    assert.equal(result.calls.length, 5);
    assert.match(result.calls[4], new RegExp(`^release view ${run.RELEASE_TAG.replaceAll('.', '\\.')} --json isDraft,assets --jq `));
    const fresh = publish({ run, env: { HAS_DRAFT: '' } });
    assert.ok(fresh.calls[2].startsWith(`release create ${run.RELEASE_TAG} `));
    assert.equal(fresh.calls.length, 6);
  }
});
