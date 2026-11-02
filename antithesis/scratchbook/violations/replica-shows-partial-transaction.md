# A replica shows a multi-document cluster-wide transaction only partly, after an older transaction overwrites part of it

- **Name:** `replica-shows-partial-transaction`
- **Guarantee:** [Guarantee 4](../guarantees.md#guarantee-4) (transactions are all-or-nothing to readers); also an acknowledged cluster-wide transaction partly rolled back on a replica, which touches [Guarantee 2](../guarantees.md#guarantee-2).
- **Version:** RavenDB 7.2.7 (`b8441640`), current. Client RavenDB.Client 6.0.105.
- **Run:** iterate-4, `a7e6542447dc43500feddf7ea7b27693-64-9`, 30 m, full fault set (network faults, node pause, throttle and termination on the 3 servers, clock jumps). See [the run digest](../runs/iterate-4.md).
- **Found:** live, from the run's failure stream ([live-iterate-4.ndjson](../logs/live-iterate-4.ndjson)); then probed inside the timeline with a debugging session ([probe file](../probes/replica-shows-partial-transaction.md)).

## The failing reads

| Timeline | Read | Where | What it saw |
|---|---|---|---|
| <a id="timeline-a"></a>Timeline A ([log][a]) | load of all 64 ids of group `27d2d199f53e5850-0-546472c64ac59530` | raven3 (node C) | 64 present, stamps of transaction 3 and transaction 2 mixed; the writer's latest acknowledged transaction was 4, acknowledged on raven2 |
| <a id="timeline-b"></a>Timeline B ([log][b]) | collection query of the same group | raven3 | the same mix |

The group is written by one worker only, in cluster-wide sessions, each transaction acknowledged after exactly one HTTP send (the writer abandons a group after any unknown outcome or client re-send).

## What the probes showed (Timeline A, a few ms after the failing read)

- **No restart, no data wipe:** all three servers have run since the timeline began (process start ~10.8 s after boot; data directories dated from boot).
- **raven2** holds the group whole at transaction 4. **raven1** holds it whole at transaction 2. **raven3** holds 50 documents at transaction 3 and 14 (items 19–32) at transaction 2.
- **raven3's revisions** (the per-document version history) for items 19–32 show: its own transaction-3 copy (`Conflicted`), the transaction-2 copy arriving `FromReplication` from raven1 (`Conflicted`), and the transaction-2 copy kept (`Resolved`). For items 0–18 and 33–63, the same conflict resolved to transaction 3.
- The transaction-2 copies were written on raven1 with consecutive raven1 etags (A:457–520) whose change vectors do not include raven3's transaction-3 versions, and with a later `@last-modified` (raven1 applied transaction 2 late, while it was behind on the cluster log: commit index 14, a follower in term 5).
- So a lagging node applied an older cluster-wide transaction after a newer one existed elsewhere; replication delivered its copies as concurrent versions; and resolve-to-latest (by modification time) let the older transaction win on 14 of 64 documents on raven3.

## Why it breaks the guarantee as written

RavenDB documents cluster-wide transactions as conflict-free ("Cluster-wide transactions are conflict-free", [cluster transaction overview](https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview)) and a transaction's writes as atomic to readers. Here readers on raven3 saw part of transaction 3 and part of transaction 2, and transaction 3, which was acknowledged, was partly undone on that node.

[a]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiMjguOTIxMzc5MjgwOTc1MDkifV0sIm8iOiJvciJ9LHsiaCI6W3siYyI6Im1vbWVudC5pbnB1dF9oYXNoIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiLTY0NzEyOTE1OTg1MjY3NjkzMzEifV0sIm8iOiJvciJ9XSwibyI6ImFuZCJ9LCJ0Ijp7ImciOmZhbHNlLCJtIjoiIn0sInkiOiJub25lIn19LCJzIjoiOGMzMDgzNjBkMWY1YmRhM2ZiY2M4M2JjZmVkM2VhZDAtNjQtOSJ9
[b]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiMjguOTAxMTQ4MjE2Nzk4OSJ9XSwibyI6Im9yIn0seyJoIjpbeyJjIjoibW9tZW50LmlucHV0X2hhc2giLCJmIjoiZ2VuZXJhbC5jdXN0b20iLCJvIjoibWF0Y2hlcyIsInYiOiItODg3MzcyMzQ5MjA0NDQ2NzI5NyJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiI4YzMwODM2MGQxZjViZGEzZmJjYzgzYmNmZWQzZWFkMC02NC05In0
