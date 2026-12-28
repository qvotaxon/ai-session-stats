// Issue 821. The jobs of package-release.yml: what each needs, takes and gives, when publish runs, which commit is
// checked out, and what stops a job. The workflow is read without a YAML parser, as ci-changes.test.mjs reads ci.yml.
// The `run` text of the steps that can stop a job is run in bash, with made-up files and a stand-in for `gh`.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

const text = readFileSync(new URL('../../.github/workflows/package-release.yml', import.meta.url), 'utf8').replace(/\r\n/g, '\n');

// ---- reading the workflow ----

const isComment = (line) => /^\s*#/.test(line);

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
    uses: keys.get('uses')?.value.split(' ')[0],
    run: textOf(keys.get('run'), 10),
    if: keys.get('if')?.value,
    continueOnError: keys.get('continue-on-error')?.value,
    env: mapOf(keys.get('env'), 10),
    with: mapOf(keys.get('with'), 10),
    withKeys: [...keysAt(keys.get('with')?.lines ?? [], 10).keys()],
  };
}

function needsOf(value) {
  if (!value) return [];
  return value.startsWith('[') ? value.slice(1, -1).split(',').map((name) => name.trim()) : [value];
}

function readJobs() {
  const lines = text.split('\n');
  const jobs = new Map();
  let body;
  for (const line of lines.slice(lines.indexOf('jobs:') + 1)) {
    const header = /^ {2}([\w-]+):$/.exec(line);
    if (header) {
      body = [];
      jobs.set(header[1], body);
    } else {
      body?.push(line);
    }
  }
  return new Map(
    [...jobs].map(([id, jobLines]) => {
      const keys = keysAt(jobLines, 4);
      const steps = [];
      let step;
      for (const line of (keys.get('steps')?.lines ?? [])) {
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
          needs: needsOf(keys.get('needs')?.value),
          if: keys.get('if')?.value,
          environment: keys.get('environment')?.value,
          permissions: mapOf(keys.get('permissions'), 6),
          outputs: mapOf(keys.get('outputs'), 6),
          continueOnError: keys.get('continue-on-error')?.value,
          steps: steps.map(readStep),
        },
      ];
    }),
  );
}

const jobs = readJobs();
const action = (step, name) => step.uses?.startsWith(`${name}@`);
const uploads = (job) => job.steps.filter((step) => action(step, 'actions/upload-artifact'));
const downloads = (job) => job.steps.filter((step) => action(step, 'actions/download-artifact'));

// ---- the jobs ----

const PUBLISH_IF =
  "${{ !cancelled() && needs.installer.result == 'success' && needs.package.result == 'success' && (inputs.sign_preview != true || needs.signed.result == 'success') && (inputs.preview == true || (needs.attest-archive.result == 'success' && needs.attest-installer.result == 'success' && needs.check-updater.result == 'success')) }}";
const PUBLISH_ENVIRONMENT = "${{ inputs.preview == true && 'release' || 'publish-stable' }}";
const STABLE_ONLY = 'inputs.preview == false';
const HANDOVER = 'unsigned-package-${{ github.run_attempt }}';
const TAKEN = '${{ needs.build.outputs.artifact }}';
const INSTALLER = "${{ (inputs.preview == true && inputs.sign_preview != true) && 'package-installer' || format('unsigned-uninstaller-{0}', github.run_attempt) }}";
const SIGNED_RUN = 'inputs.preview == false || inputs.sign_preview == true';
const PACKAGE_IF =
  "${{ !cancelled() && needs.build.result == 'success' && ((inputs.preview == true && inputs.sign_preview != true) || needs.sign.result == 'success') }}";
const UNINSTALLER = '${{ needs.installer.outputs.artifact }}';
const SIGNED_FILES = '${{ needs.sign.outputs.artifact }}';
const READ = { contents: 'read' };
const ATTEST = { contents: 'read', 'id-token': 'write', attestations: 'write' };

