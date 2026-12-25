# Architecture decision records

One file per decision, `NNNN-title.md`, numbered in order. A superseded ADR keeps its file and number; its status links
to the ADR that replaces it, and the replacement links back.

| ADR | Title | Status | Supersedes / superseded by |
| --- | --- | --- | --- |
| [0019](0019-deployment-strategy-and-account-model.md) | Deployment strategy per service, and the production account model | accepted | — |
| [0020](0020-alarms-and-telemetry.md) | What may email a person, and what telemetry production keeps | accepted | — |
| [0021](0021-catalogue-performance.md) | Catalogue performance: what we changed, what we didn't, and the garbage collector | accepted | — |

The dry runs of C1–C12 skipped the courses' earlier "Decide" steps (for example C7's ADR-0013, which style fits which
module), so numbering starts at 0019. Add a row here with every new ADR, and update both rows when one supersedes
another.
