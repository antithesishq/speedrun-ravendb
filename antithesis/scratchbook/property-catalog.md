---
sut_path: /home/exedev/ravendb/src/ravendb
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
external_references:
  - path: https://docs.ravendb.net/7.1/client-api/faq/transaction-support
    why: durability, snapshot isolation and ConcurrencyException claims
  - path: https://docs.ravendb.net/7.1/client-api/session/saving-changes
    why: SaveChanges atomicity and persistence claims
  - path: https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview
    why: cluster-wide transactions and atomic guards
  - path: https://docs.ravendb.net/7.1/compare-exchange/overview
    why: compare-exchange semantics
  - path: https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview
    why: multi-master replication, transaction batches, conflicts
---
# Property catalog: RavenDB 7.2.7

One property per guarantee in [guarantees.md](guarantees.md), same slugs. Code paths are in
[sut-analysis.md](sut-analysis.md); the evidence for each property is in `properties/<slug>.md`.

| Guarantee | Slug | Type | Priority | Status |
|---|---|---|---|---|
| [Guarantee 1](guarantees.md#guarantee-1) | [acked-writes-survive](#acked-writes-survive--acknowledged-writes-survive) | Safety | High (rank 1) | implemented (awaiting first run) |
| [Guarantee 2](guarantees.md#guarantee-2) | [cluster-tx-no-lost-update](#cluster-tx-no-lost-update--cluster-wide-transactions-are-conflict-free) | Safety | High (rank 2) | implemented (awaiting first run) |
| [Guarantee 3](guarantees.md#guarantee-3) | [cmpxchg-unique-claims](#cmpxchg-unique-claims--compare-exchange-claims-are-unique) | Safety | High (rank 3) | implemented (awaiting first run) |
| [Guarantee 4](guarantees.md#guarantee-4) | [tx-all-or-nothing-visible](#tx-all-or-nothing-visible--transactions-are-all-or-nothing-to-readers) | Safety | Medium (rank 4) | implemented (awaiting first run) |
| [Guarantee 5](guarantees.md#guarantee-5) | [replicas-converge](#replicas-converge--replicas-converge) | Liveness / Safety | Medium (rank 5) | implemented (awaiting first run) |
| [Guarantee 6](guarantees.md#guarantee-6) | [recovers-after-faults](#recovers-after-faults--recovers-after-faults) | Liveness | Medium (rank 6) | implemented |

## Rules every checker follows

- **Three outcomes per client operation.** *Acknowledged*: the call returned success.
  *Rejected*: the server answered with a definite refusal before applying anything (HTTP 409
  `ConcurrencyException` / `ClusterTransactionConcurrencyException`, compare-exchange
  `Successful == false`). *Ambiguous*: anything else: `TimeoutException`, `RavenTimeoutException`,
  `HttpRequestException`, `AllTopologyNodesDownException`, `NoLeaderException`,
  `NotLeadingException`, `DatabaseDisabledException`, any 5xx, a cancelled task. An ambiguous
  operation may or may not have taken effect, and every checker allows both.
- **Client retries are not app retries.** The request executor fails over by re-sending the same
  command object. For cluster-wide batches and compare-exchange this carries the same
  `raft-request-id`, and the leader deduplicates it; for a plain `SaveChanges` it doesn't, and the
  batch may be applied on two nodes (details in each evidence file). The workload never blindly
  re-runs an ambiguous operation with a new identity; where it retries, it reuses the operation's
  own identity (same document id or ledger id), so at most one attempt can take effect.
- **Set `RequestTimeout`.** The client's default per-request timeout is none (12 h HttpClient
  timeout), so a paused server would hang the workload. Use about 15 s on every store.
- **Order by structure, not time.** Raft indexes (compare-exchange results), document existence
  and per-operation ids give the order. No wall-clock comparisons in any checker.
- **Records.** Each test command keeps its own outcome records in memory and checks what it can
  itself. Only the end-of-run checks ([Guarantee 2](guarantees.md#guarantee-2),
  [Guarantee 3](guarantees.md#guarantee-3), [Guarantee 5](guarantees.md#guarantee-5)) need records of
  other commands, written as append-only JSON lines to a shared volume, one file per command
  instance, flushed before the next operation starts.

## Properties

### acked-writes-survive — Acknowledged writes survive

| | |
|---|---|
| **Type** | Safety |
| **Property** | Once `SaveChanges` returns success, every change in it is on disk and survives a crash and restart of the server that acknowledged it. |
| **Invariant** | Writers create **write-once** documents `durable/<cmd>-<n>` (unique id per write, content includes the id and a checksum) with ordinary single-node sessions, and record acknowledged ids. A checker in the same command, and an `eventually_` check after faults stop, reads every acknowledged id (retrying on ambiguous read errors until the read succeeds, any node) and asserts `Always`: the document exists and its content matches what was written. Ambiguous writes are never checked (they may exist or not; if a failover retry applied them twice, the content is identical). `Sometimes`: an acknowledged write was read back after a server it was acknowledged by was killed and restarted. `Always` fits because one missing acknowledged document is a broken promise. |
| **Antithesis Angle** | Node kill and restart right after the journal write and before replication; pause of the acknowledging node; network partition of the client right after the server committed (ambiguous, must not count as acknowledged). Exercises the transaction merger's async commit, `O_DSYNC` journal writes and journal recovery on restart. |
| **Why It Matters** | "ACID" and "fsync'ed to disk" are RavenDB's headline promises; lost acknowledged data is the incident every database user fears. |
| **Priority** | High (rank 1) |
| **Status** | implemented (awaiting first run): `parallel_driver_acked_writes_failover`, `parallel_driver_acked_writes_retry`, `eventually_acked_writes_survive` (`antithesis/test/workload/AckedWrites.cs`); acknowledged/ambiguous outcomes recorded on the shared `ledger` volume (`/ledger/acked-writes-survive/`). Assertions listed in `assertion-map.json`. The `Sometimes` "read back after the acknowledging server was killed and restarted" is not implemented: it would need the workload to know a fault happened; replaced by client-observable reach claims (failover observed via `OnFailedRequest`, re-send after an unknown outcome, miss on the serving node). |
| **Guarantee** | `guarantee-1` |

**Open Questions:**

- [open] The `eventually_` read goes to any node; a document lost locally but replicated before the crash still reads back. Per-node presence is checked by [replicas-converge](#replicas-converge--replicas-converge), which closes that gap after convergence.

### cluster-tx-no-lost-update — Cluster-wide transactions are conflict-free

| | |
|---|---|
| **Type** | Safety |
| **Property** | Two cluster-wide transactions that modify the same document never both succeed: each acknowledged cluster-wide transaction is applied exactly once, and a conflicting one fails with a `ConcurrencyException`. |
| **Invariant** | All operations use `TransactionMode.ClusterWide` sessions. **Open account**: `Store(new Account{Balance = B0, OpenedBy = opId}, "accounts/<k>")` with `k` from a small shared pool (about 8 ids), so concurrent opens of the same id happen naturally (half the time after a `Load` that returned null, half without a load). **Transfer**: load two existing accounts, move an amount, and in the same transaction create `ledger/<transferId>` (unique per transfer, recording from, to, amount). An app-level retry of a transfer reuses its `transferId`, so at most one attempt can apply. Checks: (1) `Always`, per account id, at most one open is acknowledged (two acknowledged opens of one id is a violation by itself). (2) `Always`, in-run: one `Load` of all pool ids (one request, one node, one snapshot) gives `sum(Balance) == B0 × (number of accounts present)`. (3) End of run, after faults stop and a cluster-wide read succeeds: each present account's `OpenedBy` is an acknowledged or ambiguous open of that id, and equals the acknowledged open if there is one; every acknowledged open's account exists; every acknowledged transfer's ledger entry exists; no ledger entry exists for a transfer whose every attempt was rejected; and each account's balance equals `B0 + Σ` of the amounts of ledger entries that exist for it. Ambiguous opens and transfers are resolved by structure (account `OpenedBy`, ledger existence), never assumed. `Sometimes`: two opens of the same id raced and one was rejected; a transfer was rejected with `ConcurrencyException`; an ambiguous transfer turned out applied, and one turned out not applied. |
| **Antithesis Angle** | Leader kill or partition between Raft commit and database apply; pause of the database's cluster-transaction thread's node; client timeout and executor failover with the same `raft-request-id`; leader change while a request is forwarded from a follower; races between clients on the same account ids. Exercises atomic guards, Raft log-history deduplication and `LastCompletedClusterTransactionIndex`. |
| **Why It Matters** | Cluster-wide transactions are the mode RavenDB sells as conflict-free, for money-like data; a lost update or double create silently breaks it. |
| **Priority** | High (rank 2) |
| **Status** | implemented (awaiting first run): `parallel_driver_cluster_tx_failover`, `parallel_driver_cluster_tx_retry`, `eventually_cluster_tx_consistent` (`antithesis/test/workload/ClusterTx.cs`); intent and outcome of every attempt recorded on the shared `ledger` volume (`/ledger/cluster-tx-no-lost-update/`). In-run, every transfer's pool load is the snapshot check, and each worker checks the creator of accounts it opened. A 409 is a definite rejection only when the client sent the batch once (counted with `OnBeforeRequest`); after a client re-send it is treated as unknown, which sidesteps the open question below. Assertions listed in `assertion-map.json`. |
| **Guarantee** | `guarantee-2` |

**Open Questions:**

- [open] Whether the "no ledger entry for a rejected transfer" check is safe when the executor retried internally: by reading the code, a deduplicated retry returns the original result, so a 409 should be definite. If it fires, review it as a possible false positive first.

### cmpxchg-unique-claims — Compare-exchange claims are unique

| | |
|---|---|
| **Type** | Safety |
| **Property** | A compare-exchange key created with "only if absent" is granted to at most one client, and an update or delete succeeds only if the item's index still matches the one the client read. |
| **Invariant** | Keys `claims/<k>` from a small pool (about 5). Operations: **claim** `PutCompareExchangeValueOperation(key, {owner = opId}, 0)`; **update** read `(index, value)` then put with that index; **release** `DeleteCompareExchangeValueOperation(key, index)`. A successful result carries the Raft index it produced; every operation also records the index it expected. A **generation** of a key is its life from a successful create to a successful delete. Checks, per key, ordered by Raft index (structure, not time): (1) `Always`: no two acknowledged successes expected the same non-zero index (each index is consumed at most once). (2) `Always`: between two acknowledged creates with produced indexes `r1 < r2` there is an acknowledged delete with expected index in `[r1, r2)` or an ambiguous delete whose expected index is in that range, so at most one winner per key per generation. (3) `Always`, end of run: the key's current `(index, owner)` is either the acknowledged success with the highest produced index, or a later state reachable through an ambiguous operation that expected that index. `Successful == false` is a definite rejection; exceptions are ambiguous and only ever widen what is allowed. `Sometimes`: two claims raced on one key and one lost; a release and a re-claim produced a new generation. |
| **Antithesis Angle** | Leader change between append and commit; executor failover with the same request id; partition that isolates the leader while followers elect a new one; node restart replaying the Raft log. Exercises `AddOrUpdateCompareExchangeCommand` / `RemoveCompareExchangeCommand` validation and log-history deduplication. |
| **Why It Matters** | RavenDB documents compare-exchange as the way to enforce uniqueness (usernames, emails, locks); a double grant breaks every application built on it. |
| **Priority** | High (rank 3) |
| **Status** | implemented (awaiting first run): `parallel_driver_cmpxchg_claims_failover`, `parallel_driver_cmpxchg_claims_retry`, `eventually_cmpxchg_claims_unique` (`antithesis/test/workload/CmpXchg.cs`); intent and outcome of every compare-exchange write recorded on the shared `ledger` volume (`/ledger/cmpxchg-unique-claims/`), one op id per send. Each driver checks every definite answer (index and value consistency, a rejection never reports its own value) and index consumption among its own acknowledged writes; the eventually command runs checks (1)-(3) of the invariant over the whole ledger. RavenDB.Client 6.0.105 `Put`/`DeleteCompareExchangeValueCommand` implement `IRaftCommand` (verified by reflection), so `Successful == false` is treated as a definite rejection even after a client re-send. Assertions listed in `assertion-map.json`. |
| **Guarantee** | `guarantee-3` |

**Open Questions:**

- None

### tx-all-or-nothing-visible — Transactions are all-or-nothing to readers

| | |
|---|---|
| **Type** | Safety |
| **Property** | A read, on any node, sees either all of a `SaveChanges` transaction's writes or none of them. |
| **Invariant** | Groups `groups/<g>/items/<j>` (`j` in 0..m-1, m about 4). Each group is owned by one writer command at a time; each transaction writes all m documents with one stamp `txId` (unique). Writers use single-node sessions mostly and cluster-wide sessions sometimes. Readers pick a node explicitly (a `DocumentStore` per node with `Conventions.DisableTopologyUpdates = true` and that node's URL, or a `GetDocumentsCommand` with `SelectedNodeTag`) and read a group by (a) one `Load` of all m ids, (b) `LoadStartingWith("groups/<g>/")`, (c) a collection query on the group's field. `Always`: for (a) and (b), either none or all m documents are present and they carry one stamp; for (c), all returned documents carry one stamp (a stale index may return fewer, so the count is not checked). Read errors are ambiguous and skipped. `Sometimes`: a read on a node other than the one that acknowledged the write saw the new stamp; a read saw an older stamp than the latest acknowledged one (replication lag, allowed). |
| **Antithesis Angle** | Kill during the merger's async commit; partition during replication of a multi-document batch; failover so consecutive transactions of one group land on different nodes and conflict; restarts during incoming-replication apply. Exercises transaction-boundary batching (`TransactionMarker`) and replication apply in one merged transaction. |
| **Why It Matters** | Applications rely on multi-document `SaveChanges` being atomic (an order and its lines); half-visible transactions are silent corruption. |
| **Priority** | Medium (rank 4) |
| **Status** | implemented (awaiting first run): `parallel_driver_tx_groups_failover`, `parallel_driver_tx_groups_retry`, `eventually_tx_all_or_nothing` (`antithesis/test/workload/TxGroups.cs`); created groups recorded on the shared `ledger` volume (`/ledger/tx-all-or-nothing-visible/`). Ids are `txgroups/<gid>/items/<jj>` (zero-padded). One writer per group, and a writer keeps a group only while every transaction was acknowledged after exactly one send; after an unknown outcome or a client re-send it moves to a fresh group (an earlier send landing late could otherwise legitimately mix under resolve-to-latest). A cluster-wide 409 on a single send is retried with the same stamp. Groups are either plain (single-node transactions) or cluster-wide for life; a plain group is pinned to one home node chosen at creation and abandoned (never re-homed) if that node fails, because plain transactions written through different nodes are concurrent versions that resolve-to-latest settles by per-server clocks (a clock step can legitimately mix them; see `properties/tx-all-or-nothing-visible.md`). Cluster-wide groups use the failover store and any node. The last transaction of a group deletes it 1 time in 4. Assertions listed in `assertion-map.json`. |
| **Guarantee** | `guarantee-4` |

**Open Questions:**

- [resolved] Conflict resolution is per document by last-modified time, and last-modified is taken per put. Consecutive (not just overlapping) plain transactions of one writer sent through different nodes can conflict and resolve to mixed stamps when a server clock steps back (iterate-4, `false-positives.md#plain-group-mixed-by-clock-step`). Fixed by pinning each plain group to one home node; cluster-wide groups are conflict-free.
- [open] Confirm that a query loads result documents in the same read transaction (expected from `QueryRunner`); until then (c) is a secondary check.

### replicas-converge — Replicas converge

| | |
|---|---|
| **Type** | Liveness / Safety |
| **Property** | Once faults stop, every node in a database group converges to the same documents: a write acknowledged by any node reaches every other node. |
| **Invariant** | `eventually_` command, run after faults stop. Phase 1 (liveness): poll each node every 5 s (per-node request, no failover) for `GetStatisticsOperation` (document count, database change vector) until all three agree and stay equal for two consecutive polls; `Always`: this happens within the bound (360 s with production `Replication.RetryMaxTimeoutInSec` of 300 s; 120 s if [tuning.md](tuning.md) lowers it to 30 s). Phase 2 (safety): page through all documents on each node (`GetDocumentsCommand(start, pageSize)` with `SelectedNodeTag`, metadata only) and `Always`: the per-node maps `id → change vector` are identical, there are no unresolved conflicts (`/replication/conflicts` empty), and every acknowledged write recorded by the other commands (write-once ids, and the latest acknowledged stamp per group) is present on every node. Ambiguous writes may be absent, but then absent on all nodes. `Sometimes`: phase 1 needed more than one poll (there was something to converge). |
| **Antithesis Angle** | Long partitions that push replication reconnect backoff up; node moved to rehab and promoted back; restarts mid-batch; conflicts from failover writes. |
| **Why It Matters** | A replica that never catches up serves stale or missing data after failover, which RavenDB's own postmortems describe. |
| **Priority** | Medium (rank 5) |
| **Status** | implemented (awaiting first run): `parallel_driver_converge_writes_failover`, `parallel_driver_converge_writes_pinned`, `eventually_replicas_converge` (`antithesis/test/workload/Converge.cs`). The drivers overwrite a shared pool `converge/0..11` (failover style through the cluster store; pinned style on random nodes, so concurrent writes create replication conflicts) and record intents and outcomes on `/ledger/replicas-converge/`. The eventually command polls per-node statistics every 5 s, streams every node's documents (id → sorted change vector) when counts agree, and asserts divergence only after a 300 s window (backoff capped at 30 s by `Replication.RetryMaxTimeoutInSec`); then every acknowledged id from the Guarantee 1, 2 and 5 ledgers must be on every node, and shared documents must hold attempted, well-formed content. Guarantee 4 groups are covered by the map comparison only; compare-exchange values are not documents and are out of scope. Assertions listed in `assertion-map.json`. |
| **Guarantee** | `guarantee-5` |

**Open Questions:**

- [resolved] The bound depends on the replication reconnect backoff (evidence file, "Convergence window"). [tuning.md](tuning.md) sets `Replication.RetryMaxTimeoutInSec` = 30, so use 150 s; if that setting is not applied in the config, use 360 s.

### recovers-after-faults — Recovers after faults

| | |
|---|---|
| **Type** | Liveness |
| **Property** | Once failures stop, a document write and a read of it succeed again within 120 s. |
| **Invariant** | `eventually_` command with a fresh `DocumentStore` (all three URLs, `RequestTimeout` 15 s): loop { store `probe/<uuid>` with a single-node session, `SaveChanges`, then `Load` it in a new session and compare }; on any error sleep 2 s and retry with a new probe id. `Always`: one full write-and-read succeeded within 120 s of the command starting. `Sometimes`: the first attempt failed and a later one succeeded. `Reachable`: a probe succeeded. |
| **Antithesis Angle** | The state the faults leave behind: a node just restarted, a leader election in progress, a node in rehab, a client topology that lists a dead node first, failed-node health checks still pending. |
| **Why It Matters** | A database that stays unavailable after a network blip is an outage, and safety checks mean little against a server that accepts nothing. |
| **Priority** | Medium (rank 6) |
| **Status** | implemented: `eventually_recovers_after_faults` (`test/workload/Recovers.cs`): fresh store per attempt, single-node and cluster-wide write+read, plus every server must answer a statistics request within the 120 s window |
| **Guarantee** | `guarantee-6` |

**Open Questions:**

- [open] Assumes every killed server has been restarted when faults stop (to confirm against the Antithesis fault settings); with two servers permanently down there is no majority and the property cannot hold.
