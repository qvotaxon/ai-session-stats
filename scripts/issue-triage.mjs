// Deterministic half of the issue triage workflow (ADR-0018, issue #245).
//
// The workflow `.github/workflows/issue-triage.md` runs three commands from this file:
//
//   collect  Before the agent (job `prepare`, read-only). Lists the owner's open issues, finds the ones that miss a
//            `type:`, `area:`, `priority:` or `effort:` label in a family the owner has not changed by hand, and builds
//            the prompt data. The agent runs only when there is such an issue. Writes the report for the weekly run.
//   apply    After the agent (custom safe-output job). Reads again the issues that `collect` listed (candidates.json),
//            re-checks every request of the agent against the gates below, and writes labels before comments. It counts
//            the rejected requests and fails when all of them were rejected, unless every one was for an issue that was a
//            candidate and stopped being eligible during the run (closed, label gone) with valid labels: that ends green.
//            A request for an open candidate in which every label is invalid (wrong family, not an existing label, never
//            assignable) is rejected, not neutral; a request with some valid labels is applied and lists the invalid ones.
//            It closes nothing: duplicates belong to the weekly housekeeping workflow (ADR-0018 gives each closure class one workflow).
//   project  After `apply` (own job, the only one that holds the Project token). Adds the owner's open issues to the
//            backlog Project and fills Priority and Effort where the field is empty. It never writes Status: the
//            Project's built-in automations own it (issue #294). No agent output is an input: the values come from
//            the issue's labels. Both passes of a run share MAX_PROJECT_WRITES (the second reads the first's project.json).
//
// Gates (ADR-0018, "Enforcement"):
//   1  every target is an open issue authored by the repository owner (epics get no label triage);
//   2  (closures: not used by this workflow)
//   3  no label change touches a label the owner changed by hand (gateFromEvents);
//   4  Project writes set only Priority and Effort, only where the field is empty, never Status (planProjectFields);
//   5  every Project write goes to the backlog Project, built from the owner and a fixed number and checked against
//      the URL the API returns (backlogProjectUrl). The agent never names a Project: it has no Project output.
// The detection verdict must be exactly "success" before `apply` writes anything.
//
// Untrusted text (issue titles, bodies, labels, agent output) never reaches a shell: `gh` is started with an
// argument array, and GraphQL values are passed as variables.

import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const MARKER = 'Filed by issue-management workflow';
export const TRIAGE_TYPE = 'issue_triage_decide';
// The only clean threat-detection verdict of gh-aw v1.2.2 is "success" (conclude_threat_detection.sh and
// parse_threat_detection_results.cjs set success, warning, failure or skipped). Anything else blocks every write.
export const CLEAN_DETECTION = 'success';
// ADR-0018 has an open TODO: the login that the Actions token writes labels as is not confirmed. So the gate never
// looks for that login. A label event by the owner is a change by hand; a label event by anyone else, whatever the
// login, or by nobody, counts as a workflow write. That fails closed: a wrong guess about the login can only hold
// more, never overwrite an owner change.

const FAMILIES = ['type', 'area', 'priority', 'effort'];
const SINGLE_VALUED = new Set(['type', 'priority', 'effort']);
const NEVER_ASSIGN = new Set(['type:epic']);
const PROJECT_FIELDS = new Set(['Priority', 'Effort']);
// The agent may call the custom safe-output job once per candidate: `max` of that job in the workflow equals this.
export const MAX_CANDIDATES = 15;
// One budget per run for Project writes (adds and field fills, a failed attempt counts), shared by the two sync passes
// of a run: the `project` job spends first, the custom safe-output job spends what is left. The same number as the
// sync cap of the planning workflow (MAX_PROJECT_WRITES in scripts/issue-planning.mjs).
export const MAX_PROJECT_WRITES = 49;
const MAX_BODY_CHARS = 3000;
const MAX_AREA_LABELS = 3;
const MAX_PROMPT_CHARS = 200_000;

export const familyOf = (name) => /^(type|area|priority|effort):/.exec(String(name ?? ''))?.[1] ?? null;

export function resolveDryRun({ eventName, inputDryRun, varDryRun }) {
  if (eventName === 'workflow_dispatch') return inputDryRun !== 'false';
  return varDryRun === 'false' ? false : true;
}

