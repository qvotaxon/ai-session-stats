// Entry point of the Issue claim cleanup workflow (ADR-0018, issue #483). No AI. When the owner closes an issue that
// carries status:in-progress, this removes that one label from that one issue, through the per-issue routine of the
// weekly housekeeping sweep (removeClaimIfClosed in issue-housekeeping.mjs): the same re-read, the same checks, the same
// one-label DELETE. It reads the issue number, state, author login, label names and event types and times, never a
// title or a body. Input comes through the environment only.
//
//   REPOSITORY     owner/name (required)
//   REPO_OWNER     the repository owner; only this author's issues are touched (required)
//   ISSUE_NUMBER   the closed issue, digits only (required)
//   EVENT_NAME     the workflow's event; "workflow_dispatch" is a manual run, anything else an issue event
//   INPUT_DRY_RUN  the manual run's dry_run input; the run is live only when it is exactly "false"
//   VAR_DRY_RUN    the repository variable ISSUE_CLAIM_CLEANUP_DRY_RUN; an event run is live only when it is exactly "false"
//   GH_TOKEN       read by the GitHub CLI
//
// An event run saw the label in the closed event's payload, so it reads no events. A manual run reads them and leaves a
// label that was added after the issue's last close (held). A dry run writes nothing.

import { appendFileSync, realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { claimApi, removeClaimIfClosed, resolveDryRun } from './issue-housekeeping.mjs';

const LABEL = 'status:in-progress';

// The line for one outcome of removeClaimIfClosed, and whether it is a failure of this run.
function describe(result) {
  switch (result.outcome) {
    case 'removed': return { line: `#${result.number}: removed ${LABEL}`, failed: false };
    case 'would-remove': return { line: `#${result.number}: would remove ${LABEL}`, failed: false };
    case 'already-absent': return { line: `#${result.number}: already absent`, failed: false };
    case 'held': return { line: `#${result.number}: held (the label was added after the issue was last closed)`, failed: false };
    case 'skipped': return result.reason === 'label absent'
      ? { line: `#${result.number}: no change (label absent)`, failed: false }
      : { line: `#${result.number}: skipped (${result.reason})`, failed: false };
    case 'rate-limited': return { line: `#${result.number}: rate-limited`, failed: true };
    default: return { line: `#${result.number}: failed (${result.class ?? 'unknown'})`, failed: true };
  }
}

// Returns { exitCode }. 2: the input is not usable and no call was made. 1: a read or the removal failed. Otherwise 0,
// including a label that is already gone.
export function cleanup({ env, api, log, writeSummary = () => {} }) {
  const owner = env.REPO_OWNER ?? '';
  const raw = env.ISSUE_NUMBER ?? '';
  if (!/^\d+$/.test(raw) || owner === '') {
    log('ISSUE_NUMBER must be digits only and REPO_OWNER must be set');
    return { exitCode: 2 };
  }
  const number = Number(raw);
  const manual = env.EVENT_NAME === 'workflow_dispatch';
  const dryRun = resolveDryRun({ eventName: env.EVENT_NAME, inputDryRun: env.INPUT_DRY_RUN, varDryRun: env.VAR_DRY_RUN });
  const mode = !dryRun ? 'live'
    : manual ? 'dry because the input dry_run is not false'
      : 'dry because the variable ISSUE_CLAIM_CLEANUP_DRY_RUN is not exactly false';
  const result = removeClaimIfClosed({ api, number, owner, dryRun, seenBeforeClose: !manual });
  const { line, failed } = describe(result);
  const out = [`## Claim cleanup (${mode})`, '', line];
  for (const text of out) log(text);
  if (failed) log(`::error::claim cleanup of #${number} did not finish (${result.outcome})`);
  writeSummary(out.join('\n'));
  return { exitCode: failed ? 1 : 0 };
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const repository = process.env.REPOSITORY ?? '';
  if (!/^[\w.-]+\/[\w.-]+$/.test(repository)) throw new Error('REPOSITORY must be owner/name');
  const summaryPath = process.env.GITHUB_STEP_SUMMARY;
  const { exitCode } = cleanup({
    env: process.env,
    api: claimApi(repository),
    log: console.log,
    writeSummary: (text) => { if (summaryPath) appendFileSync(summaryPath, `${text}\n`); },
  });
  process.exitCode = exitCode;
}
