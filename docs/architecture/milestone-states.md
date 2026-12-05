# Milestone states

One milestone's states and the actions that move it (C7 Lab 2). Rules between milestones (order, dates, practical
completion last) live in `BuildProgress`, not here. `MilestoneDiagramTests` fails when this diagram and the transition
table disagree.

```mermaid
stateDiagram-v2
    [*] --> NotStarted
    NotStarted --> InProgress: Start
    NotStarted --> Skipped: Skip
    InProgress --> Completed: Complete
    Completed --> [*]
    Skipped --> [*]
```
