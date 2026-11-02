# Probes: replica-shows-partial-transaction

Debugging session `d5594352d3eb12871856dcc6436d82e9-64-9`, opened on run iterate-4 at
[Timeline A](../violations/replica-shows-partial-transaction.md#timeline-a) (input hash -6471291598526769331, vtime 28.92).
Every probe starts with an identity line (hostname, wall time); each probe's script and raw output are kept in
[replica-shows-partial-transaction/](replica-shows-partial-transaction/).

## Alternatives considered

1. Harness: a server restarted and booted fresh from its image (data wipe), so a Raft member forgot its log.
2. Workload: two writers or a client re-send wrote the same group (the checker would then see a legitimate mix).
3. Checker: the read raced the writer's own next transaction.
4. Real: an older transaction's copies replaced a newer one's on raven3.

## Results

| # | Probe | Container | Shows | Rules out |
|---|---|---|---|---|
| 01 | [survey](replica-shows-partial-transaction/01-survey.sh) | raven3 | process up since boot, data dir from boot; server.jsonl is empty (log capture gap) | 1 for raven3 |
| 02 | [group docs](replica-shows-partial-transaction/02-docs.sh) ([output](replica-shows-partial-transaction/02-raven3-28.92.txt)) | raven3 → raven3, raven2 | raven2: 64 × seq 4; raven3: 50 × seq 3, 14 × seq 2 (items 19–32), seq-2 copies modified after seq-3 copies | 3 (the mix persists ms later, with an older transaction, not the writer's next one) |
| 03 | [raven1 + revisions](replica-shows-partial-transaction/03-raven1-revisions.sh) ([output](replica-shows-partial-transaction/03-raven3-28.92.txt)) | raven3 → raven1, raven3 | raven1: 64 × seq 2 with consecutive A etags; raven3 revisions: seq 3 (local) Conflicted + seq 2 FromReplication Conflicted → Resolved to seq 2 for items 19–32 | 2 (one writer: the seq-2 copies are raven1's own late apply of the same transaction, not a second writer) |
| 04 | [survey raven1](replica-shows-partial-transaction/04-survey-raven1.sh) | raven1 | up since boot; follower in term 5, cluster commit index 14 (behind) | 1 for raven1 |
| 05 | [survey](replica-shows-partial-transaction/05-survey.sh) | raven2, raven3 | both up since boot; raven2 leader in term 5 | 1 for all three |

## Verdict

**Observed:** no server restarted; raven1 lagged on the cluster log and holds transaction 2; raven3's copies of
14 documents went from transaction 3 back to transaction 2 through a replication conflict resolved in favour of
transaction 2. **Inferred:** raven1 applied cluster-wide transaction 2 late, stamping a new modification time, and
resolve-to-latest picked it over transaction 3 on raven3. Alternatives 1–3 are ruled out; 4 stands. Which fault made
raven1 lag (pause, throttle or partition) was not probed.