const job = (needs, condition, takes, gives, permissions = READ, environment = undefined) => ({
  needs,
  if: condition,
  takes,
  gives,
  permissions,
  environment,
});

const EXPECTED = {
  'build-app': job([], undefined, [], ['app-exe']),
  build: job(['build-app'], undefined, ['app-exe'], [HANDOVER]),
  package: job(['build', 'sign'], PACKAGE_IF, [TAKEN, SIGNED_FILES], ['package-archive']),
  'attest-archive': job(['signed'], STABLE_ONLY, ['package-archive'], ['package-provenance'], ATTEST),
  sign: job(
    ['build', 'installer'],
    SIGNED_RUN,
    [TAKEN, UNINSTALLER],
    ['signing-keys-${{ github.run_attempt }}', 'signed-files-${{ github.run_attempt }}'],
    READ,
    'signing',
  ),
  installer: job(['build'], undefined, [TAKEN], [INSTALLER]),
  signed: job(['build', 'installer', 'sign', 'package'], SIGNED_RUN, ['package-archive', TAKEN, UNINSTALLER, SIGNED_FILES], ['package-installer']),
  'attest-installer': job(['signed'], STABLE_ONLY, ['package-installer'], ['package-installer-provenance'], ATTEST),
  'check-updater': job(['package', 'attest-archive'], STABLE_ONLY, ['package-archive', 'package-provenance'], []),
  publish: job(
    ['installer', 'package', 'signed', 'attest-archive', 'attest-installer', 'check-updater'],
    PUBLISH_IF,
    ['pattern package-*'],
    [],
    { contents: 'write', 'pull-requests': 'read', attestations: 'read' },
    PUBLISH_ENVIRONMENT,
  ),
};

test('package-release.yml: the jobs stand in this order', () => {
  assert.deepEqual([...jobs.keys()], Object.keys(EXPECTED));
});

for (const [id, expected] of Object.entries(EXPECTED)) {
  test(`package-release.yml: needs, condition, artifacts, permissions and environment of ${id}`, () => {
    const actual = jobs.get(id);
    assert.ok(actual, `the job ${id} exists`);
    assert.deepEqual(
      {
        needs: actual.needs,
        if: actual.if,
        takes: downloads(actual).map((step) => (step.with.name ? step.with.name : `pattern ${step.with.pattern}`)),
        gives: uploads(actual).map((step) => step.with.name),
        permissions: actual.permissions,
        environment: actual.environment,
      },
      expected,
    );
    assert.equal(actual.continueOnError, undefined);
  });
}

test('package-release.yml: package installs no package', () => {
  const runs = jobs.get('package').steps.map((step) => step.run ?? '').join('\n');
  assert.doesNotMatch(runs, /\b(pnpm|npm|yarn|apt-get|apt|choco|winget|pip)\s+(install|add|ci|exec|dlx|i)\b|\bnpx\s|dotnet (restore|tool)/);
  assert.ok(!jobs.get('package').steps.some((step) => action(step, 'pnpm/action-setup') || action(step, 'actions/setup-dotnet')));
});

// ---- when publish runs ----

const RESULTS = ['success', 'failure', 'skipped', 'cancelled'];

function publishRuns(results, preview, cancelled = false, signPreview = false) {
  const code = jobs
    .get('publish')
    .if.replace(/^\$\{\{\s*|\s*\}\}$/g, '')
    .replace(/cancelled\(\)/g, 'cancelled')
    .replace(/needs\.([\w-]+)\.result/g, "results['$1']")
    .replace(/inputs\.sign_preview/g, 'signPreview')
    .replace(/inputs\.preview/g, 'preview')
    .replace(/([!=])=/g, '$1==');
  return new Function('results', 'preview', 'cancelled', 'signPreview', `return (${code});`)(results, preview, cancelled, signPreview);
}

