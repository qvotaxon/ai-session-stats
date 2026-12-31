// Reads the pull request from the event file that GitHub writes for a workflow run.
//
// The title, body and branch name must not go through `env:` in a workflow: the log of a job prints the environment of
// each step, so the text would stay there after somebody has removed it from the pull request.

import { readFileSync } from 'node:fs';

// Returns an empty object when there is no readable event; each check then fails on the missing values. The error is
// dropped, because the message of the JSON parser quotes the text.
export function readPullRequest(env) {
  try {
    return JSON.parse(readFileSync(env.GITHUB_EVENT_PATH, 'utf8')).pull_request ?? {};
  } catch {
    return {};
  }
}
