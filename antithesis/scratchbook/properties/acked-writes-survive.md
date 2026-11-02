---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# acked-writes-survive: evidence

[Guarantee 1](../guarantees.md#guarantee-1) (acknowledged writes survive). Catalog entry:
[property-catalog.md](../property-catalog.md#acked-writes-survive--acknowledged-writes-survive).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

- [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): "If an operation has been completed successfully, it is fsync'ed to disk."
- [Saving changes](https://docs.ravendb.net/7.1/client-api/session/saving-changes): "it is guaranteed that all changes are persisted in the database."

## Code path

| Step | Where |
|---|---|
| `SaveChanges` builds one `SingleNodeBatchCommand` | `src/Raven.Client/Documents/Session/DocumentSession.cs:87`, `Documents/Session/Operations/BatchOperation.cs:51`, `Documents/Commands/Batches/BatchCommand.cs:37` |
| Request executor picks the preferred node, fails over on error | `src/Raven.Client/Http/RequestExecutor.cs:626-651`, `:1709-1765` |
| `bulk_docs` handler → `MergedBatchCommand` | `src/Raven.Server/Documents/Handlers/Processors/Batches/AbstractBatchHandlerProcessorForBulkDocs.cs:47`, `Documents/Handlers/Batches/Commands/MergedBatchCommand.cs:57` |
| Transaction merger batches commands; callers notified after the commit completes | `src/Raven.Server/Documents/TransactionMerger/AbstractTransactionOperationsMerger.cs:109,319,482,648-652,879` |
| Voron commit → journal write | `src/Voron/Impl/LowLevelTransaction.cs:1137,1187,1265,1311`, `src/Voron/Impl/Journal/WriteAheadJournal.cs:1731`, `src/Voron/Impl/Journal/JournalWriter.cs:51` |
| Journal opened `O_DSYNC \| O_DIRECT` (falls back to `O_DSYNC` only) | `src/Raven.Pal/src/posix/journal.c:45-47` |

The response is written only after the merger notifies the command, which happens after
`EndAsyncCommit` for async-committed transactions, so an acknowledged batch has had its journal
write return under `O_DSYNC`. Recovery on restart replays the journal.

## Client semantics the checker must respect

- **No per-request timeout by default**: `DocumentConventions.RequestTimeout` is null
  (`src/Raven.Client/Documents/Conventions/DocumentConventions.cs:411,616`); the HttpClient timeout is
  12 h (`:356`). The workload sets `RequestTimeout` (about 15 s).
- **Timeout means ambiguous.** When the per-request timeout fires, the executor records the node
  as failed and **re-sends the same batch to the next node** (`RequestExecutor.cs:1120-1156` →
  `HandleServerDown` `:1709-1765`). The first node may have committed it too.
- **A plain batch is not idempotent across failover.** `SingleNodeBatchCommand` carries no request
  id (only `ClusterWideBatchCommand` implements `IRaftCommand`, `BatchCommand.cs:16-19`). A failover
  retry is a second write on another node; for a PUT without a change vector this produces the
  same content twice with different change vectors, later merged by replication (identical-content
  conflicts resolve silently, `src/Raven.Server/Documents/Replication/ConflictManager.cs:46`).
  Write-once documents with fixed content make this harmless for the checker.
- **Optimistic concurrency is ambiguous after failover.** If a write carries an expected change
  vector, a failover retry on a node that lacks the first attempt's result can fail with
  `ConcurrencyException` although the first attempt committed. The workload doesn't use expected
  change vectors for this property.
- **Connection errors and 408/502/503/504** fail over the same way (`RequestExecutor.cs:1159-1185`,
  `:1636-1640`); `AllTopologyNodesDownException` (`:1316-1349`) is ambiguous: some node may have
  applied the batch before failing.
- **Read-after-write**: a read may go to a different node than the write (failover, or
  `ReadBalanceBehavior`), and replication is asynchronous, so an in-run read of a just-acknowledged
  document can miss it on another node without any loss. The in-run check retries the read on the
  acknowledging node, or treats a miss as "not yet" and leaves the verdict to the end-of-run check.

## Failure scenario

The node acknowledges, the client records success, the node is killed; after restart the
document is gone from that node and never reached the others: an acknowledged write lost.

## Known closed issues

None researched for this property in this pass.
