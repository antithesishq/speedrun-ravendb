---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# cluster-tx-no-lost-update: evidence

[Guarantee 2](../guarantees.md#guarantee-2) (cluster-wide transactions are conflict-free). Catalog
entry: [property-catalog.md](../property-catalog.md#cluster-tx-no-lost-update--cluster-wide-transactions-are-conflict-free).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

- [Cluster transaction overview](https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview): "Cluster-wide transactions are conflict-free."
- [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): a conflicting transaction gets a `ConcurrencyException`.

## Code path

| Step | Where |
|---|---|
| Session in `TransactionMode.ClusterWide` sends a `ClusterWideBatchCommand` with a `RaftUniqueRequestId` | `src/Raven.Client/Documents/Session/Operations/BatchOperation.cs:51`, `Documents/Commands/Batches/BatchCommand.cs:16-19`; id appended as `raft-request-id` at `Http/RequestExecutor.cs:1524-1528` |
| New document stored without a prior load: no change vector, so the server expects its atomic guard to be absent | `src/Raven.Client/Documents/Session/InMemoryDocumentSessionOperations.cs:882-893`, `:1194-1223` |
| Load of a missing document in a cluster-wide session returns the atomic guard as an included compare-exchange value | `src/Raven.Server/Documents/Handlers/Processors/Documents/DocumentHandlerProcessorForGet.cs:79-96`, `AbstractDocumentHandlerProcessorForGet.cs:217` |
| Server request processor: builds `ClusterTransactionCommand` (task id = request id), registers waiter, sends to leader | `src/Raven.Server/Documents/Handlers/Processors/Batches/AbstractClusterTransactionRequestProcessor.cs:44,62,76-79` |
| Follower forwards to the leader, retrying up to `Cluster.OperationTimeoutInSec` (15 s) unless it reached the leader | `src/Raven.Server/Rachis/RachisConsensus.cs:961-1047` |
| Leader dedup by request id against the Raft log history | `src/Raven.Server/Rachis/Commands/Leader.RachisMergedCommand.cs:105-143`, `Rachis/RachisLogHistory.cs:139,498` |
| Apply on every node: atomic guards from document change vectors, then compare-exchange validation; on any mismatch nothing is applied | `src/Raven.Server/ServerWide/ClusterStateMachine.cs:343,1035-1076`, `ServerWide/Commands/ClusterTransactionCommand.cs:363,444-470` |
| Conflict → HTTP 409 `ClusterTransactionConcurrencyException` | `AbstractClusterTransactionRequestProcessor.cs:130,159` |
| Document commands queued in the Raft store, then applied to the database by the cluster-transaction thread in batches of 256 | `ClusterTransactionCommand.cs:665,915`, `src/Raven.Server/Documents/DocumentDatabase.cs:625,648,704,736,800` |
| Database apply advances `LastCompletedClusterTransactionIndex` and completes the waiter; then the HTTP response is sent | `Documents/Handlers/Batches/Commands/ClusterTransactionMergedCommand.cs:181-183`, `Documents/DocumentsStorage.cs:814,827`, `DocumentDatabase.cs:893`, `AbstractClusterTransactionRequestProcessor.cs:139` |
| On startup the waiter index is restored from storage | `DocumentDatabase.cs:514-515` |

The guard is written at Raft apply; the document is written later, at database apply, by a
different thread and transaction. A read in between sees the guard but not the document.

## Client semantics the checker must respect

- **Failover retries are deduplicated.** The executor re-sends the same `ClusterWideBatchCommand`
  object, so the same `raft-request-id`. The leader returns the stored result if that id is
  already committed, waits on the existing entry if it is appended but not committed, and appends
  otherwise (`Leader.RachisMergedCommand.cs:105-143`). History is written on every append on
  leaders and followers (`RachisConsensus.cs:1483,1690`), so a new leader knows ids appended under
  the old one. History keeps `Cluster.LogHistoryMaxEntries` = 2048 entries; a retry arriving after
  more than 2048 later commands would not be deduplicated (not reachable at test throughput
  within one request timeout).
- **An app-level retry is a new request id.** A new session and `SaveChanges` after an ambiguous
  failure is a new transaction. That is why transfers reuse their `transferId`: the retry tries to
  create the same `ledger/<transferId>`, whose atomic guard already exists if the first attempt
  applied, so the retry is rejected (409) instead of applying twice.
- **Ambiguous outcomes**: client timeout (`RequestTimeout`); connection reset; `AllTopologyNodesDownException`;
  `TimeoutException` from the server (no leader within 15 s, `RachisConsensus.cs:1044-1047`; or the
  raft command not applied in time, `Leader.RachisMergedCommand.cs:65-67`); `NotLeadingException`
  when the leader steps down with the entry uncommitted (`Rachis/Leader.cs:737-770`: committed entries
  get their result, others an exception, but the entry may still commit under the next leader); 5xx.
  All of these: the transaction may or may not have applied. The checker resolves each ambiguous
  open by the account's `OpenedBy`, and each ambiguous transfer by the existence of its ledger entry.
- **Rejected**: 409 `ClusterTransactionConcurrencyException` (a subclass of `ConcurrencyException`).
  Nothing from that Raft entry was applied (`ClusterStateMachine.cs:1058-1076`).
- **Acknowledged**: `SaveChanges` returned. The database apply on the node that handled the
  request has completed (`AbstractClusterTransactionRequestProcessor.cs:139`); other nodes apply it
  asynchronously. End-of-run reads use a cluster-wide session (reads wait for the cluster
  transactions applied on that node) after faults stop.
- **Cluster-wide sessions forbid optimistic concurrency settings** (`InMemoryDocumentSessionOperations.cs:956-961`);
  concurrency control is only through the atomic guards.
- **Errors under faults (harness, p8 fix-2)**: every client exception in the drivers is caught. Fault-like
  ones (transport/timeout errors, node-unavailable, database-not-ready, NodeIsPassive/NoLeader, 409s, or a
  server error caused by one of those; `Common.IsFaultLike`) leave the operation unknown (ambiguous, never
  rejected) and the command continues and exits 0. Anything else (HTTP 500 with another cause,
  InvalidOperationException, corrupted response, workload bug) is written to `/ledger/errors/<command>-<pid>.txt`
  and reported by `Unreachable("unexpected server error during a cluster-wide transaction")`; the operation
  stays unknown. The claim itself is unchanged.

## Workload shape (ordinary cluster-wide transaction use)

- Open account: cluster-wide session, `Store` a new `Account` at `accounts/<k>`, `k` from a pool of
  about 8, sometimes after a `Load` that returned null and sometimes without one. Concurrent opens
  of one id across commands happen naturally because the pool is small.
- Transfer: cluster-wide session, `Load` two existing accounts, move a random amount, create
  `ledger/<transferId>` in the same `SaveChanges`.
- Snapshot read: one `Load` of all pool ids (single request to one node, one read transaction).
- Per-id acknowledgement record: `{op, id, opId, outcome}` per attempt, one JSON line each, on the
  shared volume for the end-of-run check.

## Known closed issues

- [RavenDB-22294](https://issues.hibernatingrhinos.com/issue/RavenDB-22294): "Creating the same
  document with atomic guard doesn't throw a concurrency exception". Two cluster-wide sessions
  that each create the same new document id could both get a successful `SaveChanges`. Fixed in
  5.4.202, 6.0.106 and 6.2.0 by a series starting with
  [`f39c9e255`](https://github.com/ravendb/ravendb/commit/f39c9e255fead58fde55378722a798641abaa7f4):
  loads in a cluster-wide session wait on `LastCompletedClusterTransactionIndex` instead of the
  Raft index. Details and refs in [sut-choice.md](../sut-choice.md#positive-control-candidates-handed-to-p6b).
