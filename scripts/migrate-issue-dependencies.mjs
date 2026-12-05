// One-off migration: gives every open issue's "Depends on" line a matching native "blocked by" relation.
// It never edits an issue body, and it only reads issues authored by the repository owner.
//
//   node scripts/migrate-issue-dependencies.mjs <owner/name>            dry run (default): reports, writes nothing
//   node scripts/migrate-issue-dependencies.mjs <owner/name> --apply    creates the missing relations
//
// GH_TOKEN (or a logged-in gh) is read by the GitHub CLI. References to another repository are reported and
// skipped: the documentation does not say whether a dependency may cross repositories.

import { ghApi, planMigration } from './issue-dependencies.mjs';

const [repository, ...flags] = process.argv.slice(2);
if (!/^[\w.-]+\/[\w.-]+$/.test(repository ?? '')) throw new Error('usage: migrate-issue-dependencies.mjs <owner/name> [--apply]');
const apply = flags.includes('--apply');
if (flags.some((f) => f !== '--apply')) throw new Error('unknown flag');

const api = ghApi(repository);
const issues = await api.listOpenIssues(repository.split('/')[0]);
const report = await planMigration({ api, repository, issues });

let created = 0;
for (const entry of report) {
  for (const ref of entry.present) console.log(`#${entry.number}: ${ref} already a native blocker`);
  for (const skipped of entry.skipped) console.log(`#${entry.number}: ${skipped.ref} skipped (${skipped.reason})`);
  for (const add of entry.add) {
    console.log(`#${entry.number}: ${apply ? 'blocked by' : 'would add blocked by'} ${add.ref}`);
    if (apply) {
      await api.addBlockedBy(entry.number, add.id);
      created += 1;
    }
  }
}
console.log(`${apply ? 'created' : 'dry run, would create'} ${apply ? created : report.reduce((n, e) => n + e.add.length, 0)} relation(s)`);
