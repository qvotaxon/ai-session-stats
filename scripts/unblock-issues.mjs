// Entry point of the issue-unblock workflow. No AI: it reads the native "blocked by" relations and sets
// status labels as CONTRIBUTING.md "After a merge" describes. Input comes through the environment only.
//
//   REPOSITORY    owner/name (required)
//   ISSUE_NUMBER  the issue that was closed or reopened; empty on a manual run (then every open agent-ready issue)
//   EVENT_ACTION  the issue event's action; only "reopened" lets the run add status:blocked
//   DRY_RUN       "true" reports what would change and writes nothing
//   GH_TOKEN      read by the GitHub CLI

import { ghApi, unblock } from './issue-dependencies.mjs';

const repository = process.env.REPOSITORY ?? '';
if (!/^[\w.-]+\/[\w.-]+$/.test(repository)) throw new Error('REPOSITORY must be owner/name');
const issueNumber = process.env.ISSUE_NUMBER ?? '';
if (issueNumber !== '' && !/^\d+$/.test(issueNumber)) throw new Error('ISSUE_NUMBER must be a number');

await unblock({
  api: ghApi(repository),
  repository,
  owner: repository.split('/')[0],
  issueNumber: issueNumber === '' ? undefined : Number(issueNumber),
  reopened: process.env.EVENT_ACTION === 'reopened',
  dryRun: process.env.DRY_RUN === 'true',
  log: (line) => console.log(line),
});