test('publish runs only when everything it needs has succeeded', () => {
  const { needs } = jobs.get('publish');
  const combinations = needs.reduce((all, name) => all.flatMap((one) => RESULTS.map((result) => ({ ...one, [name]: result }))), [{}]);
  assert.equal(combinations.length, RESULTS.length ** needs.length);
  for (const results of combinations) {
    const built = results.installer === 'success' && results.package === 'success';
    const attested = ['attest-archive', 'attest-installer', 'check-updater'].every((name) => results[name] === 'success');
    assert.equal(publishRuns(results, false), built && attested, `stable ${JSON.stringify(results)}`);
    assert.equal(publishRuns(results, true), built, `preview ${JSON.stringify(results)}`);
    assert.equal(publishRuns(results, true, false, true), built && results.signed === 'success', `signed preview ${JSON.stringify(results)}`);
    assert.equal(publishRuns(results, false, true), false);
    assert.equal(publishRuns(results, true, true), false);
    assert.equal(publishRuns(results, true, true, true), false);
  }
});

// ---- artifact names ----

test('artifact names: a repeated job replaces its own artifact, and the handed-over tree is read by its job output', () => {
  assert.equal(jobs.get('build').outputs.artifact, HANDOVER);
  for (const [id, { steps }] of jobs) {
    for (const step of steps.filter((one) => action(one, 'actions/upload-artifact'))) {
      const { name } = step.with;
      if (name.includes('github.run_attempt')) {
        assert.ok(!name.startsWith('package-'), `${name}: publish would download every attempt`);
      } else {
        assert.equal(step.with.overwrite, 'true', `${id} uploads ${name} without overwrite`);
        assert.ok(step.withKeys.indexOf('overwrite') > step.withKeys.indexOf('path'), `${id}: overwrite stands after the paths`);
      }
    }
    for (const step of steps.filter((one) => action(one, 'actions/download-artifact'))) {
      assert.doesNotMatch(step.with.name ?? step.with.pattern, /run_attempt/, `${id} takes a name from its own attempt`);
    }
  }
});

// ---- the commit that is checked out ----

const REF = '${{ inputs.preview == true && inputs.ref || github.sha }}';

