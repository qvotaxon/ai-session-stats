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

Adding and removing these labels is a documented triage step for agents, with these limits:

- `agent-ready` still requires the owner's yes, as `AGENTS.md` says, and agents remove it only where `CONTRIBUTING.md` says so.
- The "Trust rules" in `CONTRIBUTING.md` do not yet list this step and are stricter about other labels. Until they do, ask the owner before you add or remove one of the other four.
- An agent never closes an issue, also not as `wontfix`; the owner does.
