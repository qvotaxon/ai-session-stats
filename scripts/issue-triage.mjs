// Deterministic half of the issue triage workflow (ADR-0018, issue #245).
//
// The workflow `.github/workflows/issue-triage.md` runs three commands from this file:
//
//   collect  Before the agent (job `prepare`, read-only). Lists the owner's open issues, finds the ones that miss a
//            `type:`, `area:`, `priority:` or `effort:` label in a family the owner has not changed by hand, and builds
//            the prompt data. The agent runs only when there is such an issue. Writes the report for the weekly run.
//   apply    After the agent (custom safe-output job). Re-collects from scratch, re-checks every request of the agent
//            against the gates below, writes labels before comments, and closes at most one certain duplicate.
//   project  After `apply` (own job, the only one that holds the Project token). Adds the owner's open issues to the
//            backlog Project and fills Status, Priority and Effort where the field is empty. No agent output is an
//            input: the values come from the issue's labels.
//
// Gates (ADR-0018, "Enforcement"):
//   1  every target is an open issue authored by the repository owner (epics get no label triage);
//   2  a duplicate closure names an older, owner-authored issue and is certain, and only one is closed per run;
//   3  no label change touches a label the owner changed by hand (gateFromEvents);
//   4  Project writes set only Status, Priority and Effort, only where the field is empty (planProjectFields);
//   5  every Project write goes to the backlog Project, built from the owner and a fixed number and checked against
//      the URL the API returns (backlogProjectUrl). The agent never names a Project: it has no Project output.
// The detection verdict must be exactly "success" before `apply` writes anything.
//
// Untrusted text (issue titles, bodies, labels, agent output) never reaches a shell: `gh` is started with an
// argument array, and GraphQL values are passed as variables.

import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const MARKER = 'Filed by issue-management workflow';
export const TRIAGE_TYPE = 'issue_triage_decide';
// The only clean threat-detection verdict of gh-aw v1.2.2 is "success" (conclude_threat_detection.sh and
// parse_threat_detection_results.cjs set success, warning, failure or skipped). Anything else blocks every write.
export const CLEAN_DETECTION = 'success';
// Logins that the Actions token writes as. ADR-0018 has an open TODO to confirm it with the first run; every other
// actor counts as a change by hand, which errs on the side of not overwriting.
export const WORKFLOW_ACTORS = new Set(['github-actions[bot]', 'github-actions']);

const FAMILIES = ['type', 'area', 'priority', 'effort'];
const SINGLE_VALUED = new Set(['type', 'priority', 'effort']);
const NEVER_ASSIGN = new Set(['type:epic']);
const PROJECT_FIELDS = new Set(['Status', 'Priority', 'Effort']);
const MAX_CANDIDATES = 15;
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

// Gate 3. events: { event, actor, label, at } for labeled, unlabeled and reopened.
export function gateFromEvents(events) {
  const sorted = [...events].sort((a, b) => String(a.at).localeCompare(String(b.at)));
  const removed = new Set();
  const held = new Set();
  const workflowWrote = new Set();
  let reopened = false;
  for (const event of sorted) {
    if (event.event === 'reopened') {
      reopened = true;
      continue;
    }
    const family = familyOf(event.label);
    if (event.event === 'unlabeled') {
      removed.add(event.label);
      if (family) held.add(family);
      continue;
    }
    if (!family) continue;
    const byWorkflow = WORKFLOW_ACTORS.has(String(event.actor ?? '').toLowerCase());
    if (byWorkflow) workflowWrote.add(family);
    else if (workflowWrote.has(family)) held.add(family);
  }
  return { removed, held, reopened };
}

