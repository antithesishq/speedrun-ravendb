---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# recovers-after-faults: evidence

[Guarantee 6](../guarantees.md#guarantee-6) (recovers after faults). Catalog entry:
[property-catalog.md](../property-catalog.md#recovers-after-faults--recovers-after-faults).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

No documented recovery time. [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview):
"Data is highly available as Reads & Writes can be done on any cluster node." The 120 s window is
our inference, justified below.

## Documented and coded recovery behaviour

| Mechanism | Value | Where |
|---|---|---|
| Raft election timeout | 300 ms (`Cluster.ElectionTimeoutInMs`) | `src/Raven.Server/Config/Categories/ClusterConfiguration.cs:12-15`, `Rachis/RachisConsensus.cs:299,1077` |
| Leader steps down without a majority | within one election timeout | `src/Raven.Server/Rachis/Leader.cs:561-570` |
| Follower forwards a Raft command to the leader, waiting for one | up to `Cluster.OperationTimeoutInSec` = 15 s | `ClusterConfiguration.cs:42-45`, `Rachis/RachisConsensus.cs:961-1047` |
| Cluster TCP timeout | 15 s (`Cluster.TcpTimeoutInMs`) | `ClusterConfiguration.cs:72-75` |
| Move unresponsive member to rehab | 60 s default, 15 s in [tuning.md](../tuning.md) | `ClusterConfiguration.cs:60-63`, `ServerWide/Maintenance/DatabaseTopologyUpdater.cs:119-136` |
| Rotate preferred node | 5 s (`Cluster.TimeBeforeRotatingPreferredNodeInSec`) | `ClusterConfiguration.cs:66-69` |
| Client failover | immediate, to the next node in the topology, same command | `src/Raven.Client/Http/RequestExecutor.cs:1709-1765` |
| Client per-request timeout | none by default; workload sets 15 s | `src/Raven.Client/Documents/Conventions/DocumentConventions.cs:411,616`; HttpClient 12 h at `:356` |
| Client marks a node failed and health-checks it in the background | until it answers | `RequestExecutor.cs:1743` (`SpawnHealthChecks`) |
| All nodes failed for one command | `AllTopologyNodesDownException` | `RequestExecutor.cs:1316-1349` |

A plain document write needs only one reachable database member (multi-master), not a Raft
leader. So after faults stop, the expected recovery is: the client's next attempt reaches a live
node within one request timeout (15 s), even if the topology lists a dead node first. Elections
take well under a second at 300 ms. Even a worst case of a request timeout per node (3 × 15 s)
plus a rehab cycle (15 s) is about 60 s, so 120 s leaves margin without being so long that a real
outage would pass.

## Client semantics the checker must respect

- **Use a fresh `DocumentStore`** with all three URLs, so a stale topology cache from the fault
  period doesn't carry over.
- **Each attempt uses a new probe id**; a failed attempt's probe may or may not exist and is never
  checked.
- **The read goes to the preferred node** (`ReadBalanceBehavior.None`, `RequestExecutor.cs:656-657`),
  normally the one that took the write; if failover moved it, the read can miss a just-written
  probe because of replication lag. Retry the read for a few seconds before counting the attempt
  as failed, within the same 120 s budget.
- **Sleep 2 s between attempts**; don't busy-loop.
- **Precondition**: every server terminated during the run is running again when faults stop. With
  two of three servers down there is no majority, and only single-node document writes on the
  survivor could work.

## Known closed issues

None researched for this property in this pass.
