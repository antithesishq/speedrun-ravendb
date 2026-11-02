---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# replicas-converge: evidence

[Guarantee 5](../guarantees.md#guarantee-5) (replicas converge). Catalog entry:
[property-catalog.md](../property-catalog.md#replicas-converge--replicas-converge).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

[Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview):
"that write will be recorded and automatically replicated to all other nodes in the
database-group"; if replication fails the node "will still accept that 'write action' and send it
later".

## Code path

| Step | Where |
|---|---|
| One outgoing handler per other member; reconnect queue checked by a timer every `Replication.RetryReplicateAfterInSec` (15 s) | `src/Raven.Server/Documents/Replication/ReplicationLoader.cs:113-115,1100-1130` |
| Reconnect backoff: starts at 1 s, doubles per failure, capped at `Replication.RetryMaxTimeoutInSec` (300 s); reset on success | `src/Raven.Server/Documents/Replication/ConnectionShutdownInfo.cs:11-51`, `ReplicationLoader.cs:1852-1857,1888` |
| Sender resumes from the destination's last accepted etag and change vector | `src/Raven.Server/Documents/Replication/Senders/ReplicationDocumentSenderBase.cs:104-131` |
| Receiver merges by change vector; conflicts resolved to latest by default | `src/Raven.Server/Documents/Replication/Incoming/IncomingReplicationHandler.cs:467-526`, `Documents/Replication/ConflictManager.cs:79-94` |
| Rehab and promotion by the cluster observer | `src/Raven.Server/ServerWide/Maintenance/DatabaseTopologyUpdater.cs:119-136,349,473,581,597` |
| Defaults | `src/Raven.Server/Config/Categories/ReplicationConfiguration.cs:24-37` |

## Convergence window

- A partition lasting long enough for several failed connection attempts pushes a destination's
  backoff to 2, 4, 8, ... up to 300 s (`ConnectionShutdownInfo.OnError`). After the partition
  heals, the next attempt can be up to 300 s away, plus up to 15 s of timer granularity. So with
  production defaults, convergence after faults stop can take about 315 s even when nothing is
  wrong.
- With `Replication.RetryMaxTimeoutInSec` = 30 (proposed in [tuning.md](../tuning.md)), the worst
  case is about 45 s, and a 120 s bound plus margin is safe.
- The phase-1 bound is therefore 360 s with defaults, or 120 s with the tuning. A bound shorter
  than the backoff cap is a false positive waiting to happen.

## Client semantics the checker must respect

- **Per-node reads**: use a command with `SelectedNodeTag` (no failover, `src/Raven.Client/Http/RequestExecutor.cs:628-638`)
  or a per-node `DocumentStore` with `DisableTopologyUpdates = true`. `GetStatisticsOperation` gives
  the count and database change vector; `GetDocumentsCommand(start, pageSize)`
  (`src/Raven.Client/Documents/Commands/GetDocumentsCommand.cs:42`) pages all documents with their
  `@change-vector` metadata.
- **What to compare**: identical `id → change vector` maps across the three nodes, no entries in
  the conflicts endpoint, and every acknowledged id present on every node. Database change vectors
  can legitimately differ in entries for nodes that wrote nothing new, so document-level
  comparison is the verdict; statistics are just the cheap convergence signal.
- **Ambiguous writes**: a timed-out write may exist or not; either way it must be the same on all
  nodes. A plain `SaveChanges` retried by executor failover may exist with two writers' change
  vectors merged; still identical across nodes after convergence.
- **Exclude system documents** (`Raven/Hilo/*` and the like) only if they differ for a documented
  reason; HiLo conflicts are handled separately (`ConflictManager.cs:40-44`).
- **Rehab**: if a node is still in rehab when phase 1 starts, it still receives replication from
  its mentor; the check waits for convergence, not for promotion.

## Known closed issues

None researched for this property in this pass.
