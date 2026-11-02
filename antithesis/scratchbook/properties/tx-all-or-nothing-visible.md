---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# tx-all-or-nothing-visible: evidence

[Guarantee 4](../guarantees.md#guarantee-4) (transactions are all-or-nothing to readers). Catalog
entry: [property-catalog.md](../property-catalog.md#tx-all-or-nothing-visible--transactions-are-all-or-nothing-to-readers).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

- [Saving changes](https://docs.ravendb.net/7.1/client-api/session/saving-changes): "Either all operations will be saved as a single, atomic transaction or none of them will be."
- [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): "_Snapshot_ isolation for read operations".
- [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview): modifications in the same transaction "will always be replicated to the destination in a single batch".

## Code path

| Step | Where |
|---|---|
| One `SaveChanges` = one batch command = one merged command, executed inside one Voron write transaction | `src/Raven.Server/Documents/Handlers/Batches/Commands/MergedBatchCommand.cs:57`, `Documents/TransactionMerger/AbstractTransactionOperationsMerger.cs:319` |
| Last-modified time is taken per put (`DocumentDatabase.Time.GetUtcNow()`) | `src/Raven.Server/Documents/DocumentPutAction.cs:121`, `Documents/DocumentsStorage.cs:2142-2150` |
| Replication sender cuts batches only at transaction boundaries | `src/Raven.Server/Documents/Replication/Senders/ReplicationDocumentSenderBase.cs:809-821` (`TransactionMarker`), limits `:856` |
| Receiver applies one batch in one merged transaction; per document `Update` / `AlreadyMerged` / `Conflict` | `src/Raven.Server/Documents/Replication/Incoming/IncomingReplicationHandler.cs:209,274,467-526` |
| Conflicts: identical content, then script, then resolve-to-latest by last-modified (default) | `src/Raven.Server/Documents/Replication/ConflictManager.cs:31,46,79-94`, `ResolveConflictOnReplicationConfigurationChange.cs:464` |
| Load by ids: one GET, documents read in one read transaction | `src/Raven.Server/Documents/Handlers/Processors/Documents/DocumentHandlerProcessorForGet.cs:79-88` |
| Cluster-wide variant: queued commands applied to the database in batches by one merged command | `src/Raven.Server/Documents/DocumentDatabase.cs:704,736` |

## Client semantics the checker must respect

- **Node pinning**: `ChooseNodeForRequest` sends a command with `SelectedNodeTag` to that node only,
  with no failover (`src/Raven.Client/Http/RequestExecutor.cs:628-638`, `:1720-1724`). Alternatively a
  `DocumentStore` per node with `Conventions.DisableTopologyUpdates = true`
  (`src/Raven.Client/Documents/Conventions/DocumentConventions.cs:1072`) and a single URL keeps all its
  sessions on that node. `ReadBalanceBehavior.RoundRobin` spreads sessions over nodes by session id
  (`RequestExecutor.cs:659-660`) but hides which node answered, so explicit pinning is better for
  attributing a violation to a node.
- **Replication lag is allowed**: a node may show an older stamp than the latest acknowledged one.
  Only mixing is a violation.
- **Ambiguous writes**: a timed-out transaction may be applied (possibly twice, on two nodes, after
  executor failover: `SingleNodeBatchCommand` has no request id). Each attempt writes the whole
  group with the same stamp, so either way readers see whole transactions.
- **Concurrent writers to one group would be a false positive**: last-modified is per put, and
  resolve-to-latest compares per document, so two overlapping transactions on different nodes
  could leave doc 0 from one and doc 1 from the other. That follows from the documented
  resolve-to-latest policy, so the workload keeps one writer per group.
- **Plain groups written through several nodes are resolve-to-latest territory, even with one
  writer** (found in iterate-4, [false-positives.md](../false-positives.md#plain-group-mixed-by-clock-step),
  [adversarial review](../adversarial/replica-shows-partial-transaction.md)). One writer that waits for
  each acknowledgement does not order its transactions for RavenDB: if transaction k+1 of a plain group goes
  to a node that hasn't yet received transaction k, the two versions are concurrent, and resolve-to-latest
  picks per document by `@last-modified`, which follows each server's wall clock. An Antithesis clock step
  back mid-transaction then legitimately leaves the group mixed (RavenDB documents that this default can lose
  updates). So every transaction of a plain group is written through **one home node**, drawn when the
  group is created (a per-node store, failover off). All its versions then descend from one another in
  change-vector order and never conflict, whatever the clocks do. If the home node fails (unknown outcome,
  unreachable), the writer abandons the group (retry style first re-sends the identical transaction to the
  same home node) and starts a fresh one; a plain group never moves. Reads still go to any node.
  Cluster-wide groups have no home node: they are ordered by Raft and carry one change vector everywhere,
  so they keep using the failover-capable store and any node. What the property claims is unchanged: a
  read sees all of a transaction or none of it. Only how writes are routed changed.
- **Queries**: an index may be stale, so a query can return fewer documents of a group; only stamp
  consistency among returned documents is checked. `LoadStartingWith` reads storage directly
  (no index) and gets the full count check.
- **HTTP cache**: the client caches GETs and revalidates by change vector (304); a 304 still
  reflects the server's current state, so caching doesn't hide anything, but disabling it
  (`MaxHttpCacheSize = 0`) keeps reads simple to reason about.

## Known closed issues

None researched for this property in this pass.
