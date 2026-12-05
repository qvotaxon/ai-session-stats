// One-off migration: gives every open issue's "Depends on" line a matching native "blocked by" relation.
// It never edits an issue body, and it only reads issues authored by the repository owner.
//
//   node scripts/migrate-issue-dependencies.mjs <owner/name>            dry run (default): reports, writes nothing
//   node scripts/migrate-issue-dependencies.mjs <owner/name> --apply    creates the missing relations
//
// GH_TOKEN (or a logged-in gh) is read by the GitHub CLI. References to another repository are reported and
// skipped: the documentation does not say whether a dependency may cross repositories. A failed write does
// not stop the run; the totals line says how many failed and the exit code is then 1.

import { ghApi, planMigration, runMigration } from './issue-dependencies.mjs';

const [repository, ...flags] = process.argv.slice(2);
if (!/^[\w.-]+\/[\w.-]+$/.test(repository ?? '')) throw new Error('usage: migrate-issue-dependencies.mjs <owner/name> [--apply]');
const apply = flags.includes('--apply');
if (flags.some((f) => f !== '--apply')) throw new Error('unknown flag');

const api = ghApi(repository);
const issues = await api.listOpenIssues(repository.split('/')[0]);
const report = await planMigration({ api, repository, issues });
const totals = await runMigration({ api, report, apply, log: (line) => console.log(line) });
if (totals.failed > 0) process.exitCode = 1;
