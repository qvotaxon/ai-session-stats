// Issue 824. What the release workflow must keep to before and after signing: no cache, GitHub's own runners, pinned
// attest actions in one file, one way to build Setup, and a publish job that reads the archive the package job built.
// The `run` text of a step is run with made-up files.

import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';

import { ROOT, bash, inFolder, isComment, readOutputs, readText, readWorkflow, sha256 } from './read-workflow.mjs';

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

// The step with a stand-in for build-setup.ps1 that records what it is given. Windows PowerShell on Windows, as the step
// asks for; PowerShell 7 where there is no other.
function buildInstaller(env, { fails = false } = {}) {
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
        "$built = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP 'built')",
        "[IO.File]::WriteAllText((Join-Path $built 'SessionInsights-Setup.exe'), 'made-up setup')",
        "[IO.File]::WriteAllText((Join-Path $built 'tree-manifest.txt'), 'manifest')",
      ].join('\n'),
    );
    writeFileSync(path.join(folder, 'step.ps1'), `$ErrorActionPreference = 'Stop'\n${step.run}\n`);
    const own = { ...process.env, ...env, RUNNER_TEMP: temp };
    // A Windows PowerShell started from PowerShell 7 would inherit its module folders.
    if (process.platform === 'win32') delete own.PSModulePath;
    const shell = process.platform === 'win32' ? 'powershell' : 'pwsh';
    const result = spawnSync(shell, ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', 'step.ps1'], {
      cwd: folder,
      env: own,
      encoding: 'utf8',
    });
    const output = path.join(temp, 'installer-output');
    const read = (file) => (existsSync(file) ? readFileSync(file) : undefined);
    return {
      status: result.status,
      stderr: result.stderr,
      asked: read(path.join(temp, 'asked'))?.toString().trim(),
      files: existsSync(output) ? readdirSync(output).sort() : [],
      checksum: read(path.join(output, 'SessionInsights-Setup.exe.sha256')),
      hash: existsSync(path.join(output, 'SessionInsights-Setup.exe')) ? sha256(path.join(output, 'SessionInsights-Setup.exe')) : undefined,
    };
  });
}

test('installer compiles with the shared script, in every run without a signature', () => {
  const step = stepNamed('installer', 'Build installer');
  assert.equal(step.shell, 'powershell');
  assert.equal(step.if, undefined);
  assert.deepEqual(step.env, { FILE_TIME: '${{ needs.build.outputs.file-time }}' });
  const time = '2026-01-02T03:04:05+01:00';
  // A preview's unique number is only in the tag; Setup gets X.Y.Z-preview.
  for (const [tag, preview, version] of [['v1.2.3', 'false', '1.2.3'], ['v1.2.3-preview.45', 'true', '1.2.3-preview']]) {
    const built = buildInstaller({ RELEASE_TAG: tag, PREVIEW: preview, FILE_TIME: time });
    assert.equal(built.status, 0, built.stderr);
    // The package tree is at its place before the compile.
    assert.equal(built.asked, `Unsigned|${time}|${version}|True`, tag);
    assert.deepEqual(built.files, ['SessionInsights-Setup.exe', 'SessionInsights-Setup.exe.sha256']);
    // One line, without a line end or a byte order mark.
    assert.equal(built.checksum.toString('latin1'), `${built.hash}  SessionInsights-Setup.exe`);
  }
});

test('installer gives no file when the compile fails', () => {
  const built = buildInstaller({ RELEASE_TAG: 'v1.2.3', PREVIEW: 'false', FILE_TIME: '2026-01-02T03:04:05+01:00' }, { fails: true });
  assert.notEqual(built.status, 0);
  assert.deepEqual(built.files, []);
});

test('installer uploads that folder, under the names it had', () => {
  const upload = stepWhere('installer', 'that uploads', (step) => usesAction(step, 'actions/upload-artifact'));
  assert.equal(upload.with.path, '${{ runner.temp }}/installer-output');
  assert.equal(upload.with.name, "${{ inputs.preview == true && 'package-installer' || 'unsigned-installer' }}");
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
  assert.deepEqual(step.env, { ZIP_SHA256: '${{ needs.package.outputs.zip-sha256 }}' });
  const at = indexOf('publish', (one) => one.name === step.name);
  assert.ok(at > indexOf('publish', (one) => usesAction(one, 'actions/download-artifact')));
  assert.ok(at < indexOf('publish', (one) => one.name === 'Publish completed release'));

  inFolder((folder) => {
    const zip = path.join(folder, 'SessionInsights-win-x64.zip');
    writeFileSync(zip, 'made-up archive');
    const good = sha256(zip);
    const run = (value) => bash(step.run, folder, { ZIP_SHA256: value });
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