const sameLogin = (a, b) => String(a ?? '').toLowerCase() === String(b ?? '').toLowerCase();
const isOwnerOpenIssue = (issue, owner) => issue.state === 'open' && !issue.isPullRequest && sameLogin(issue.author, owner);

export const eligibleForProject = (issue, owner) => isOwnerOpenIssue(issue, owner);
export const eligibleForTriage = (issue, owner) => isOwnerOpenIssue(issue, owner) && !issue.labels.includes('type:epic');

// Gate 3. events: { event, actor, label, at } for labeled and unlabeled, per label family.
//
// In plain words:
//  - A label that was ever removed (by anyone) is never added again.
//  - A family is held, and gets no write, only when the owner added or removed a label in it AFTER something other
//    than the owner (the workflow, under any login, or an unknown actor) had written in that family. A change by the
//    owner before any such write (for example a label swapped when the issue was filed) holds nothing, so the
//    workflow may still fill or correct that family.
//  - A write by anyone but the owner (including the workflow's own removal during a correction) holds nothing, but
//    it is recorded in `written`, and a family that has been written in is never corrected again.
export function gateFromEvents(events, owner) {
  const sorted = [...events].sort((a, b) => String(a.at).localeCompare(String(b.at)));
  const removed = new Set();
  const held = new Set();
  const written = new Set();
  for (const event of sorted) {
    if (event.event === 'unlabeled') removed.add(event.label);
    const family = familyOf(event.label);
    if (!family) continue;
    const byOwner = event.actor != null && sameLogin(event.actor, owner);
    if (!byOwner) written.add(family);
    else if (written.has(family)) held.add(family);
  }
  return { removed, held, written };
}

export function selectCandidates({ issues, gates, owner, limit }) {
  const all = [];
  for (const issue of issues) {
    if (!eligibleForTriage(issue, owner)) continue;
    const gate = gates[issue.number] ?? { removed: new Set(), held: new Set(), written: new Set() };
    const missing = FAMILIES.filter((family) => !gate.held.has(family) && !issue.labels.some((label) => familyOf(label) === family));
    if (missing.length === 0) continue;
    all.push({
      number: issue.number,
      title: issue.title,
      body: issue.body ?? '',
      labels: issue.labels,
      missing,
      held: [...gate.held],
      removed: [...gate.removed],
      written: [...gate.written],
    });
  }
  return { candidates: all.slice(0, limit), remaining: Math.max(0, all.length - limit) };
}

