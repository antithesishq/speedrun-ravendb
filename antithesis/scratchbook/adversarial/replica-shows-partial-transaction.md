# Adversarial review: replica-shows-partial-transaction

Finding under review: [../violations/replica-shows-partial-transaction.md](../violations/replica-shows-partial-transaction.md)
(probes: [../probes/replica-shows-partial-transaction.md](../probes/replica-shows-partial-transaction.md), run: [../runs/iterate-4.md](../runs/iterate-4.md)).

**Verdict: harness-caused.** The group was not written in cluster-wide transactions. It was a plain
(node-local) group. Consecutive transactions went to different nodes and conflicted, as they should under
multi-master replication. Resolve-to-latest then compared per-document `@last-modified` stamps across a
backward clock step of about 0.6 s on the shared clock. The 14 documents that "went back" to transaction 2
are exactly the ones raven1 stamped before the step. This is RavenDB's documented behaviour under a clock
jump. The checker's own assumption ("ordering of consecutive transactions comes from last-modified times
taken on one host clock") does not hold under the clock-jump fault.

## 1. Was the group cluster-wide? No: the change vectors rule it out

The violation and probe write-ups say the group was written in cluster-wide sessions, and that raven1
"applied cluster-wide transaction 2 late while behind on the cluster log". The raw outputs contradict this.

- **What a cluster-wide document looks like in 7.2.7.** `ClusterTransactionMergedCommand.ExecuteCmd`
  (`src/Raven.Server/Documents/Handlers/Batches/Commands/ClusterTransactionMergedCommand.cs:55-58`) gives each
  document an explicit change vector `RAFT:<count>-<dbGroupId>,TRXN:<raftIndex>-<clusterTxId>`
  (`Utils/ChangeVectorUtils.cs:418-431`). `count` goes up by one per document. `DocumentsStorage.BuildChangeVectorAndResolveConflicts`
  (`Documents/DocumentsStorage.cs:2903-2904`) stores that explicit vector as given, with no node (A/B/C) entries.
  Every node applies the same command, so every node gets the same vector, and replicas never conflict.
- **What the probes show** ([02 output](../probes/replica-shows-partial-transaction/02-raven3-28.92.txt),
  [03 output](../probes/replica-shows-partial-transaction/03-raven3-28.92.txt)):
  - Every copy on every node, of transactions 2, 3 and 4 alike, has the same `RAFT:22`, no `TRXN` entry, and
    a node entry that goes up by one per item:
    - transaction 2 on raven1: `A:457…520`, with `B:418, C:400` taken from raven1's global vector;
    - transaction 3 on raven3: `C:507…570`, with `A:416` (the local Conflicted revisions);
    - transaction 4 on raven2: `B:1049…`.
  - That is exactly the shape of an ordinary local put: `MergeWithDatabaseChangeVector` plus
    `SetDocumentChangeVectorForLocalChange` (`DocumentsStorage.cs:2906-2911`). Here `RAFT:22` is just the
    database's global cluster-transaction count. Probe 04 shows raven1's `DatabaseChangeVector` is `RAFT:22-O6j3…`.
  - Four cluster-wide transactions of 64 documents would have pushed the database's RAFT count to at least
    256. It is 22.
  - Copies of transactions 2 and 3 conflicted through replication (`FromReplication, Conflicted`). Cluster-wide
    copies cannot do that, because they share one vector.
- **Where the writes landed.** Transaction 2 was written on raven1 (A), transaction 3 on raven3 (C), and
  transaction 4 on raven2 (B, which is also the acknowledging node in the assertion details). That matches
  `retry` mode in `TxGroups.cs`, where `SendAsync` picks a random node for each transaction
  (`_writeNodes[Common.Pick(Config.Nodes)]`). Only 1 group in 4 is cluster-wide
  (`clusterWide = Pick(false,false,false,true)`).
- **What would make this certain.** Nothing logged records `cluster_wide` for this group: the failing
  assertion's details omit it, and the ledger was not probed. The change-vector evidence is decisive on its own.

## 2. Does a clock jump explain why the older copy won? Yes, to the document

Last-modified is `DocumentDatabase.Time.GetUtcNow()` per put (`DocumentsStorage.cs:2142-2150`). ResolveToLatest
picks the conflict with the largest `LastModified.Ticks`, per document
(`Replication/ResolveConflictOnReplicationConfigurationChange.cs:464-485`).

Transaction 2 was one `SaveChanges`, so it ran as one merged batch in one write transaction on raven1, with
consecutive etags A:457–520 for items 0–63 in order. Its stamps, from raven3's revisions and the current
copies, run:

| raven1 etag | Items | `@last-modified` (transaction 2, raven1) |
|---|---|---|
| A:457–475 | 0–18 | ≈ 06:23:46.03 (item 18: 46.0341534) |
| A:476–477 | 19–20 | 46.943 |
| A:478–484 | 21–27 | 47.042 |
| A:485–489 | 28–32 | 47.141 (item 32: 47.1416972) |
| A:490–520 | 33–63 | ≈ 46.53 (item 33: 46.5284609) |

- Inside one write transaction the clock goes from 47.14 at etag 489 to 46.53 at etag 490. **raven1's
  wall clock stepped backward by about 0.6 s in the middle of the transaction.** No other mechanism gives
  non-monotonic per-put stamps in etag order. The 0.9 s forward gap at items 18–19 is a forward step or a
  pause/throttle.
