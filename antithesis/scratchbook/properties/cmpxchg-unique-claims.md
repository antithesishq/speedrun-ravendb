---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# cmpxchg-unique-claims: evidence

[Guarantee 3](../guarantees.md#guarantee-3) (compare-exchange claims are unique). Catalog entry:
[property-catalog.md](../property-catalog.md#cmpxchg-unique-claims--compare-exchange-claims-are-unique).
All paths are at 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), relative to `src/ravendb/`.

## Claim

[Compare-exchange overview](https://docs.ravendb.net/7.1/compare-exchange/overview): "atomic
updates, version-based conflict prevention, and Raft-based consistency"; used to "enforce
uniqueness across all cluster nodes".

## Code path

| Step | Where |
|---|---|
| Client put / delete commands are `IRaftCommand`s with one request id per command object | `src/Raven.Client/Documents/Operations/CompareExchange/PutCompareExchangeValueOperation.cs:51,103`, `DeleteCompareExchangeValueOperation.cs:38,71` |
| Server handler sends through Raft and reports `Successful = (result.Index == raftIndex)` | `src/Raven.Server/Web/System/Processors/CompareExchange/CompareExchangeHandlerProcessorForPutCompareExchangeValue.cs:53`, `CompareExchangeHandlerProcessorForDeleteCompareExchangeValue.cs:42` |
| Leader dedup by request id | `src/Raven.Server/Rachis/Commands/Leader.RachisMergedCommand.cs:105-143` |
| Apply: dispatch and execute | `src/Raven.Server/ServerWide/ClusterStateMachine.cs:555,3269` |
| Put: update only if the sent index equals the stored index; create only if the sent index is 0 | `src/Raven.Server/ServerWide/Commands/CompareExchangeCommands.cs:347-405` (`:369`, `:388-398`) |
| Delete: only on index match; writes a tombstone | `CompareExchangeCommands.cs:244-290` |
| Validation used inside cluster-wide transactions (expired items count as absent) | `CompareExchangeCommands.cs:148,309-318,433-445` |
| Client result | `src/Raven.Client/Documents/Operations/CompareExchange/CompareExchangeResult.cs:26-42` |

Each successful operation produces a new Raft index, unique and increasing cluster-wide. That
index is the structural order the checker uses; an item's index never repeats, so there is no
ABA problem.

## Client semantics the checker must respect

- **Definite rejection**: `Successful == false`; the result carries the current index and value.
  For a create with index 0 on an existing key, the current value is returned; for an update or
  delete with a stale index, likewise.
- **Retries are deduplicated**: the executor re-sends the same command object (same request id)
  on failover; a duplicate returns the original `(index, result)`, and `Successful` is computed
  from that, so a retried success still reads as success.
- **Ambiguous**: any exception (`TimeoutException`, connection errors, `AllTopologyNodesDownException`,
  `NotLeadingException`, `NoLeaderException`, 5xx). The operation may have produced a new index.
  The checker records its expected index and value owner, and lets it explain any state reachable
  from that expected index.
- **Reads**: `GetCompareExchangeValueOperation` reads the local node's Raft state, which may lag
  the leader. A read's `(index, value)` is only used as the expected index of the next operation;
  a stale read just makes that operation fail, which is correct behaviour.
- **Expiration**: don't set `@expires` metadata; expired items validate as absent.

## Known closed issues

- [RavenDB-20762](https://issues.hibernatingrhinos.com/issue/RavenDB-20762), cited in
  `Leader.RachisMergedCommand.cs` next to the code that handles "the same command sent multiple
  times (multiple attempts)" and blittable results. Not researched further in this pass.
