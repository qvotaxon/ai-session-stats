// Fails a pull request whose body lacks the ADR-0017 privacy checklist line, or leaves its box unticked.
//
// A privacy line starts at column 0 with "- [ ] Privacy (ADR-0017):" (or the ticked form, x or X); the text
// after the colon is free. The body must hold exactly one such line, outside code fences and HTML comment
// blocks, and its box must be ticked. Dependabot and release-please pull requests are exempt, decided here
// and never by an `if:` on the job, so the required check always runs.
//
// The pull request body is untrusted input. It reaches this script through the event file only, and the
// script never prints any part of it: every message below is a fixed string.

import { realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

import { readPullRequest } from './pull-request-event.mjs';

const PRIVACY_LINE = /^- \[( |x|X)\] Privacy \(ADR-0017\):/;
const FENCE_OPEN = /^ {0,3}(`{3,}|~{3,})(.*)$/s;
const FENCE_CLOSE = /^ {0,3}(`{3,}|~{3,}) *$/;
const COMMENT_OPEN = /^ {0,3}(<!--.*)$/s;

const DEPENDABOT_LOGIN = 'dependabot[bot]';
const RELEASE_PLEASE_BRANCH = 'release-please--branches--main';

const GUIDE =
  'Keep one line that starts with "- [ ] Privacy (ADR-0017):" at the start of a line, outside code blocks and comments, and tick it (see CONTRIBUTING.md step 6).';

// One pass, one state: text, fence or comment. Returns the lines that are neither inside a fence nor inside
// a comment block, so a fence marker inside a comment (or the reverse) cannot hide the real line.
function visibleLines(body) {
  const lines = body.replace(/^﻿/, '').replace(/\r\n|\r/g, '\n').split('\n');
  const visible = [];
  let state = 'text';
  let fenceChar = '';
  let fenceLength = 0;
  for (const line of lines) {
    if (state === 'fence') {
      const close = FENCE_CLOSE.exec(line);
      if (close && close[1][0] === fenceChar && close[1].length >= fenceLength) state = 'text';
      continue;
    }
    if (state === 'comment') {
      if (line.includes('-->')) state = 'text';
      continue;
    }
    const fence = FENCE_OPEN.exec(line);
    if (fence && !(fence[1][0] === '`' && fence[2].includes('`'))) {
      state = 'fence';
      fenceChar = fence[1][0];
      fenceLength = fence[1].length;
      continue;
    }
    const comment = COMMENT_OPEN.exec(line);
    if (comment) {
      if (!comment[1].includes('-->')) state = 'comment';
      continue;
    }
    visible.push(line);
  }
  return visible;
}

function exemption({ author, headRef, headRepo, repository }) {
  if (author === DEPENDABOT_LOGIN) return 'exempt: Dependabot pull request';
  if (headRef === RELEASE_PLEASE_BRANCH && headRepo && headRepo === repository) {
    return 'exempt: release-please pull request';
  }
  return null;
}

export function checkPrivacy({ body, author, headRef, headRepo, repository }) {
  const exempt = exemption({ author, headRef, headRepo, repository });
  if (exempt) return { ok: true, exempt: true, message: exempt };

  const matches = visibleLines(body ?? '')
    .map((line) => PRIVACY_LINE.exec(line))
    .filter(Boolean);
  if (matches.length === 0) return { ok: false, exempt: false, message: `no privacy line. ${GUIDE}` };
  if (matches.length > 1) {
    return {
      ok: false,
      exempt: false,
      message: `the privacy line appears ${matches.length} times; keep exactly one. ${GUIDE}`,
    };
  }
  if (matches[0][1] === ' ') {
    return {
      ok: false,
      exempt: false,
      message: `the privacy box is not ticked; tick it as complying or as not applicable. ${GUIDE}`,
    };
  }
  return { ok: true, exempt: false, message: 'ok: the privacy line is ticked' };
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  const pull = readPullRequest(process.env);
  const result = checkPrivacy({
    body: pull.body,
    author: pull.user?.login,
    headRef: pull.head?.ref,
    headRepo: pull.head?.repo?.full_name,
    repository: process.env.REPOSITORY,
  });
  if (!result.ok) {
    console.log(`::error title=PR privacy::${result.message}`);
    process.exit(1);
  }
  console.log(result.message);
}