export function selectCandidates({ issues, gates, owner, limit }) {
  const all = [];
  for (const issue of issues) {
    if (!eligibleForTriage(issue, owner)) continue;
    const gate = gates[issue.number] ?? { removed: new Set(), held: new Set(), reopened: false };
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
      reopened: gate.reopened,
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

// Plans the label writes for one candidate from one agent request. Pure: nothing here talks to GitHub.
export function planLabels({ candidate, request, allowed }) {
  const adds = [];
  const removes = [];
  const rejected = [];
  let correction = null;
  const held = new Set(candidate.held ?? []);
  const removedByHand = new Set(candidate.removed ?? []);
  const requests = [
    ['type', words(request.type_label).slice(0, 1)],
    ['priority', words(request.priority_label).slice(0, 1)],
    ['effort', words(request.effort_label).slice(0, 1)],
    ['area', words(request.area_labels).slice(0, MAX_AREA_LABELS)],
  ];
  for (const [family, names] of requests) {
    const current = candidate.labels.filter((label) => familyOf(label) === family);
    for (const name of names) {
      if (familyOf(name) !== family || NEVER_ASSIGN.has(name) || !allowed.has(name)) rejected.push(`${name}: not an existing ${family}: label`);
      else if (held.has(family)) rejected.push(`${name}: the ${family}: family was changed by hand`);
      else if (removedByHand.has(name)) rejected.push(`${name}: it was removed by hand`);
      else if (current.includes(name)) continue;
      else if (current.length === 0) adds.push(name);
      else if (!SINGLE_VALUED.has(family)) rejected.push(`${name}: the issue already has an ${family}: label`);
      else if (current.length > 1) rejected.push(`${name}: the issue has several ${family}: labels`);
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

// Gate 2 for one request. canonical is what the API said about the named original, or undefined.
function planDuplicate({ item, number, candidate, canonicals, owner, closures, runUrl }) {
  const original = asNumber(item.duplicate_of);
  if (original === null) return { possibleDuplicate: null, duplicate: null };
  const refuse = (reason) => ({ possibleDuplicate: original, duplicate: { ok: false, reason } });
  const evidence = sanitizeText(item.duplicate_evidence, 600);
  const canonical = canonicals[original];
  const labels = candidate.labels;
  if (item.duplicate_confidence !== 'certain') return refuse('not certain');
  if (!evidence) return refuse('no evidence');
  if (original >= number) return refuse('the original must be an older issue');
  if (!canonical || canonical.number !== original || canonical.isPullRequest || !sameLogin(canonical.authorLogin, owner)) {
    return refuse('the original is not an issue authored by the owner');
  }
  if (labels.includes('agent-ready') || labels.includes('needs-human-decision')) return refuse('the issue is waiting for the owner');
  if (candidate.reopened) return refuse('the issue was reopened by the owner');
  if (closures.count >= 1) return refuse('only one closure per run');
  closures.count += 1;
  return {
    possibleDuplicate: original,
    duplicate: {
      ok: true,
      of: original,
      args: ['--reason', 'duplicate', '--duplicate-of', String(original)],
      comment: `${MARKER}\n\nClosing as a duplicate of #${original}.\n\nEvidence: ${evidence}${runUrl ? `\n\n[Workflow run](${runUrl})` : ''}`,
    },
  };
}

// Pure: decides what to do with the agent's requests. One entry per request, in order.
export function decideTriage({ items, candidates, owner, allowed, canonicals = {}, dryRun, detection, runUrl = '' }) {
  const verdict = String(detection ?? '').trim();
  if (verdict !== CLEAN_DETECTION) {
    const reason = `threat detection verdict is "${verdict || 'missing'}", not "${CLEAN_DETECTION}"`;
    return items.map((item) => ({ issue: asNumber(item.issue), status: 'rejected', reason }));
  }
  const byNumber = new Map(candidates.map((candidate) => [candidate.number, candidate]));
  const seen = new Set();
  const closures = { count: 0 };
  return items.map((item) => {
    const number = asNumber(item.issue);
    const candidate = number === null ? undefined : byNumber.get(number);
    if (!candidate) return { issue: number, status: 'rejected', reason: 'not an open issue of the owner that needs triage' };
    if (seen.has(number)) return { issue: number, status: 'rejected', reason: 'a second request for the same issue' };
    seen.add(number);
    const plan = planLabels({ candidate, request: item, allowed });
    const { possibleDuplicate, duplicate } = planDuplicate({ item, number, candidate, canonicals, owner, closures, runUrl });
    return {
      issue: number,
      status: dryRun ? 'dry-run' : 'apply',
      adds: plan.adds,
      removes: plan.removes,
      correction: plan.correction,
      comment: plan.correction ? correctionComment(plan.correction, runUrl) : null,
      rejected: plan.rejected,
      possibleDuplicate,
      duplicate,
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
    ['Status', 'Todo'],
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

function fetchGate(repository, number) {
  const jq = '.[] | select(.event == "labeled" or .event == "unlabeled" or .event == "reopened") | {event, actor: .actor.login, label: .label.name, at: .created_at}';
  return gateFromEvents(ghLines(['api', '--paginate', `repos/${repository}/issues/${number}/events?per_page=100`, '--jq', jq]));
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

function gatherCandidates({ repository, owner, issueNumber }) {
  const issues = listIssues({ repository, owner, issueNumber });
  const gates = {};
  for (const issue of issues) {
    if (!eligibleForTriage(issue, owner)) continue;
    // Only an issue with a missing family can become a candidate, so only those need their events read.
    const incomplete = FAMILIES.some((family) => !issue.labels.some((label) => familyOf(label) === family));
    if (incomplete) gates[issue.number] = fetchGate(repository, issue.number);
  }
  const catalogue = fetchCatalogue(repository);
  return { issues, catalogue, allowed: allowedLabels(catalogue), ...selectCandidates({ issues, gates, owner, limit: MAX_CANDIDATES }) };
}

function setOutput(name, value) {
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${name}=${value}\n`);
}

function summarise(text) {
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${text}\n`);
  console.log(text);
}

function collect(outDir) {
  const environment = readEnvironment();
  const { issues, catalogue, allowed, candidates, remaining } = gatherCandidates(environment);
  const prompt = {
    labels: catalogue.filter((label) => allowed.has(label.name)).map((label) => ({ name: label.name, description: label.description ?? '' })),
    candidates: candidates.map((c) => ({ number: c.number, title: c.title, body: c.body.slice(0, MAX_BODY_CHARS), labels: c.labels, missing: c.missing })),
    issuesForDuplicates: issues
      .filter((issue) => eligibleForProject(issue, environment.owner))
      .slice(0, 150)
      .map((issue) => ({ number: issue.number, title: issue.title })),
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
  summarise(
    `## Issue triage: candidates${environment.dryRun ? ' (dry run)' : ''}\n` +
      `${candidates.length ? candidates.map((c) => `- #${c.number} misses ${c.missing.join(', ')}`).join('\n') : '- none, the agent does not run'}\n` +
      `${remaining ? `\n${remaining} more issue(s) need labels and wait for the next run.\n` : ''}`,
  );
  setOutput('has_candidates', String(candidates.length > 0 && fits));
  setOutput('candidates', fits ? promptText : '{}');
  setOutput('dry_run', String(environment.dryRun));
}

function fetchCanonicals(repository, items) {
  const canonicals = {};
  for (const item of items) {
    const original = asNumber(item.duplicate_of);
    if (original === null || original in canonicals) continue;
    try {
      const data = ghJson(['api', `repos/${repository}/issues/${original}`]);
      canonicals[original] = { number: data.number, authorLogin: data.user?.login, isPullRequest: Boolean(data.pull_request) };
    } catch {
      canonicals[original] = null;
    }
  }
  return canonicals;
}

const firstLine = (error) => String(error?.message ?? error).split('\n')[0].slice(0, 200);

// Writes one planned action. The label write comes before the comment, so a failed write cannot repeat a comment;
// every step has its own failure record.
function execute(action, repository) {
  const record = { issue: action.issue, status: 'applied', adds: action.adds, removes: action.removes, commented: false, closed: false };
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
    if (action.duplicate?.ok) {
      gh(['issue', 'close', String(action.issue), '--repo', repository, ...action.duplicate.args, '--comment', action.duplicate.comment]);
      record.closed = true;
    }
  } catch (error) {
    record.status = 'failed';
    record.error = firstLine(error);
  }
  return record;
}

export function apply(agentOutputPath, outDir) {
  const environment = readEnvironment();
  const { repository, owner, dryRun, runUrl } = environment;
  mkdirSync(outDir, { recursive: true });
  const results = [];
  let failed = false;
  try {
    const parsed = JSON.parse(readFileSync(agentOutputPath, 'utf8'));
    const items = (parsed.items ?? []).filter((item) => item.type === TRIAGE_TYPE);
    const { candidates, allowed } = gatherCandidates(environment);
    const canonicals = fetchCanonicals(repository, items);
    const planned = decideTriage({ items, candidates, owner, allowed, canonicals, dryRun, detection: process.env.GH_AW_DETECTION_CONCLUSION, runUrl });
    for (const action of planned) {
      if (action.status !== 'apply') {
        results.push({ issue: action.issue, status: action.status, adds: action.adds, removes: action.removes, correction: action.correction, possibleDuplicate: action.possibleDuplicate, wouldClose: action.duplicate?.ok === true, reason: action.reason, rejected: action.rejected });
        continue;
      }
      const record = execute(action, repository);
      if (record.status === 'failed') failed = true;
      results.push({ ...record, correction: action.correction, possibleDuplicate: action.possibleDuplicate, rejected: action.rejected });
    }
  } catch (error) {
    failed = true;
    results.push({ status: 'failed', error: firstLine(error) });
  } finally {
    writeFileSync(join(outDir, 'actions.json'), JSON.stringify({ dryRun, results }, null, 2));
  }
  const lines = results.map((r) => `- ${r.status}${r.issue ? ` #${r.issue}` : ''}${r.adds?.length ? ` add ${r.adds.join(', ')}` : ''}${r.removes?.length ? ` remove ${r.removes.join(', ')}` : ''}${r.reason || r.error ? `: ${r.reason ?? r.error}` : ''}`);
  summarise(`## Issue triage: actions${dryRun ? ' (dry run)' : ''}\n${lines.length ? lines.join('\n') : '- none requested'}\n`);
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

export function syncProject(outDir) {
  const { repository, owner, issueNumber, dryRun } = readEnvironment();
  const token = requireEnv('GH_PROJECT_TOKEN');
  const number = requireEnv('PROJECT_NUMBER');
  const expectedUrl = backlogProjectUrl(owner, number);
  mkdirSync(outDir, { recursive: true });
  const results = [];
  let failed = false;
  try {
    const project = readProject(token, owner, Number(number), repository);
    // Gate 5: a Project that is not the backlog is never written.
    if (project.url !== expectedUrl) throw new Error(`the Project at number ${number} is not the backlog Project`);
    const issues = listIssues({ repository, owner, issueNumber }).filter((issue) => eligibleForProject(issue, owner));
    for (const issue of issues) {
      const result = { issue: issue.number, added: false, set: [] };
      try {
        let item = project.items.get(issue.number);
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
        const writes = planProjectFields({ current: item?.values ?? {}, labels: issue.labels, fields: project.fields });
        for (const write of writes) {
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
    writeFileSync(join(outDir, 'project.json'), JSON.stringify({ dryRun, results }, null, 2));
  }
  const lines = results.map((r) => `- ${r.issue ? `#${r.issue}` : 'run'}${r.added ? ' added' : ''}${r.wouldAdd ? ' would add' : ''}${r.set?.length ? ` ${dryRun ? 'would set' : 'set'} ${r.set.join(', ')}` : ''}${r.error ? ` failed: ${r.error}` : ''}`);
  summarise(`## Issue triage: Project${dryRun ? ' (dry run)' : ''}\n${lines.length ? lines.join('\n') : '- nothing to sync'}\n`);
  if (failed) process.exitCode = 1;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [command, ...rest] = process.argv.slice(2);
  const option = (name) => rest[rest.indexOf(name) + 1];
  if (command === 'collect') collect(option('--out'));
  else if (command === 'apply') apply(option('--agent-output'), option('--out'));
  else if (command === 'project') syncProject(option('--out'));
  else {
    console.error('usage: issue-triage.mjs collect --out <dir> | apply --agent-output <file> --out <dir> | project --out <dir>');
    process.exit(2);
  }
}
