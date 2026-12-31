# Triage Labels

The skills speak in terms of five canonical triage roles. This file maps those roles to the actual label strings used in this repo's issue tracker.

| Label in mattpocock/skills | Label in our tracker | Meaning                                  |
| -------------------------- | -------------------- | ---------------------------------------- |
| `needs-triage`             | `needs-triage`       | Maintainer needs to evaluate this issue  |
| `needs-info`               | `needs-info`         | Waiting on reporter for more information |
| `ready-for-agent`          | `agent-ready`        | Fully specified, ready for an AFK agent  |
| `ready-for-human`          | `ready-for-human`    | Requires human implementation            |
| `wontfix`                  | `wontfix`            | Will not be actioned                     |

When a skill mentions a role (e.g. "apply the AFK-ready triage label"), use the corresponding label string from this table.

## Who may change these labels

The "Trust rules" in `CONTRIBUTING.md` set the limits:

- Agents may add and remove `needs-triage`, `needs-info`, `ready-for-human` and `wontfix`, only on issues authored by `qvotaxon`, and only during a triage the owner starts.
- `agent-ready` still requires the owner's yes, as `AGENTS.md` says, and agents remove it only where `CONTRIBUTING.md` says so.
- An agent closes an issue only as "Finish" in `CONTRIBUTING.md` allows, and `wontfix` never gives that right; otherwise the owner does.