export function sanitizeText(text, max = 2000) {
  return String(text ?? '')
    .replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, '')
    .replace(/@/g, '@​')
    .replace(/</g, '&lt;')
    .replace(/\b(close[sd]?|fix(?:es|ed)?|resolve[sd]?)\s+(#\d+)/gi, '$1 `$2`')
    .slice(0, max)
    .trim();
}

const asNumber = (value) => (/^#?\d{1,7}$/.test(String(value ?? '').trim()) ? Number(String(value).trim().replace('#', '')) : null);
const words = (value) => [...new Set(String(value ?? '').split(',').map((part) => part.trim()).filter(Boolean))];

// The labels the agent may name: the existing ones of the four families, never type:epic.
export function allowedLabels(catalogue) {
  return new Set(catalogue.map((label) => label.name).filter((name) => familyOf(name) && !NEVER_ASSIGN.has(name)));
}

// The label names a request asks for, per family.
const requestedLabels = (request) => [
  ['type', words(request.type_label).slice(0, 1)],
  ['priority', words(request.priority_label).slice(0, 1)],
  ['effort', words(request.effort_label).slice(0, 1)],
  ['area', words(request.area_labels).slice(0, MAX_AREA_LABELS)],
];

// A label the agent may name for a family: an existing one of that family, never type:epic.
const isNameableLabel = (family, name, allowed) => familyOf(name) === family && !NEVER_ASSIGN.has(name) && allowed.has(name);

// Plans the label writes for one candidate from one agent request. Pure: nothing here talks to GitHub.
export function planLabels({ candidate, request, allowed }) {
  const adds = [];
  const removes = [];
  const rejected = [];
  let correction = null;
  const held = new Set(candidate.held ?? []);
  const removedByHand = new Set(candidate.removed ?? []);
  const written = new Set(candidate.written ?? []);
  const requests = requestedLabels(request);
  for (const [family, names] of requests) {
    const current = candidate.labels.filter((label) => familyOf(label) === family);
    for (const name of names) {
      if (!isNameableLabel(family, name, allowed)) rejected.push(`${name}: not an existing ${family}: label`);
      else if (held.has(family)) rejected.push(`${name}: the ${family}: family was changed by hand`);
      else if (removedByHand.has(name)) rejected.push(`${name}: it was removed by hand`);
      else if (current.includes(name)) continue;
      else if (current.length === 0) adds.push(name);
      else if (!SINGLE_VALUED.has(family)) rejected.push(`${name}: the issue already has an ${family}: label`);
      else if (current.length > 1) rejected.push(`${name}: the issue has several ${family}: labels`);
      else if (written.has(family)) rejected.push(`${name}: the workflow already wrote in the ${family}: family`);
      else if (correction) rejected.push(`${name}: one correction per issue`);
      else {
        const reason = sanitizeText(request.correction_reason, 500);
        if (!reason) {
          rejected.push(`${name}: a correction needs a reason`);
        } else {
          correction = { family, old: current[0], next: name, reason };
          adds.push(name);
          removes.push(current[0]);
        }
      }
    }
  }
  return { adds, removes, correction, rejected };
}

const correctionComment = (correction, runUrl) =>
  `${MARKER}\n\nChanged the ${correction.family}: label from \`${correction.old}\` to \`${correction.next}\`.\n\nWhy: ${correction.reason}` +
  (runUrl ? `\n\n[Workflow run](${runUrl})` : '');

// True when the issue already carries this workflow's comment about the same correction (no repeated comments).
export function hasCorrectionComment(comments, correction) {
  return comments.some(
    (comment) =>
      String(comment.body ?? '').startsWith(MARKER) &&
      String(comment.body).includes(`\`${correction.old}\``) &&
      String(comment.body).includes(`\`${correction.next}\``),
  );
}

const NO_LONGER_ELIGIBLE = 'no longer an open issue of the owner that needs triage: it changed since the run listed its candidates';

// Pure: decides what to do with the agent's requests. One entry per request, in order.
// `earlier`: the numbers that were candidates when the run prepared. One of them missing from `candidates` stopped
// being eligible during the run (closed, label gone), which is no error of the agent: the rejection is marked `neutral`.
export function decideTriage({ items, candidates, allowed, dryRun, detection, runUrl = '', earlier = [] }) {
  const verdict = String(detection ?? '').trim();
  if (verdict !== CLEAN_DETECTION) {
    const reason = `threat detection verdict is "${verdict || 'missing'}", not "${CLEAN_DETECTION}"`;
    return items.map((item) => ({ issue: asNumber(item.issue), status: 'rejected', reason }));
  }
  const byNumber = new Map(candidates.map((candidate) => [candidate.number, candidate]));
  const seen = new Set();
  return items.map((item) => {
    const number = asNumber(item.issue);
    if (number !== null && seen.has(number)) return { issue: number, status: 'rejected', reason: 'a second request for the same issue' };
    if (number !== null) seen.add(number);
    const candidate = number === null ? undefined : byNumber.get(number);
    const validLabels = requestedLabels(item).every(([family, names]) => names.every((name) => isNameableLabel(family, name, allowed)));
    if (!candidate && earlier.includes(number) && validLabels) return { issue: number, status: 'rejected', neutral: true, reason: NO_LONGER_ELIGIBLE };
    if (!candidate) return { issue: number, status: 'rejected', reason: 'not an open issue of the owner that needs triage' };
    const plan = planLabels({ candidate, request: item, allowed });
    const named = requestedLabels(item).flatMap(([family, names]) => names.map((name) => [family, name]));
    // A request in which every label is invalid (#344) is rejected like any request the agent got wrong, not neutral.
    if (named.length > 0 && !named.some(([family, name]) => isNameableLabel(family, name, allowed))) {
      return { issue: number, status: 'rejected', reason: 'every label is invalid', rejected: plan.rejected };
    }
    return {
      issue: number,
      status: dryRun ? 'dry-run' : 'apply',
      adds: plan.adds,
      removes: plan.removes,
      correction: plan.correction,
      comment: plan.correction ? correctionComment(plan.correction, runUrl) : null,
      rejected: plan.rejected,
    };
  });
}

const SECTION_PATTERNS = [
  ['Context', /^\s*(?:#{1,6}\s*|\*\*)context\b/im],
  ['Acceptance criteria', /^\s*(?:#{1,6}\s*|\*\*)acceptance criteria\b/im],
];
export const missingSections = (body) => SECTION_PATTERNS.filter(([, pattern]) => !pattern.test(body ?? '')).map(([name]) => name);

// A proposal input for the weekly report; nothing here adds agent-ready.
export function agentReadyCandidate(issue) {
  const labels = issue.labels;
  if (labels.includes('agent-ready') || labels.includes('needs-human-decision') || labels.includes('type:epic')) return false;
  if (labels.some((label) => label.startsWith('status:'))) return false;
  if (!FAMILIES.every((family) => labels.some((label) => familyOf(label) === family))) return false;
  return missingSections(issue.body).length === 0;
}

// Gate 4. current: field name -> option name for fields that have a value. fields: name -> { id, options }.
export function planProjectFields({ current, labels, fields }) {
  const only = (prefix) => {
    const found = labels.filter((label) => label.startsWith(prefix));
    return found.length === 1 ? found[0].slice(prefix.length) : null;
  };
  const wanted = [
    ['Priority', only('priority:')],
    ['Effort', only('effort:')],
  ];
  const writes = [];
  for (const [field, option] of wanted) {
    const definition = fields[field];
    if (!PROJECT_FIELDS.has(field) || !option || !definition || current[field]) continue;
    const optionId = definition.options[option];
    if (optionId) writes.push({ field, option, fieldId: definition.id, optionId });
  }
  return writes;
}

// Gate 5.
export function backlogProjectUrl(owner, number) {
  if (!/^[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?$/.test(String(owner))) throw new Error('the repository owner is not a valid login');
  if (!/^\d{1,6}$/.test(String(number))) throw new Error('PROJECT_NUMBER must be digits');
  return `https://github.com/users/${owner}/projects/${number}`;
}

// ---- GitHub access (only used by the commands below) ----

function defaultRunner(args, token) {
  const env = token ? { ...process.env, GH_TOKEN: token } : process.env;
  return execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'inherit'], env });
}
let runner = defaultRunner;
// Tests replace the `gh` runner to see which calls a command makes; nothing else uses this.
export function setGhRunner(replacement) {
  runner = replacement ?? defaultRunner;
}
const gh = (args, token) => runner(args, token);
const ghLines = (args) => gh(args).split('\n').filter(Boolean).map((line) => JSON.parse(line));
const ghJson = (args, token) => JSON.parse(gh(args, token));

const ISSUE_JQ = '{number,title,body,labels:[.labels[].name],author:.user.login,state,node_id,isPullRequest:(.pull_request != null)}';

function normalise(raw) {
  return {
    number: raw.number,
    title: raw.title ?? '',
    body: raw.body ?? '',
    labels: (raw.labels ?? []).map((label) => (typeof label === 'string' ? label : label.name)),
    author: raw.author ?? raw.user?.login ?? null,
    state: raw.state,
    nodeId: raw.node_id,
    isPullRequest: raw.isPullRequest === true || Boolean(raw.pull_request),
  };
}

// An event run or a manual run with an issue number reads that one issue; a manual run reads the owner's open
// issues with the creator filter. Gate 1 is applied again by the callers.
function listIssues({ repository, owner, issueNumber }) {
  if (issueNumber !== null) return [normalise(ghJson(['api', `repos/${repository}/issues/${issueNumber}`]))];
  return ghLines(['api', '--paginate', `repos/${repository}/issues?state=open&creator=${owner}&per_page=100`, '--jq', `.[] | select(.pull_request == null) | ${ISSUE_JQ}`]).map(normalise);
}

function fetchGate(repository, number, owner) {
  const jq = '.[] | select(.event == "labeled" or .event == "unlabeled") | {event, actor: .actor.login, label: .label.name, at: .created_at}';
  return gateFromEvents(ghLines(['api', '--paginate', `repos/${repository}/issues/${number}/events?per_page=100`, '--jq', jq]), owner);
}

function fetchCatalogue(repository) {
  return ghLines(['api', '--paginate', `repos/${repository}/labels?per_page=100`, '--jq', '.[] | {name, description}']);
}

function requireEnv(name) {
  const value = process.env[name];
  if (!value) throw new Error(`${name} is not set`);
  return value;
}

function readEnvironment() {
  const repository = requireEnv('GITHUB_REPOSITORY');
  const owner = requireEnv('REPO_OWNER');
  if (!/^[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?$/.test(owner)) throw new Error('REPO_OWNER is not a valid login');
  const issueNumber = asNumber(process.env.ISSUE_NUMBER);
  if ((process.env.ISSUE_NUMBER ?? '').trim() !== '' && issueNumber === null) throw new Error('ISSUE_NUMBER must be digits');
  const dryRun = resolveDryRun({ eventName: process.env.EVENT_NAME, inputDryRun: process.env.INPUT_DRY_RUN, varDryRun: process.env.VAR_DRY_RUN });
  const runUrl = process.env.GITHUB_SERVER_URL && process.env.GITHUB_RUN_ID ? `${process.env.GITHUB_SERVER_URL}/${repository}/actions/runs/${process.env.GITHUB_RUN_ID}` : '';
  return { repository, owner, issueNumber, dryRun, runUrl };
}

function gatherCandidates(environment) {
  return candidatesFrom(environment, listIssues(environment), MAX_CANDIDATES);
}

function candidatesFrom({ repository, owner }, issues, limit) {
  const gates = {};
  for (const issue of issues) {
    if (!eligibleForTriage(issue, owner)) continue;
    // Only an issue with a missing family can become a candidate, so only those need their events read.
    const incomplete = FAMILIES.some((family) => !issue.labels.some((label) => familyOf(label) === family));
    if (incomplete) gates[issue.number] = fetchGate(repository, issue.number, owner);
  }
  const catalogue = fetchCatalogue(repository);
  return { issues, catalogue, allowed: allowedLabels(catalogue), ...selectCandidates({ issues, gates, owner, limit }) };
}

// `apply` works on the issues that `prepare` handed to the agent, not on a window it computes again: issues filed while
// the agent ran would push candidates out of a newest-first window. Each issue is read again, so gates 1 and 3 hold
// at the time of writing; one that closed, was labelled or was changed by hand since is no longer a candidate.
function readCandidateNumbers(path) {
  const numbers = JSON.parse(readFileSync(path, 'utf8')).numbers;
  if (!Array.isArray(numbers) || numbers.some((n) => !Number.isInteger(n) || n < 1)) throw new Error('the candidate list of prepare is malformed');
  return numbers;
}

function refreshCandidates(environment, numbers) {
  const issues = numbers.map((number) => normalise(ghJson(['api', `repos/${environment.repository}/issues/${number}`])));
  return candidatesFrom(environment, issues, numbers.length);
}

function setOutput(name, value) {
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${name}=${value}\n`);
}

function summarise(text) {
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  console.log(text);
}

export function collect(outDir) {
  const environment = readEnvironment();
  const { issues, catalogue, allowed, candidates, remaining } = gatherCandidates(environment);
  const prompt = {
    labels: catalogue.filter((label) => allowed.has(label.name)).map((label) => ({ name: label.name, description: label.description ?? '' })),
    candidates: candidates.map((c) => ({ number: c.number, title: c.title, body: c.body.slice(0, MAX_BODY_CHARS), labels: c.labels, missing: c.missing })),
  };
  const promptText = JSON.stringify(prompt);
  const fits = promptText.length < MAX_PROMPT_CHARS;
  const report = {
    dryRun: environment.dryRun,
    remaining,
    issues: issues
      .filter((issue) => eligibleForProject(issue, environment.owner))
      .map((issue) => ({
        number: issue.number,
        missingSections: missingSections(issue.body),
        agentReadyCandidate: agentReadyCandidate(issue),
        needsLabels: candidates.some((c) => c.number === issue.number),
      })),
  };
  mkdirSync(outDir, { recursive: true });
  writeFileSync(join(outDir, 'report.json'), JSON.stringify(report, null, 2));
  // What the agent is shown, by number: `apply` reads these issues again instead of computing its own window.
  writeFileSync(join(outDir, 'candidates.json'), JSON.stringify({ numbers: fits ? candidates.map((c) => c.number) : [] }));
  summarise(
    `## Issue triage: candidates${environment.dryRun ? ' (dry run)' : ''}\n` +
      `${candidates.length ? candidates.map((c) => `- #${c.number} misses ${c.missing.join(', ')}`).join('\n') : '- none, the agent does not run'}\n` +
      `${remaining ? `\n${remaining} more issue(s) need labels and wait for the next run.\n` : ''}`,
  );
  setOutput('has_candidates', String(candidates.length > 0 && fits));
  setOutput('candidates', fits ? promptText : '{}');
  setOutput('dry_run', String(environment.dryRun));
}

const firstLine = (error) => String(error?.message ?? error).split('\n')[0].slice(0, 200);

// Writes one planned action. The label write comes before the comment, so a failed write cannot repeat a comment;
// every step has its own failure record.
function execute(action, repository) {
  const record = { issue: action.issue, status: 'applied', adds: action.adds, removes: action.removes, commented: false };
  const base = `repos/${repository}/issues/${action.issue}`;
  try {
    if (action.adds.length > 0) gh(['api', '-X', 'POST', `${base}/labels`, ...action.adds.flatMap((name) => ['-f', `labels[]=${name}`])]);
    for (const name of action.removes) gh(['api', '-X', 'DELETE', `${base}/labels/${encodeURIComponent(name)}`]);
    if (action.comment) {
      const comments = ghLines(['api', '--paginate', `${base}/comments?per_page=100`, '--jq', '.[] | {body}']);
      if (!hasCorrectionComment(comments, action.correction)) {
        gh(['api', '-X', 'POST', `${base}/comments`, '-f', `body=${action.comment}`]);
        record.commented = true;
      }
    }
  } catch (error) {
    record.status = 'failed';
    record.error = firstLine(error);
  }
  return record;
}

export function apply(agentOutputPath, outDir, candidatesPath) {
  const environment = readEnvironment();
  const { repository, dryRun, runUrl } = environment;
  mkdirSync(outDir, { recursive: true });
  const results = [];
  let failed = false;
  let requested = 0;
  try {
    const parsed = JSON.parse(readFileSync(agentOutputPath, 'utf8'));
    const items = (parsed.items ?? []).filter((item) => item.type === TRIAGE_TYPE);
    requested = items.length;
    const earlier = readCandidateNumbers(candidatesPath);
    const { candidates, allowed } = refreshCandidates(environment, earlier);
    const planned = decideTriage({ items, candidates, allowed, dryRun, detection: process.env.GH_AW_DETECTION_CONCLUSION, runUrl, earlier });
    for (const action of planned) {
      if (action.status !== 'apply') {
        results.push({ issue: action.issue, status: action.status, adds: action.adds, removes: action.removes, correction: action.correction, reason: action.reason, neutral: action.neutral, rejected: action.rejected });
        continue;
      }
      const record = execute(action, repository);
      if (record.status === 'failed') failed = true;
      results.push({ ...record, correction: action.correction, rejected: action.rejected });
    }
  } catch (error) {
    failed = true;
    results.push({ status: 'failed', error: firstLine(error) });
  }
  const countOf = (status) => results.filter((r) => r.status === status).length;
  const counts = { requested, applied: countOf('applied'), dryRun: countOf('dry-run'), rejected: countOf('rejected'), failed: countOf('failed') };
  // A run in which the agent asked and everything was refused is not a clean success.
  // The exception is a run whose every rejection is neutral: the issues stopped being eligible while the run was going.
  const allRejected = requested > 0 && counts.rejected === requested;
  const onlyNeutral = allRejected && results.every((r) => r.neutral);
  if (allRejected && !onlyNeutral) failed = true;
  writeFileSync(join(outDir, 'actions.json'), JSON.stringify({ dryRun, counts, results }, null, 2));
  const lines = results.map((r) => `- ${r.status}${r.issue ? ` #${r.issue}` : ''}${r.adds?.length ? ` add ${r.adds.join(', ')}` : ''}${r.removes?.length ? ` remove ${r.removes.join(', ')}` : ''}${r.reason || r.error ? `: ${r.reason ?? r.error}` : ''}${r.rejected?.length ? ` (refused: ${r.rejected.join('; ')})` : ''}`);
  const verdict = [
    counts.rejected > 0 ? `**${counts.rejected} of ${counts.requested} request(s) rejected.**${allRejected ? (onlyNeutral ? ' Every request was for an issue that stopped being eligible during the run; nothing was written.' : ' Every request was rejected.') : ''}` : '',
    counts.failed > 0 ? `**${counts.failed} step(s) failed.**` : '',
  ].filter(Boolean);
  summarise(`## Issue triage: actions${dryRun ? ' (dry run)' : ''}\n${verdict.length ? `${verdict.join(' ')}\n\n` : ''}${lines.length ? lines.join('\n') : '- none requested'}\n`);
  if (onlyNeutral) console.log('::notice::every triage request was for an issue that is no longer eligible, nothing to do, see the step summary');
  else if (allRejected) console.log('::error::every triage request was rejected, see the step summary');
  else if (counts.rejected > 0) console.log(`::warning::${counts.rejected} of ${counts.requested} triage request(s) rejected, see the step summary`);
  if (failed) process.exitCode = 1;
}

const PROJECT_QUERY =
  'query($login:String!,$number:Int!,$cursor:String){user(login:$login){projectV2(number:$number){id url ' +
  'fields(first:50){nodes{... on ProjectV2SingleSelectField{id name options{id name}}}} ' +
  'items(first:100,after:$cursor){pageInfo{hasNextPage endCursor} nodes{id content{... on Issue{number repository{nameWithOwner}}} ' +
  'fieldValues(first:20){nodes{... on ProjectV2ItemFieldSingleSelectValue{name field{... on ProjectV2SingleSelectField{name}}}}}}}}}}';
const ITEM_VALUES_QUERY =
  'query($id:ID!){node(id:$id){... on ProjectV2Item{fieldValues(first:20){nodes{... on ProjectV2ItemFieldSingleSelectValue{name field{... on ProjectV2SingleSelectField{name}}}}}}}}';
const ADD_MUTATION = 'mutation($projectId:ID!,$contentId:ID!){addProjectV2ItemById(input:{projectId:$projectId,contentId:$contentId}){item{id}}}';
const SET_MUTATION =
  'mutation($projectId:ID!,$itemId:ID!,$fieldId:ID!,$optionId:String!){updateProjectV2ItemFieldValue(input:{projectId:$projectId,itemId:$itemId,fieldId:$fieldId,value:{singleSelectOptionId:$optionId}}){projectV2Item{id}}}';

const valuesOf = (nodes) => Object.fromEntries((nodes ?? []).filter((n) => n?.field?.name).map((n) => [n.field.name, n.name]));

function readProject(token, owner, number, repository) {
  let cursor = '';
  let project = null;
  const items = new Map();
  for (;;) {
    const args = ['api', 'graphql', '-f', `query=${PROJECT_QUERY}`, '-f', `login=${owner}`, '-F', `number=${number}`];
    if (cursor) args.push('-f', `cursor=${cursor}`);
    const page = ghJson(args, token).data.user.projectV2;
    project ??= { id: page.id, url: page.url, fields: page.fields.nodes };
    for (const node of page.items.nodes) {
      if (node.content?.number && node.content.repository?.nameWithOwner === repository) {
        items.set(node.content.number, { id: node.id, values: valuesOf(node.fieldValues.nodes) });
      }
    }
    if (!page.items.pageInfo.hasNextPage) break;
    cursor = page.items.pageInfo.endCursor;
  }
  const fields = {};
  for (const field of project.fields.filter((f) => f?.name)) {
    fields[field.name] = { id: field.id, options: Object.fromEntries(field.options.map((o) => [o.name, o.id])) };
  }
  return { id: project.id, url: project.url, fields, items };
}

// The attempts the first pass of this run made. A first pass that left no readable result may have written anything, so
// the second pass then writes nothing.
function readSpent(path) {
  const attempts = JSON.parse(readFileSync(path, 'utf8')).writes?.attempts;
  if (!Number.isInteger(attempts) || attempts < 0) throw new Error('no attempt count');
  return attempts;
}

// `spentPath` is the project.json of the first pass of the same run; the first pass passes none.
export function syncProject(outDir, spentPath) {
  const { repository, owner, issueNumber, dryRun } = readEnvironment();
  const token = requireEnv('GH_PROJECT_TOKEN');
  const number = requireEnv('PROJECT_NUMBER');
  const expectedUrl = backlogProjectUrl(owner, number);
  mkdirSync(outDir, { recursive: true });
  const results = [];
  // `deferred` counts the writes held back; `deferredIssues` counts the results flagged `deferred: true`, so one issue
  // that loses several writes is one issue.
  const writes = { max: MAX_PROJECT_WRITES, attempts: 0, deferred: 0, deferredIssues: 0 };
  let failed = false;
  if (spentPath) {
    try {
      writes.attempts = readSpent(spentPath);
    } catch {
      writes.attempts = MAX_PROJECT_WRITES;
      writes.note = 'the result of the first pass could not be read, so this pass writes nothing';
      failed = true;
    }
  }
  // A write is spent before it is tried, so a failed attempt counts; a dry run spends too and shows the cap.
  const spend = () => {
    if (writes.attempts >= writes.max) {
      writes.deferred += 1;
      return false;
    }
    writes.attempts += 1;
    return true;
  };
  const hold = (result) => {
    if (!result.deferred) writes.deferredIssues += 1;
    result.deferred = true;
  };
  try {
    const project = readProject(token, owner, Number(number), repository);
    // Gate 5: a Project that is not the backlog is never written.
    if (project.url !== expectedUrl) throw new Error(`the Project at number ${number} is not the backlog Project`);
    const issues = listIssues({ repository, owner, issueNumber }).filter((issue) => eligibleForProject(issue, owner));
    for (const issue of issues) {
      const result = { issue: issue.number, added: false, set: [] };
      try {
        let item = project.items.get(issue.number);
        if (!item && !spend()) {
          hold(result);
          // The fills this issue would owe are held back with its add. They are planned as if the new item had no values.
          writes.deferred += planProjectFields({ current: {}, labels: issue.labels, fields: project.fields }).length;
          results.push(result);
          continue;
        }
        if (!item && !dryRun) {
          const added = ghJson(['api', 'graphql', '-f', `query=${ADD_MUTATION}`, '-f', `projectId=${project.id}`, '-f', `contentId=${issue.nodeId}`], token);
          const id = added.data.addProjectV2ItemById.item.id;
          // The Project may fill fields on its own when an item arrives; read them before filling anything.
          const fresh = ghJson(['api', 'graphql', '-f', `query=${ITEM_VALUES_QUERY}`, '-f', `id=${id}`], token);
          item = { id, values: valuesOf(fresh.data.node.fieldValues.nodes) };
          result.added = true;
        } else if (!item) {
          result.wouldAdd = true;
        }
        const planned = planProjectFields({ current: item?.values ?? {}, labels: issue.labels, fields: project.fields });
        for (const write of planned) {
          if (!spend()) {
            hold(result);
            continue;
          }
          if (!dryRun) {
            ghJson(['api', 'graphql', '-f', `query=${SET_MUTATION}`, '-f', `projectId=${project.id}`, '-f', `itemId=${item.id}`, '-f', `fieldId=${write.fieldId}`, '-f', `optionId=${write.optionId}`], token);
          }
          result.set.push(`${write.field}=${write.option}`);
        }
        result.waveEmpty = !(item?.values.Wave);
      } catch (error) {
        failed = true;
        result.error = firstLine(error);
      }
      results.push(result);
    }
  } catch (error) {
    failed = true;
    results.push({ error: firstLine(error) });
  } finally {
    writeFileSync(join(outDir, 'project.json'), JSON.stringify({ dryRun, writes, results }, null, 2));
  }
  const lines = results.map((r) => `- ${r.issue ? `#${r.issue}` : 'run'}${r.added ? ' added' : ''}${r.wouldAdd ? ' would add' : ''}${r.set?.length ? ` ${dryRun ? 'would set' : 'set'} ${r.set.join(', ')}` : ''}${r.deferred ? ' deferred: the write budget of this run is spent' : ''}${r.error ? ` failed: ${r.error}` : ''}`);
  const budget = `${writes.attempts} of ${writes.max} Project writes used in this run (both passes)${writes.deferred ? `; ${writes.deferred} writes held back for ${writes.deferredIssues} issues, they happen in the next run` : ''}${writes.note ? `; ${writes.note}` : ''}.`;
  summarise(`## Issue triage: Project${dryRun ? ' (dry run)' : ''}\n${budget}\n\n${lines.length ? lines.join('\n') : '- nothing to sync'}\n`);
  if (failed) process.exitCode = 1;
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const [command, ...rest] = process.argv.slice(2);
  const option = (name) => (rest.includes(name) ? rest[rest.indexOf(name) + 1] : undefined);
  if (command === 'collect') collect(option('--out'));
  else if (command === 'apply') apply(option('--agent-output'), option('--out'), option('--candidates'));
  else if (command === 'project') syncProject(option('--out'), option('--spent-from'));
  else {
    console.error('usage: issue-triage.mjs collect --out <dir> | apply --agent-output <file> --candidates <file> --out <dir> | project --out <dir> [--spent-from <file>]');
    process.exit(2);
  }
}