- Transaction 3 was written on raven3 only after transaction 2 was acknowledged, and raven3 stamped it at
  46.8877–46.8905. On one monotonic clock (Antithesis containers share a VM clock), every transaction-3 stamp
  would be later than 47.14. Instead it is later than the post-step stamps (≈46.03 and ≈46.53) and earlier
  than the pre-step stamps (46.94–47.14).
- Resolve-to-latest therefore picks transaction 3 for items 0–18 and 33–63, and transaction 2 for items
  **19–32**. Those are exactly the 14 documents observed, and the boundary matches the jump boundary exactly.
  Both nodes converge on the same mix: raven1's own revisions for items 32 and 33 at vtime ≈30.3–30.7 resolve
  the same way. ResolveToLatest is deterministic by design.
- The two transactions really were concurrent in RavenDB's sense. Transaction 3's vector on raven3
  (`A:416, C:5xx`) does not include raven1's transaction-2 etags (`A:457+`), because raven3 had not yet received
  transaction 2 when the client wrote transaction 3 there. RavenDB has no way to know about the client's
  ack-then-send ordering, so it treats this as a conflict and resolves it by clock.

The violation's own reading ("raven1 applied transaction 2 late while it was behind on the cluster log") is
not supported. Raft commit-index lag doesn't matter for non-cluster writes. Transaction 2's copies on raven1
are its original local write, not a late apply.

## 3. Is the mix something RavenDB documents? Yes

- Under concurrent writes on different nodes, RavenDB resolves conflicts per document, by default with
  resolve-to-latest on `@last-modified`, which depends on server clocks.
- The property file already says that two overlapping transactions on one group, on different nodes, can
  legitimately end up mixed
  ([../properties/tx-all-or-nothing-visible.md](../properties/tx-all-or-nothing-visible.md), "Concurrent writers
  to one group would be a false positive").
- The writer avoids overlap in real time only (one writer, ack before next send). Its correctness argument
  in the `TxGroups.cs` header ("transaction k+1 is sent only after k was acknowledged, so resolve-to-latest
  picks k+1 for every document") assumes that last-modified times follow real-time order.
- A clock jump, which is in the configured fault set, breaks that assumption. RavenDB promises nothing about
  resolve-to-latest picking the causally later write when the clock steps backward.
- "Cluster-wide transactions are conflict-free" doesn't apply, because these were not cluster-wide transactions.
- The documented per-transaction promise is only that a transaction's documents replicate in one batch and
  apply atomically on the destination. The probes show nothing that contradicts it. The mix came from
  conflict resolution afterwards.

## 4. Other checks

- **Harness intervention or restart: none, verified.** On all three servers the `Raven.Server` start ticks
  are 1078–1095 (about 10.8 s after VM boot), against an uptime of 26.6 s. The data directories (`System`
  06:23:33.6, `Databases` 06:23:38.2) date from first boot, and the logs show no restart. No supervisor, shim
  or bootstrap step sits between the fault and the symptom.
- **Tuning: not an enabling condition.**
  - `TimeBeforeMovingToRehabInSec=15`, `TimeBeforeAddingReplicaInSec=60` and `RetryMaxTimeoutInSec=30` don't
    come into it.
  - The sequence is write on A, write on C before replication arrives, conflict, resolve-to-latest with a
    backward clock step. That happens with defaults.
  - The default conflict policy (resolve-to-latest) is in use.
- **Writer re-send or a second writer: ruled out.**
  - Transaction 2's 64 copies are one local transaction on raven1 with consecutive etags.
  - Transaction 3 is one transaction on raven3.
  - The worker abandons a group after any re-send (`sends > 1 || resentAfterUnknown`).
  - The 409 path only matters for cluster-wide groups, and this group wasn't one.
- **Checker.**
  - The read itself is correct: it saw what raven3 holds.
  - The assertion fires on behaviour the documentation allows: a per-document conflict resolution that
    straddles a clock step.
  - The checker is unsound for non-cluster-wide groups whose transactions go to different nodes while clock
    jumps are enabled.
- **Reproduction.** One timeline pair in one run, one mechanism (load and query on the same state).
  Reproducing it wouldn't change the verdict, because the mechanism is documented behaviour.

## Remaining doubt and what would settle it fully

There is little doubt left. The change vectors alone show the group wasn't cluster-wide, and the in-transaction
stamp reversal shows the clock jump. Optional confirming probes on the same timeline:
- `cat` the client's ledger record for group `27d2d199f53e5850-0-546472c64ac59530`, expecting `ClusterWide=false`;
- read raven1's item-0 `@flags`, expecting no `FromClusterTransaction`;
- query the Antithesis fault log for a clock-jump event between transaction 2's start on raven1 and
  transaction 3's write, around vtime 27–28.

## Harness fix suggested

Choose one:
- write every transaction of a non-cluster-wide group through one node (pin per group, as failover mode
  mostly does);
- restrict the mixed-stamp `Always` to cluster-wide groups and to node-pinned plain groups;
- when a plain group shows a mix, check whether the documents' `@last-modified` order contradicts the
  acknowledgement order. Report it as a `Sometimes` (conflict resolution straddled a clock step) rather than
  a violation.

Also correct the violation file: it says the group used cluster-wide sessions and blames raft lag.
