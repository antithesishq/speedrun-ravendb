---
sut_path: /home/exedev/ravendb/src/ravendb
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
external_references:
  - path: https://docs.ravendb.net/7.1/client-api/faq/transaction-support
    why: durability, snapshot isolation and ConcurrencyException claims
  - path: https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview
    why: cluster-wide transactions and atomic guards
  - path: https://docs.ravendb.net/7.1/compare-exchange/overview
    why: compare-exchange semantics
  - path: https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview
    why: multi-master replication, transaction batches, conflict handling
---
# SUT analysis: RavenDB 7.2.7

Scope: only the components and data paths that the six guarantees in
[guarantees.md](guarantees.md) touch. All `file:line` references are at tag 7.2.7
(`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`) and relative to the reading clone `src/ravendb/`.
Deployment is in [deployment-topology.md](deployment-topology.md); tuning in [tuning.md](tuning.md);
the per-guarantee checks in [property-catalog.md](property-catalog.md).

## System at a glance

A RavenDB cluster is a set of `Raven.Server` processes. Two independent replication mechanisms run
between them over TCP 38888:

| Layer | What it stores | Consistency | Used by |
|---|---|---|---|
| **Rachis** (RavenDB's Raft) | cluster state: database records, topology, compare-exchange items, atomic guards, the cluster-wide transaction log | linearizable, majority commit | [Guarantee 2](guarantees.md#guarantee-2), [Guarantee 3](guarantees.md#guarantee-3), [Guarantee 6](guarantees.md#guarantee-6) |
| **Database replication** | documents (per database, every node a full replica) | multi-master, eventually consistent, conflicts resolved by change vectors | [Guarantee 1](guarantees.md#guarantee-1), [Guarantee 4](guarantees.md#guarantee-4), [Guarantee 5](guarantees.md#guarantee-5) |

Each node stores everything in **Voron** (its own B+tree storage engine with a write-ahead journal).
Documents are written by one **transaction merger** thread per database, which batches many
client requests into one Voron transaction.

## Client side: SaveChanges and the request executor

The workload uses the official .NET client (`src/Raven.Client`, same tree).

- **SaveChanges**: `DocumentSession.SaveChanges` (`src/Raven.Client/Documents/Session/DocumentSession.cs:87`,
  async at `AsyncDocumentSession.cs:180`) builds one batch with `BatchOperation.CreateRequest`
  and sends it with `RequestExecutor.Execute`. In `TransactionMode.ClusterWide` the batch is a
  `ClusterWideBatchCommand` (`Documents/Session/Operations/BatchOperation.cs:51`), otherwise a
  `SingleNodeBatchCommand` (`Documents/Commands/Batches/BatchCommand.cs:37`).
- **Idempotency of retries**: `ClusterWideBatchCommand` implements `IRaftCommand` and gets
  one `RaftUniqueRequestId` per command object (`BatchCommand.cs:16-19`); the executor adds it as
  `?raft-request-id=` to every attempt (`Http/RequestExecutor.cs:1524-1528`). Failover retries
  reuse the same command object, so the same id. Compare-exchange put and delete do the same
  (`Documents/Operations/CompareExchange/PutCompareExchangeValueOperation.cs:51,103`,
  `DeleteCompareExchangeValueOperation.cs:38,71`). **`SingleNodeBatchCommand` has no request id:**
  a failover retry of a plain `SaveChanges` is a new write on the next node.
- **Node choice**: `ChooseNodeForRequest` (`RequestExecutor.cs:626`). A command with
  `SelectedNodeTag` goes to that node only, with `nodeIndex == null`, so no failover
  (`RequestExecutor.cs:628-638`, `HandleServerDown` returns false at `:1720-1724`). Writes go to
  the preferred node (`:649-651`); reads follow `ReadBalanceBehavior` (`:654-663`: None, RoundRobin
  by session id, FastestNode).
- **Failover**: a timeout (`SendRequestToServer`, `:1120-1156`), a connection error
  (`HttpRequestException`, `:1159-1185`) or HTTP 408/502/503/504 (`HandleUnsuccessfulResponse`,
  `:1636-1640`) goes to `HandleServerDown` (`:1709-1765`), which marks the node failed, starts
  health checks and re-executes the **same command** on the next node. 410 Gone and 425 Too Early
  also move to another node (`:1603-1631`, `:1645-1662`). When every node has failed for that
  command, it throws `AllTopologyNodesDownException` (`:1316-1349`).
- **Timeouts**: `DocumentConventions.RequestTimeout` defaults to null (no per-request timeout;
  `Documents/Conventions/DocumentConventions.cs:411,616`); the HttpClient timeout is 12 h
  (`:356`). A paused server therefore hangs a request for a very long time unless the workload sets
  `RequestTimeout` (or per-batch `BatchOptions.RequestTimeout`, `BatchCommand.cs:63`).

## Server: single-node write path and durability

- **Batch endpoint**: `POST /databases/*/bulk_docs` →
  `AbstractBatchHandlerProcessorForBulkDocs.ExecuteAsync`
  (`src/Raven.Server/Documents/Handlers/Processors/Batches/AbstractBatchHandlerProcessorForBulkDocs.cs:47`);
  cluster-wide batches branch off at `:101`. A plain batch becomes a `MergedBatchCommand`
  (`Documents/Handlers/Batches/Commands/MergedBatchCommand.cs:21`, `ExecuteCmd` at `:57`).
- **Transaction merger**: `AbstractTransactionOperationsMerger.Enqueue`
  (`Documents/TransactionMerger/AbstractTransactionOperationsMerger.cs:109`) queues the command; the
  merger thread (`:152`, `MergeTransactionsOnce` at `:319`) executes many commands in one Voron
  write transaction, bounded by time and size (`:733-747`). With async commit
  (`MergeTransactionsWithAsyncCommit`, `:482`) transaction N is written to the journal while N+1 is
  being built; callers of N are notified only after `EndAsyncCommit` (`:648-652`,
  `NotifyOnThreadPool` at `:879`). The HTTP response is written after that notification.
- **Voron commit**: `LowLevelTransaction.Commit` (`src/Voron/Impl/LowLevelTransaction.cs:1137`) /
  `BeginAsyncCommitAndStartNewTransaction` (`:1187`) / `EndAsyncCommit` (`:1265`) all end in
  `CommitStage2_WriteToJournal` (`:1311`) → `WriteAheadJournal.WriteToJournal`
  (`src/Voron/Impl/Journal/WriteAheadJournal.cs:1731`) → `JournalWriter.Write`
  (`Impl/Journal/JournalWriter.cs:51`). The journal file is opened `O_DSYNC | O_DIRECT`
  (`src/Raven.Pal/src/posix/journal.c:45`), so each journal write is durable when it returns.
  Data-file flushing and journal recycling happen later, in the background.

## Server: cluster-wide transactions

- **Request**: `AbstractClusterTransactionRequestProcessor.ProcessAsync`
  (`Documents/Handlers/Processors/Batches/AbstractClusterTransactionRequestProcessor.cs:44`) reads
  `raft-request-id` (`:62`), builds a `ClusterTransactionCommand` whose task id is that request id,
  registers a waiter, and calls `ServerStore.SendToLeaderAsync` (`:79`). A follower forwards to the
  leader and retries until `Cluster.OperationTimeoutInSec` (15 s) unless the leader was reached
  (`Rachis/RachisConsensus.cs:961-1047`).
- **Commit on the leader**: `Leader.PutAsync` (`Rachis/Leader.cs:667`) →
  `RachisMergedCommand`. Before appending, it looks the request id up in the Raft log history
  (`Rachis/Commands/Leader.RachisMergedCommand.cs:105`): if the command is already committed it
  returns the stored result, if it is appended but not committed it waits on the existing entry,
  otherwise it appends (`:143`). The history is filled on every append, on leaders
  (`RachisConsensus.cs:1483`) and followers (`:1690`), and keeps `Cluster.LogHistoryMaxEntries`
  (2048) entries (`Rachis/RachisLogHistory.cs:102,139,498`).
- **Apply (every node)**: `ClusterStateMachine.Apply` (`ServerWide/ClusterStateMachine.cs:327`,
  dispatch at `:343`) → `ExecuteClusterTransaction` (`:1035`). It first validates and executes the
  compare-exchange part, including **atomic guards** (`ClusterTransactionCommand.ExecuteCompareExchangeCommands`,
  `ServerWide/Commands/ClusterTransactionCommand.cs:363`). `EnsureAtomicDocumentWrites` (`:444`)
  turns every document PUT/DELETE into a compare-exchange command on the key
  `rvn-atomic/<docId>`, with the expected index taken from the document's change vector (`TRXN`
  entry), or 0 when the client sent none, meaning "guard must not exist" (`:457-470`). Any
  mismatch returns errors and nothing is applied (`ClusterStateMachine.cs:1058-1076`); the request
  processor turns that into HTTP 409 and `ClusterTransactionConcurrencyException`
  (`AbstractClusterTransactionRequestProcessor.cs:130,159`). On success the document commands are
  saved into a per-database cluster-transaction queue in the Raft store (`SaveCommandsBatch`,
  `ClusterTransactionCommand.cs:665`).
- **Apply to the database**: each database has a cluster-transaction thread
  (`Documents/DocumentDatabase.cs:625`) that reads queued commands in batches of
  `Cluster.MaxClusterTransactionBatchSize` (256, `:648`; `ReadCommandsBatch`,
  `ClusterTransactionCommand.cs:915`) and runs them through the transaction merger as a
  `ClusterTransactionMergedCommand` (`DocumentDatabase.cs:736`; one by one on failure, `:800`).
  That command advances `LastCompletedClusterTransactionIndex`
  (`Documents/Handlers/Batches/Commands/ClusterTransactionMergedCommand.cs:181-183`,
  `Documents/DocumentsStorage.cs:814,827`) and completes the waiter (`DocumentDatabase.cs:893`), which
  releases the HTTP response (`AbstractClusterTransactionRequestProcessor.cs:139`).
- **Reads in a cluster-wide session**: a load of a missing document returns the document's atomic
  guard as an included compare-exchange value (`Documents/Handlers/Processors/Documents/DocumentHandlerProcessorForGet.cs:79-96`,
  `AbstractDocumentHandlerProcessorForGet.cs:217`), so the session can send the guard's index on
  a later create. `Store` of a new id without a load sends no change vector, i.e. index 0
  (`src/Raven.Client/Documents/Session/InMemoryDocumentSessionOperations.cs:882-893`). The read is
  taken against `ClusterWideTransactionIndexWaiter.LastIndex`, i.e. the last cluster
  transaction applied to the database.
- **Window between the two applies**: the Raft apply (guard written) and the database apply
  (document written) are different transactions on different threads. Between them the guard
  exists but the document doesn't. This window is the core of the cluster-transaction design.

## Server: compare-exchange

- **Request**: `CompareExchangeHandlerProcessorForPutCompareExchangeValue`
  (`Web/System/Processors/CompareExchange/CompareExchangeHandlerProcessorForPutCompareExchangeValue.cs:53`)
  sends an `AddOrUpdateCompareExchangeCommand` through Raft and reports
  `Successful = (result.Index == raftIndex)`; delete is the same (`...ForDeleteCompareExchangeValue.cs:42`).
- **Apply**: `ClusterStateMachine.ExecuteCompareExchange` (`ServerWide/ClusterStateMachine.cs:3269`,
  dispatch `:555`). `AddOrUpdateCompareExchangeCommand.ExecuteInternal`
  (`ServerWide/Commands/CompareExchangeCommands.cs:347`): if the key exists, update only when the
  sent index equals the stored index (`:369`), otherwise return the current value and index; if
  absent, create only when the sent index is 0 (`:388-398`). Delete
  (`RemoveCompareExchangeCommand.ExecuteInternal`, `:244`) removes only on an index match and
  writes a tombstone (`:262-275`). Expired items count as absent in validation (`:433-445`).
- The same `Validate` path (`:148`) is used for compare-exchange commands inside cluster-wide
  transactions, so explicit compare-exchange and atomic guards share code.

## Rachis: election, commit, apply

- **Election timeout**: `Cluster.ElectionTimeoutInMs` = 300 ms
  (`Config/Categories/ClusterConfiguration.cs:12-15`, applied at `Rachis/RachisConsensus.cs:299`).
  A follower that hears nothing from the leader for one timeout becomes candidate
  (`SwitchToCandidateStateOnTimeout`, `RachisConsensus.cs:1077`; `Rachis/Candidate.cs:45`); a winner calls
  `SwitchToLeaderState` (`RachisConsensus.cs:937`). A leader steps down when it hasn't heard from a
  majority within one election timeout (`Rachis/Leader.cs:561-570`).
- **Commit**: the leader advances its commit index to the highest index on a majority of voters
  (`OnVoterConfirmation`, `Leader.cs:478`, `GetMaxIndexOnQuorum` at `:498`) and applies via
  `LeaderApplyCommand` → `RachisStateMachine.Apply` (`Rachis/RachisStateMachine.cs:36`). Followers
  apply in `ApplyLeaderStateToLocalState` (`Rachis/Follower.cs:277`) after log-length negotiation
  (`:331`); a follower too far behind gets a snapshot (`:410`).
- **Log truncation**: the leader truncates below the lowest index applied on every node
  (`Rachis/Commands/LowestIndexUpdateCommand.cs:23`, `RachisConsensus.cs:1521`); followers truncate
  as instructed (`Rachis/Commands/FollowerApplyCommand.cs:83`). With 3 nodes and one down, the log
  is not truncated past the down node, so a returning node normally catches up by entries.
- **Leader change and in-flight commands**: on dispose, entries already committed get their
  result; the rest get `NotLeadingException` or cancellation (`Leader.cs:737-770`). The client sees
  an error although the entry may still commit under the next leader. That outcome is ambiguous.

## Database replication

- **Topology and connections**: `ReplicationLoader` (`Documents/Replication/ReplicationLoader.cs`)
  keeps one outgoing handler per other member. A failed connection is retried with exponential
  backoff from 1 s, doubling, capped by `Replication.RetryMaxTimeoutInSec` (300 s)
  (`Documents/Replication/ConnectionShutdownInfo.cs:43-51`), checked by a timer every
  `Replication.RetryReplicateAfterInSec` (15 s) (`ReplicationLoader.cs:113-115,1116`).
- **Outgoing**: `ReplicationDocumentSenderBase.ExecuteReplicationOnce`
  (`Documents/Replication/Senders/ReplicationDocumentSenderBase.cs:104`) sends items after the last
  etag the destination acknowledged. A batch is cut only at a transaction boundary
  (`TransactionMarker`, `:809-821`), so one transaction's items arrive together; limits are
  `Replication.MaxItemsCount` and `MaxSizeToSendInMb` (`:856`).
- **Incoming**: `IncomingReplicationHandler.MergedDocumentReplicationCommand`
  (`Documents/Replication/Incoming/IncomingReplicationHandler.cs:209`, `ExecuteCmd` at `:274`) applies
  a received batch in one merged transaction. Per document it compares change vectors
  (`:467-526`): `Update` overwrites, `AlreadyMerged` skips, `Conflict` goes to the conflict manager.
- **Conflict resolution**: `ConflictManager.HandleConflictForDocument`
  (`Documents/Replication/ConflictManager.cs:31`): identical content resolves silently (`:46`), then a
  per-collection script if configured, and by default **resolve to latest** by last-modified time
  (`:79-94`, `ResolveConflictOnReplicationConfigurationChange.ResolveToLatest` at `:464`). So two
  acknowledged writes to the same document on different nodes leave one survivor; that is
  documented behaviour, not data loss.
- **Change vectors**: each document's change vector lists `<node tag>:<etag>-<database id>` per
  writer, plus a `TRXN` entry for cluster-wide writes. Equal change vectors on two nodes mean the
  same version.

## Cluster observer and rehab

- `ClusterObserver` (`ServerWide/Maintenance/ClusterObserver.cs:36`, `AnalyzeLatestStats` at `:164`)
  runs on the leader and updates database topology through `DatabaseTopologyUpdater`.
- A member that stops reporting for `Cluster.TimeBeforeMovingToRehabInSec` (60 s default; 15 s in
  [tuning.md](tuning.md)) is moved to rehab (`DatabaseTopologyUpdater.cs:119-136`, `TryMoveToRehab`
  at `:473`). A rehab node is no longer a member, so clients normally stop routing to it once their topology refreshes.
- A rehab or promotable node is promoted back once it has caught up with a mentor
  (`TryPromote`, `:349,597`; `TryGetMentorNode`, `:581`). With `TimeBeforeAddingReplicaInSec`
  the observer may add a replacement replica; with 3 servers and replication factor 3 there is no
  spare node, so it only moves nodes between member and rehab.

## Attack surfaces for these guarantees

- **Ambiguous acknowledgement on failover** (Guarantees 1, 2, 3): a client timeout or connection
  reset after the server committed; the executor's retry on another node; a leader change between
  append and commit. Idempotency differs by command type (see above).
- **Two-phase cluster-transaction apply** (Guarantee 2): guard committed in Raft, document applied
  later by a separate thread; reads in between, a leader change in between, a node restart in
  between (the queue is replayed from `LastCompletedClusterTransactionIndex`).
- **Compare-exchange under leader change** (Guarantee 3): request-id dedup across leaders, results
  for retried commands, history window of 2048 entries.
- **Replication batching and conflicts** (Guarantees 4 and 5): a transaction split across batches,
  conflict resolution of multi-document transactions, reconnect backoff after long partitions.
- **Recovery** (Guarantee 6): election storms with 300 ms timeouts under network faults; rehab
  and promotion; client topology refresh and failed-node health checks.
