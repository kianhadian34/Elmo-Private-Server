# MakiDamageMeter — documents

Combat data extraction for GFL2 Exilium. The code lives in [`MakiDamageMeter/`](../../MakiDamageMeter/README.md);
this folder is the reasoning.

| document | answers |
|---|---|
| [`01-scope-and-goals.md`](01-scope-and-goals.md) | what problem this solves, what "done" means, what is explicitly out of scope |
| [`02-data-sources.md`](02-data-sources.md) | every place combat data can come from, with what was measured and what is still unknown |
| [`03-dataset-schema.md`](03-dataset-schema.md) | the record formats (`battle`, `hit`, `ability`) and the invariants that make a row usable |
| [`04-architecture.md`](04-architecture.md) | collector, context log, join, calibration, overlay — and the lab-versus-retail split |
| [`05-investigation-log.md`](05-investigation-log.md) | dated findings, each with method and verdict |
| [`06-roadmap.md`](06-roadmap.md) | milestones with acceptance criteria |

## Evidence grading

Same convention as the main project (`docs/README.md`):

- **[VERIFIED-REPO]** — observed in this repository, with a path or command.
- **[VERIFIED-EXTERNAL]** — observed from the running game or a capture; re-verify before relying on it.
- **[INFERRED]** — a conclusion drawn from the above, not directly observed.
- **[UNKNOWN]** — not determinable with current evidence.

Two rules that matter more here than anywhere else in the repo:

1. **A table row is not a mechanic.** `BattleEffectData.f20 = 120` is a number in a row until a measured hit
   shows it is the damage percentage. Every semantic claim in these documents carries the evidence that
   establishes it, or is marked **[INFERRED]** / **[UNKNOWN]**.
2. **Absence of data is a finding.** "The network carries no damage" is as load-bearing as any positive result,
   and is recorded with the measurement that proves it.