test('every checkout has the expected ref', () => {
  const found = [...jobs].flatMap(([id, { steps }]) =>
    steps.filter((step) => /^actions\/checkout@/i.test(step.uses ?? '')).map((step) => ({ ...step, job: id })),
  );
  // Counted in the raw text too, so a checkout that the reading above misses fails here.
  const written = text.split('\n').filter((line) => !isComment(line) && /actions\/checkout@/i.test(line));
  assert.equal(found.length, written.length);
  assert.ok(found.length > 0);
  for (const step of found) {
    // sign takes the commit of the run also in a signed preview, so that a branch cannot choose what runs next to the login.
    assert.equal(step.with.ref, step.job === 'sign' ? '${{ github.sha }}' : REF, step.job);
    assert.equal(step.with.repository, undefined);
  }
  // No step gets other files of the repository in another way.
  const runs = [...jobs.values()].flatMap(({ steps }) => steps.map((step) => step.run ?? '')).join('\n');
  assert.doesNotMatch(runs, /\bgit\s+(-C\s+\S+\s+)?(checkout|switch|clone|fetch|pull|reset|restore|worktree|archive)\b|\bgh\s+(repo\s+clone|pr\s+checkout)\b/);
  assert.doesNotMatch(runs, /\/(tarball|zipball)\b|\/archive\/|\/contents\//);
});

// ---- running the steps ----

// On Windows, `bash` on the path can be the one of WSL, so the one of Git is named.
const BASH =
  process.platform === 'win32'
    ? path.resolve(execFileSync('git', ['--exec-path'], { encoding: 'utf8' }).trim(), '../../../bin/bash.exe')
    : 'bash';

function inFolder(body) {
  const folder = mkdtempSync(path.join(tmpdir(), 'package-jobs-'));
  try {
    return body(folder);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

// As GitHub runs a step with `shell: bash`.
const bash = (script, cwd, env) =>
  spawnSync(BASH, ['--noprofile', '--norc', '-eo', 'pipefail', '-c', script], { cwd, env: { ...process.env, ...env }, encoding: 'utf8' });

const stepNamed = (id, name) => {
  const step = jobs.get(id).steps.find((one) => one.name === name);
  assert.ok(step, `${id} has the step ${name}`);
  assert.equal(step.if, id === 'build-app' ? STABLE_ONLY : undefined);
  assert.equal(step.continueOnError, undefined);
  return step;
};

// The env of a step, with each job output of build replaced by the value given here.
const envOf = (step, outputs) =>
  Object.fromEntries(
    Object.entries(step.env).map(([name, value]) => {
      const output = /^\$\{\{ needs\.build\.outputs\.([\w-]+) \}\}$/.exec(value);
      assert.ok(output, `${name} comes from a job output of build`);
      return [name, outputs[output[1]]];
    }),
  );

const sha256 = (file) => createHash('sha256').update(readFileSync(file)).digest('hex');

// The files that build hands over, each with the job output that holds its checksum.
const HANDED_OVER = {
  'unsigned-package.tar': 'tar-sha256',
  'bundle-pnpm-lock.yaml': 'lockfile-sha256',
  'bundled-packages.json': 'list-sha256',
};

// The files as the job build hands them over, made with its own step.
function handOver(folder) {
  const step = jobs.get('build').steps.find((one) => one.name === 'Hand over the package tree');
  assert.ok(step, 'build hands over the tree');
  const made = bash(
    'mkdir -p release/app release/scripts release/tools sbom-source/frontend temp && echo app > release/app/a && echo s > release/scripts/b && echo t > release/tools/c && echo lock > sbom-source/frontend/pnpm-lock.yaml && echo "[]" > temp/bundled-packages.json',
    folder,
  );
  assert.equal(made.status, 0, made.stderr);
  const run = bash(step.run, folder, { RUNNER_TEMP: 'temp', GITHUB_OUTPUT: 'outputs' });
  assert.equal(run.status, 0, run.stderr);
  rmSync(path.join(folder, 'release'), { recursive: true });
  rmSync(path.join(folder, 'sbom-source'), { recursive: true });
  rmSync(path.join(folder, 'temp', 'bundled-packages.json'));
  const given = Object.fromEntries(readFileSync(path.join(folder, 'outputs'), 'utf8').trim().split('\n').map((line) => line.split('=')));
  return { artifact: 'unsigned-package-1', ...given };
}

test('build hands over the tree as its last work, with the checksum of each file as a job output', () => {
  const { steps, outputs } = jobs.get('build');
  assert.deepEqual(steps.slice(-2).map((step) => step.name ?? step.uses.split('@')[0]), ['Hand over the package tree', 'actions/upload-artifact']);
  assert.equal(steps.at(-1).with.path, Object.keys(HANDED_OVER).join('\n'));
  for (const output of Object.values(HANDED_OVER)) {
    assert.equal(outputs[output], `\${{ steps.hand-over.outputs.${output} }}`);
  }
  inFolder((folder) => {
    const given = handOver(folder);
    for (const [file, output] of Object.entries(HANDED_OVER)) assert.equal(given[output], sha256(path.join(folder, file)));
  });
});

test('release-sbom.mjs stage runs only in a job that has installed the frontend packages', () => {
  const stages = /release-sbom\.mjs['"]?\s+stage\b/;
  const found = [...jobs].flatMap(([id, { steps }]) =>
    steps.flatMap((step, at) => (stages.test(step.run ?? '') ? [{ id, steps, at }] : [])),
  );
  // Counted in the raw text too, so a call that the reading above misses fails here.
  assert.equal(found.length, text.split('\n').filter((line) => !isComment(line) && stages.test(line)).length);
  assert.ok(found.length > 0);
  for (const { id, steps, at } of found) {
    const before = steps.slice(0, at);
    assert.ok(before.some((step) => /^\s*pnpm install --frozen-lockfile\b/m.test(step.run ?? '') && !step.if), `${id} installs the frontend packages first`);
  }
});

const CHECK = 'Check what the build job hands over';
const UNPACK = { package: 'Check and unpack the package tree', installer: 'Extract the release archive' };

for (const id of ['package', 'installer']) {
  test(`${id}: a missing name or checksum stops the job before the download`, () => {
    const { steps } = jobs.get(id);
    const check = stepNamed(id, CHECK);
    assert.ok(steps.indexOf(check) < steps.indexOf(downloads(jobs.get(id))[0]));
    const good = { artifact: 'unsigned-package-1', 'tar-sha256': 'a'.repeat(64), 'lockfile-sha256': 'b'.repeat(64), 'list-sha256': 'c'.repeat(64) };
    inFolder((folder) => {
      assert.equal(bash(check.run, folder, envOf(check, good)).status, 0);
      for (const name of Object.keys(check.env)) {
        const output = /outputs\.([\w-]+)/.exec(check.env[name])[1];
        assert.notEqual(bash(check.run, folder, envOf(check, { ...good, [output]: '' })).status, 0, `empty ${output}`);
      }
    });
  });

  test(`${id}: another file than the job output says, or an empty output, stops the job`, () => {
    const step = stepNamed(id, UNPACK[id]);
    const checked = id === 'package' ? Object.keys(HANDED_OVER) : ['unsigned-package.tar'];
    // Where the lines that follow in package expect the two SBOM inputs.
    const placed = [['sbom-source', 'frontend', 'pnpm-lock.yaml'], ['temp', 'bundled-packages.json']];
    const run = (change) =>
      inFolder((folder) => {
        const outputs = handOver(folder);
        change?.(folder, outputs);
        const result = bash(step.run, folder, { RUNNER_TEMP: 'temp', ...envOf(step, outputs) });
        const inputs = placed.filter((parts) => existsSync(path.join(folder, ...parts))).length;
        return { ...result, unpacked: existsSync(path.join(folder, 'release', 'app', 'a')), inputs };
      });

    const good = run();
    assert.equal(good.status, 0, good.stderr);
    assert.ok(good.unpacked);
    assert.equal(good.inputs, id === 'package' ? placed.length : 0);

    for (const file of checked) {
      const other = run((folder) => writeFileSync(path.join(folder, file), 'other'));
      assert.notEqual(other.status, 0, `another ${file}`);
      assert.ok(!other.unpacked);
      const output = HANDED_OVER[file];
      const empty = run((folder, outputs) => (outputs[output] = ''));
      assert.notEqual(empty.status, 0, `empty ${output}`);
      assert.ok(!empty.unpacked);
    }
  });
}

test('the first job checks the release tag', () => {
  const [first] = jobs.get('build-app').steps;
  const step = stepNamed('build-app', 'Check that the tag is the commit of this run');
  assert.equal(first, step, 'the check is the first step of the first job');
  assert.deepEqual(step.env, { GH_TOKEN: '${{ github.token }}' });
  const commit = 'a'.repeat(40);
  const run = (gh) =>
    inFolder(
      (folder) =>
        bash(`gh() { echo "$*" > asked; ${gh}; }\n${step.run}\necho passed > passed`, folder, {
          GH_REPO: 'owner/repo',
          RELEASE_TAG: 'v1.2.3',
          GITHUB_SHA: commit,
        }).status === 0 &&
        existsSync(path.join(folder, 'passed')) &&
        readFileSync(path.join(folder, 'asked'), 'utf8').trim() === 'api repos/owner/repo/commits/tags/v1.2.3 --jq .sha',
    );
  assert.ok(run(`echo ${commit}`), 'the expected answer');
  assert.ok(!run(`echo ${'b'.repeat(40)}`), 'another answer');
  assert.ok(!run('true'), 'no answer');
  assert.ok(!run(`echo ${commit}; return 1`), 'a failed read');
});
