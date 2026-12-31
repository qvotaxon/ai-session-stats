// Entry point of the issue-unblock workflow. No AI: it reads the native "blocked by" relations and sets
// status labels as CONTRIBUTING.md "After a merge" describes. Input comes through the environment only.
//
//   REPOSITORY     owner/name (required)
//   ISSUE_NUMBER   the issue that was closed or reopened; empty on a manual run (then every open agent-ready issue)
//   EVENT_ACTION   the issue event's action; only "reopened" lets the run add status:blocked
//   EVENT_NAME     the workflow's event; "workflow_dispatch" is a manual run, anything else an issue event
//   INPUT_DRY_RUN  the manual run's dry_run input; the run is dry only when it is "true"
//   VAR_DRY_RUN    the repository variable ISSUE_UNBLOCK_DRY_RUN; an event run is live only when it is exactly "false"
//   GH_TOKEN       read by the GitHub CLI
//
// A dry run reports what would change (log and job step summary) and writes nothing.

import { appendFileSync, realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { ghApi, unblock } from './issue-dependencies.mjs';

// A manual run keeps its input: dry only when dry_run is "true". Any other run (an issue event) is dry until the
// repository variable ISSUE_UNBLOCK_DRY_RUN is the exact string "false"; unset, empty or any other value is dry.
export function resolveDryRun({ eventName, inputDryRun, varDryRun }) {
  if (eventName === 'workflow_dispatch') return inputDryRun === 'true';
  return varDryRun !== 'false';
}

// The sentence a dry run reports, so a reader of the summary knows why nothing was written.
export function dryRunReason(eventName) {
  return eventName === 'workflow_dispatch'
    ? 'manual run with dry_run set to true'
    : 'issue event run and the repository variable ISSUE_UNBLOCK_DRY_RUN is not exactly "false"';
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const repository = process.env.REPOSITORY ?? '';
  if (!/^[\w.-]+\/[\w.-]+$/.test(repository)) throw new Error('REPOSITORY must be owner/name');
  const issueNumber = process.env.ISSUE_NUMBER ?? '';
  if (issueNumber !== '' && !/^\d+$/.test(issueNumber)) throw new Error('ISSUE_NUMBER must be a number');

  const eventName = process.env.EVENT_NAME;
  const dryRun = resolveDryRun({ eventName, inputDryRun: process.env.INPUT_DRY_RUN, varDryRun: process.env.VAR_DRY_RUN });
  const lines = [];
  if (dryRun) lines.push(`Dry run, nothing was written: ${dryRunReason(eventName)}.`);
  for (const line of lines) console.log(line);

  await unblock({
    api: ghApi(repository),
    repository,
    owner: repository.split('/')[0],
    issueNumber: issueNumber === '' ? undefined : Number(issueNumber),
    reopened: process.env.EVENT_ACTION === 'reopened',
    dryRun,
    log: (line) => {
      lines.push(line);
      console.log(line);
    },
  });

  if (dryRun && process.env.GITHUB_STEP_SUMMARY) {
    appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Issue unblock (dry run)\n\n${lines.map((line) => `- ${line}`).join('\n')}\n`);
  }
}
