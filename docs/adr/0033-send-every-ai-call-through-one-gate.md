# ADR-0033 – Send every AI call through one gate

## Status

Proposed (2026-12-29). Becomes Accepted when the #873 pull request merges.

## Prologue (Summary)

In the context of the calls the app makes to an AI model, facing the risk that a new feature calls a model without the consent it needs, we decided for one gate that owns the start of every AI process and takes the purpose of the call as a type argument, to achieve a check that no caller can forget and that a test can prove, accepting two more types between a caller and the process runner and a test that must be widened on purpose for every new way to start a process.

## Discussion (Context)

The app starts an AI model in two places, the report run and the Evolve analysis, both on the user's request. Later features will add calls that need a consent, some of them on a background worker. An error while checking a needed consent must block the call. Reports and Evolve need none of those consents and must keep working when `consents.json` cannot be read. An existing test forbids one type to name both the process runner and a consent type.

Not a goal: the consent kinds themselves, a way to switch them on, and recording the app's own token use (#861).

Options considered:

- One gate that owns the process start for AI calls. Chosen.
- A check inside the process runner that reads the arguments. Rejected: it has to guess what an AI call is; a Copilot run gets its prompt on standard input, and plugin commands use the same executables.
- Each caller asks the consent layer first. Rejected: a caller can forget, and no test can prove it did not.
- A check in the controllers. Rejected: a background job has no request.
- The purpose as an enum value. Rejected: an enum value is a plain number in the compiled code, so a test cannot see which caller passes which.
- The caller names the consent it needs. Rejected: a caller could name none.

## Solution (Decision)

Every AI call goes through `IAiCallGate`, with a purpose type as its type argument (`IAiCallPurpose`). A purpose states its name and the consent kind it needs, or none. `AiCallPolicy` decides: it reads the consent layer and never starts a process, and it reads nothing for a purpose that needs no consent. `AiCallGate` checks directly before the start, on every call, and starts the process: it names no consent type. A blocked call is a result with a reason code, not an exception. A check that throws blocks the call. A caller that writes something before the start asks the gate first, so that a blocked call leaves no trace.

A reflection test over the five server assemblies pins who may name a process start or the network, who may call the terminal launcher and the gate, and which purpose each caller passes.

We will not decide what is an AI call by looking at the command line, and we will not give a caller of the gate a way to pass its own consent.

## Consequences (Results)

Positive:

- A new AI call needs a purpose type and a visible change in the test.
- Reports and Evolve do not depend on the consent file.

Negative:

- The test proves what the backend names and calls, not the arguments it builds at run time, and it does not see reflection, native calls (a process or a connection made through P/Invoke) or the separate programs outside the backend. The other users of the process runner are held to fixed commands without standard input by their own tests.
- Switching a consent off blocks the next call and does not stop a running one.
- A consent switched off between a caller's own check and the check directly before the start still blocks the call, but what the caller wrote in between stays: a Copilot run then leaves its excluded session id, for a session that never existed.

Follow-ups:

- A feature that stores the outcome of a call that needs a consent checks the consent again before it stores. Trigger: the first such feature (#259).
- Own AI usage is recorded at the gate, after the process ends. Owner: #861.
