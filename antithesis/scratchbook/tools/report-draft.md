# RavenDB 7.2.7 under Antithesis: two ways a cluster acknowledges a write that it then loses

**Prepared for:** RavenDB · **Tested:** 1 November 2026 · **System:** RavenDB 7.2.7 ([`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7))

## Summary

We ran a 3-node RavenDB 7.2.7 cluster in Antithesis for {{TOTAL_RUNS}} test runs ({{TOTAL_HOURS}} hours of testing). Antithesis cut network links, paused, throttled, killed and restarted servers, and jumped clocks, while clients used ordinary sessions, cluster-wide transactions and compare-exchange. Antithesis found two bugs that each let the cluster acknowledge a write and then lose it. [Two cluster-wide transactions that create the same document are both acknowledged, and the second overwrites the first](#duplicate-create-both-acknowledged), which breaks [Guarantee 2](#guarantee-2). [A compare-exchange claim is acknowledged to two clients at once, so both believe they hold the key](#claim-acknowledged-for-two-clients), which breaks [Guarantee 3](#guarantee-3); the same code path probably also lets a cluster-wide transaction be acknowledged although it was never committed. Both bugs reproduce without clock jumps (network faults, pauses and restarts are enough), both were root-caused to specific lines in RavenDB's server, and both are still present on the latest `v7.2` branch. The compare-exchange patch alone made Guarantee 3 hold but not Guarantee 2, and the duplicate-create patch alone did not stop the Guarantee 2 failures either; with both applied, no guarantee broke in a 90-minute check and a 5-hour run under the same faults. [Guarantee 1](#guarantee-1), [Guarantee 4](#guarantee-4), [Guarantee 5](#guarantee-5) and [Guarantee 6](#guarantee-6) held with the final test setup. One more failure is [unconfirmed](#scope-and-limits): a server sometimes aborts while restarting after it was killed.

## What we tested

- **RavenDB's system:** RavenDB is an ACID document database written in C#. Servers form a cluster through Rachis, RavenDB's own Raft implementation, which orders cluster-wide transactions and compare-exchange; each database is copied to several servers by multi-master replication.
- **Under test:** RavenDB 7.2.7 ([`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7)), the latest release when testing started, built from source. This is RavenDB's own server, unmodified, in a 3-node cluster with a database copied to all three nodes.
- **How long:** {{TOTAL_RUNS}} test runs, {{TOTAL_HOURS}} hours of testing in total, between 03:58 UTC and 18:44 UTC on 1 November 2026.

## Guarantees

The promises RavenDB makes to its clients that we checked, in plain terms.

| Guarantee | Statement | Source | Result |
|---|---|---|---|
| [Guarantee 1](#guarantee-1) | Once `SaveChanges` returns success, every change in it is on disk and survives a crash and restart of the server that acknowledged it (durability) | [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support) | ✅ held |
| [Guarantee 2](#guarantee-2) | Two cluster-wide transactions that modify the same document never both succeed: each acknowledged one is applied exactly once, and a conflicting one fails with a `ConcurrencyException` (conflict-free cluster-wide transactions, via atomic guards) | [Cluster transaction overview](https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview) | ❌ broken ([duplicate create](#duplicate-create-both-acknowledged); probably also by the [double-grant path](#claim-acknowledged-for-two-clients)) |
| [Guarantee 3](#guarantee-3) | A compare-exchange key created with "only if absent" is granted to at most one client, and an update succeeds only if the index still matches (linearizable compare-and-set, uniqueness) | [Compare-exchange overview](https://docs.ravendb.net/7.1/compare-exchange/overview) | ❌ broken ([claim acknowledged to two clients](#claim-acknowledged-for-two-clients)) |
| [Guarantee 4](#guarantee-4) | A read, on any node, sees either all of a `SaveChanges` transaction's writes or none of them (atomicity with snapshot-isolated reads) | [Saving changes](https://docs.ravendb.net/7.1/client-api/session/saving-changes) | ✅ held |
| [Guarantee 5](#guarantee-5) | Once faults stop, every node in a database group converges to the same documents (multi-master replication, eventual consistency) | [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview) | ✅ held ({{G5_NOTE}}) |
| [Guarantee 6](#guarantee-6) | Once failures stop, a document write and a read of it succeed again within 120 s (availability after recovery) | window inferred; [replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview) | ✅ held with the final test setup (see the unconfirmed [server abort](#scope-and-limits)) |

<a id="guarantee-1"></a>
### Guarantee 1: acknowledged writes survive

"If an operation has been completed successfully, it is fsync'ed to disk." The tests record every write whose `SaveChanges` returned success, keep writing while servers are killed, paused and cut off, and after faults stop check that every acknowledged document reads back with its exact content on every node. Checked by the [acknowledged-writes commands](#test-commands).

<a id="guarantee-2"></a>
### Guarantee 2: cluster-wide transactions are conflict-free

"Cluster-wide transactions are conflict-free." Clients open eight accounts with cluster-wide sessions (each create expects the account to be absent, so concurrent opens of the same account race) and move money between them, writing a transfer record in the same transaction. The tests check that the total is conserved, that an account is created by at most one acknowledged open, and that every acknowledged transfer's record exists. Checked by the [cluster-transaction commands](#test-commands).

<a id="guarantee-3"></a>
### Guarantee 3: compare-exchange claims are unique

Compare-exchange offers "atomic updates, version-based conflict prevention, and Raft-based consistency" and is RavenDB's way to "enforce uniqueness across all cluster nodes". Clients race to claim, update and release five shared keys; the tests check that a successful write returned its own index and value, that no index is acknowledged to two writes, and that each claim has one winner. Checked by the [compare-exchange commands](#test-commands).

<a id="guarantee-4"></a>
### Guarantee 4: transactions are all-or-nothing to readers

"Either all operations will be saved as a single, atomic transaction or none of them will be." Each writer rewrites its own groups of 2 to 16 documents in single transactions (some cluster-wide), stamping every document with the transaction's id, and reads groups back on random nodes by load, prefix scan and query. Checked by the [transaction-group commands](#test-commands).

<a id="guarantee-5"></a>
### Guarantee 5: replicas converge

A write "will be recorded and automatically replicated to all other nodes in the database-group". Writers overwrite shared documents through different nodes; after faults stop and a 300 s window, the tests compare every node's documents and change vectors, and check that every acknowledged write from the other commands is on every node. Checked by the [convergence commands](#test-commands).

<a id="guarantee-6"></a>
### Guarantee 6: recovers after faults

No recovery time is documented, so the window is our choice: 120 s after Antithesis stops injecting faults, a normal write and read, and a cluster-wide write, must succeed, and every server must answer. Checked by the [recovery command](#test-commands).

## How we tested

### Environment

```mermaid
flowchart LR
  client["ravendb-client<br/>test commands<br/>RavenDB.Client 6.0.105"] -->|HTTP 8080| r1["ravendb-raven1<br/>RavenDB 7.2.7"]
  client -->|HTTP 8080| r2["ravendb-raven2<br/>RavenDB 7.2.7"]
  client -->|HTTP 8080| r3["ravendb-raven3<br/>RavenDB 7.2.7"]
  r1 <-->|TCP 38888: Raft and replication| r2
  r2 <-->|TCP 38888| r3
  r1 <-->|TCP 38888| r3
```
*Three RavenDB servers form one cluster and hold one database with replication factor 3; one container runs the test commands. Arrows are network links Antithesis can cut or slow.*

- **Software under test:**
  - **RavenDB server** 7.2.7: [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) ([ravendb/ravendb](https://github.com/ravendb/ravendb)).
  - Built from source with Antithesis coverage instrumentation of RavenDB's own assemblies (Raven.Server, Raven.Client, Sparrow, Sparrow.Server, Voron, Corax). No source changes. Every build that ran is listed in [Builds](#builds).
- **Faults:** network faults on every link; pausing, CPU-throttling, and killing and restarting each server; clock jumps. One long run left out clock jumps and throttling: both findings still appeared. From the sixth run on, each server's data is on its own named volume. A concern that earlier runs restarted servers with empty disks was withdrawn: the directory timestamps it rested on also appear on a server that kept its data.
- **Workload:**
  - The official client, RavenDB.Client 6.0.105 (a version RavenDB documents as compatible with 7.2 servers), in sessions, cluster-wide sessions and compare-exchange operations.
  - Two client styles per guarantee: the client's built-in failover, and one store per node with failover off and explicit re-sends after an unknown outcome.
  - Every attempt is recorded before and after it is sent, on a volume shared by the test commands, so an unknown outcome (timeout, connection reset) is allowed either way.
  - Checks during faults, and checks after Antithesis stops injecting faults.

**How the tested setup differs from a default install:**

| Setting | Test value | Production default | Why |
|---|---|---|---|
| `Cluster.TimeBeforeMovingToRehabInSec` | 15 | 60 | detect a lost replica on the timescale of injected faults |
| `Cluster.TimeBeforeAddingReplicaInSec` | 60 | 900 | let the cluster observer react to a long-lost replica within a test |
| `Replication.RetryMaxTimeoutInSec` | 30 | 300 | cap replication reconnect back-off so copies catch up within a test |
| `Storage.MaxNumberOfRecyclableJournals` | 2 | 32 | keep the simulated disk from filling with recycled journal files over a multi-hour run (later runs) |
| Simulated machine memory / disk | 20 GB / 10 GB | 10 GB / 5 GB (Antithesis default) | room for three servers' journals and indexes over a multi-hour run (later runs) |
| Licence | supplied key, no calls home | | an unlicensed server is limited to one node |
| `Logs.Mode` / NLog config | Information, JSON lines | Operations | make the servers' own logs visible to Antithesis |

### Test commands

16 commands: 10 drivers that run at random times while Antithesis injects faults, and 6 checkers that run after faults stop. **How each one works, every check it makes, and where in the code: [How the tests work](speedrun-tests.md).**

| Guarantee | What the commands do | Commands |
|---|---|---|
| [Guarantee 1](#guarantee-1) | Write write-once documents of varied sizes and read them back; after faults stop, every acknowledged write must be on every node with its content | [`parallel_driver_acked_writes_failover`](speedrun-tests.md#parallel_driver_acked_writes_failover), [`parallel_driver_acked_writes_retry`](speedrun-tests.md#parallel_driver_acked_writes_retry), [`eventually_acked_writes_survive`](speedrun-tests.md#eventually_acked_writes_survive) |
| [Guarantee 2](#guarantee-2) | Open accounts and transfer money in cluster-wide sessions; balances must sum to the openings, an account has one acknowledged creator, every acknowledged transfer's record exists | [`parallel_driver_cluster_tx_failover`](speedrun-tests.md#parallel_driver_cluster_tx_failover), [`parallel_driver_cluster_tx_retry`](speedrun-tests.md#parallel_driver_cluster_tx_retry), [`eventually_cluster_tx_consistent`](speedrun-tests.md#eventually_cluster_tx_consistent) |
| [Guarantee 3](#guarantee-3) | Claim, update and release shared compare-exchange keys; a success returns its own index and value, an index is acknowledged once, a key has one holder at a time | [`parallel_driver_cmpxchg_claims_failover`](speedrun-tests.md#parallel_driver_cmpxchg_claims_failover), [`parallel_driver_cmpxchg_claims_retry`](speedrun-tests.md#parallel_driver_cmpxchg_claims_retry), [`eventually_cmpxchg_claims_unique`](speedrun-tests.md#eventually_cmpxchg_claims_unique) |
| [Guarantee 4](#guarantee-4) | Rewrite groups of documents in single transactions and read them on random nodes; a read sees one transaction's stamp across the group | [`parallel_driver_tx_groups_failover`](speedrun-tests.md#parallel_driver_tx_groups_failover), [`parallel_driver_tx_groups_retry`](speedrun-tests.md#parallel_driver_tx_groups_retry), [`eventually_tx_all_or_nothing`](speedrun-tests.md#eventually_tx_all_or_nothing) |
| [Guarantee 5](#guarantee-5) | Overwrite shared documents through different nodes; after faults stop, all nodes hold the same documents and every acknowledged write | [`parallel_driver_converge_writes_failover`](speedrun-tests.md#parallel_driver_converge_writes_failover), [`parallel_driver_converge_writes_pinned`](speedrun-tests.md#parallel_driver_converge_writes_pinned), [`eventually_replicas_converge`](speedrun-tests.md#eventually_replicas_converge) |
| [Guarantee 6](#guarantee-6) | After faults stop, retry a write and read (single-node and cluster-wide) until they succeed; must succeed within 120 s with every server answering | [`eventually_recovers_after_faults`](speedrun-tests.md#eventually_recovers_after_faults) |

Before any command runs, the client's [setup](speedrun-tests.md#setup) forms the cluster through RavenDB's admin API, as an operator would, and creates the database with replication factor 3.

## Known-bug check

To show the tests can catch this class of bug, we prepared to re-find a real, fixed RavenDB bug: [RavenDB-22294](https://issues.hibernatingrhinos.com/issue/RavenDB-22294), "Creating the same document with atomic guard doesn't throw a concurrency exception", which breaks [Guarantee 2](#guarantee-2), on RavenDB 6.0.105 ([`da8f8e6b`](https://github.com/ravendb/ravendb/commit/da8f8e6b13e9094f119f2fba846c94005b4bff43)), the last release before its fix series shipped in 6.0.106 ([`12288ed6`](https://github.com/ravendb/ravendb/commit/12288ed60c750784b78431192f6f4f1facf1a930)). The old version built and passed setup, but the check wasn't needed: the current release itself broke the same guarantee, first seen in the first run with the full fault set (an acknowledged create overwritten), and as two acknowledged creates of one document in the second, so the tests had already shown they catch this class of failure on today's code. No runs were spent on 6.0.105.

## Findings

<a id="duplicate-create-both-acknowledged"></a>
### Two cluster-wide transactions that create the same document are both acknowledged, and the second overwrites the first

**Full analysis:** [root cause](antithesis/scratchbook/rca/duplicate-create-both-acknowledged.md) · **Proposed fix:** [duplicate-create-both-acknowledged.patch](antithesis/fixes/duplicate-create-both-acknowledged.patch)

- **What broke:** two clients each created the same new document in a cluster-wide session, each expecting it to be absent; both `SaveChanges` calls returned success after a single send, and the second silently replaced the first.
- **Guarantee:** [Guarantee 2](#guarantee-2), "two cluster-wide transactions that modify the same document never both succeed".
- **Impact:** cluster-wide transactions are what RavenDB users choose when they need conflict-free, unique-document semantics (accounts, orders, reservations). Here an acknowledged create is lost, and with it every change made to the first document before the overwrite: in the test, money moved out of an account and then the account was reset to its opening balance, so the books gained 501.
- **How it happened:**
  1. Antithesis killed a server; it restarted with its data.
  2. (Inferred from the code and the change vectors from here on.) For a few seconds after starting, the server's in-memory "cluster minimal version" is 0, until it hears from a leader.
  3. A cluster-wide batch reached that server in the window; RavenDB read version 0 as "a cluster with pre-5.2 servers" and built the Raft command with atomic guards switched off.
  4. The command waited for a leader and was committed and applied on every node without a guard check, so a create that should have failed overwrote the existing document.
- **Seen in:** {{DUP_SEEN}}, first failure (the "names a different creator" check) at vtime 62.3 in run [`a7e65424`]({{URL_a7e65424}}) ([log][dup-log]).
- **Root cause:** `ClusterTransactionOptions` sets `DisableAtomicDocumentWrites = disableAtomicDocumentWrites || clusterMinVersion < 52_000` ([ClusterTransactionCommand.cs:134](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/src/Raven.Server/ServerWide/Commands/ClusterTransactionCommand.cs#L134)), using the receiving node's in-memory cluster version, which is 0 from process start until the node hears from a leader ([ClusterCommandsVersionManager.cs:38](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/src/Raven.Server/ServerWide/ClusterCommandsVersionManager.cs#L38)). Every node then applies the command without building or checking atomic guards ([ClusterTransactionCommand.cs:363](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/src/Raven.Server/ServerWide/Commands/ClusterTransactionCommand.cs#L363)).
- **Proposed fix:** treat a cluster version of 0 as unknown rather than as an old cluster, so atomic guards stay on. The two patches are needed together: with only this one, Guarantee 2 checks still failed, probably through [the second finding's](#claim-acknowledged-for-two-clients) path; with only the other, the duplicate create still happened (75 failing checks in 2 hours); with both, every Guarantee 2 check held. [How it was checked](antithesis/scratchbook/rca/duplicate-create-both-acknowledged.md#how-it-was-checked).
- **Already known upstream?** Not found among RavenDB's GitHub issues; the same line is unchanged on the `v7.2` branch head ([`c4fd7d4a`](https://github.com/ravendb/ravendb/commit/c4fd7d4aed137e36014e926c0f5cafb9934234c0)).

<a id="claim-acknowledged-for-two-clients"></a>
### A compare-exchange claim is acknowledged to two clients at once, so both believe they hold the key

**Full analysis:** [root cause](antithesis/scratchbook/rca/claim-acknowledged-for-two-clients.md) · **Proposed fix:** [claim-acknowledged-for-two-clients.patch](antithesis/fixes/claim-acknowledged-for-two-clients.patch)

- **What broke:** two clients each sent "create `claims/0` only if absent" once, and both got `Successful = true` with index 110; the key holds only one of them.
- **Guarantee:** [Guarantee 3](#guarantee-3), "a compare-exchange key created with 'only if absent' is granted to at most one client"; the same code path probably also breaks [Guarantee 2](#guarantee-2) (cluster-wide transactions acknowledged although missing on every node were seen, but not traced to history rows).
- **Impact:** compare-exchange is RavenDB's documented tool for uniqueness and coordination (unique usernames, locks, reservations). Two clients told they won the same key is a double grant: both proceed as owners. For cluster-wide transactions the client sees `SaveChanges` succeed with another transaction's result, or gets RavenDB's error "We are not able to verify that the cluster-wide transaction was succeeded. please consider to upgrade your leader to the latest stable version." in an all-7.2.7 cluster ({{SERVER_ERROR_COUNT}}; it also appears with both proposed patches, so at least part of it comes from another path).
- **How it happened** (steps 1–3 seen directly in the servers' request-history logs and Raft log; step 4 inferred from the code):
  1. Raven1, leader in term 13, appended a request (by inference client A's claim) at log index 110, then lost leadership before it committed. Client A sent its request once.
  2. Raven2, leader in term 14, received the same request again, with the same request id (by inference re-sent by RavenDB's own server-side forwarding retry), and appended it again at index 110; it was not committed in term 14 either.
  3. Raven1, leader again in term 15, committed client B's claim at index 110.
  4. A's request reached raven1 once more; raven1 found its stale history row "this request is at index 110, not committed" and attached the request to index 110 without appending it. When B's claim committed there, A got B's result; RavenDB computes `Successful` as "the item's index equals my Raft index", so A was told it won too.
- **Seen in:** {{CLAIM_SEEN}}, first with details at vtime 78.1 in run [`c519f419`]({{URL_c519f419}}) ([log][claim-log]); the same check also failed 4 times on unpatched 7.2.7 in run [`d7115776`]({{URL_d7115776}}).
- **Root cause:** when a retried command's request-history row says "appended at index N, not committed", the leader registers a waiter on index N without appending the command or checking that the entry at N is still this request ([Leader.RachisMergedCommand.cs:105](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/src/Raven.Server/Rachis/Commands/Leader.RachisMergedCommand.cs#L105)); waiters are keyed only by index ([Leader.cs:528](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/src/Raven.Server/Rachis/Leader.cs#L528)), so the retry gets whatever command commits at N. (Separately, history rows of truncated entries are not cancelled; that defect keeps rows stale but isn't needed for the failure.)
- **Proposed fix:** before waiting on a history row's index, check that the leader's log entry at that index is this request (same request id and term); otherwise append the command again, and update an uncommitted history row to point at the latest append. This patch alone made Guarantee 3 hold completely (2 hours, every hard case reached); with the previous patch as well, no guarantee broke in a 90-minute check and a 5-hour run under the full fault set. RavenDB's "not able to verify" error still appears with both patches (the client gets an error, not a false success). [How it was checked](antithesis/scratchbook/rca/claim-acknowledged-for-two-clients.md#how-it-was-checked).
- **Already known upstream?** Not found among RavenDB's GitHub issues; `Leader.RachisMergedCommand.cs` is unchanged on the `v7.2` branch head ([`c4fd7d4a`](https://github.com/ravendb/ravendb/commit/c4fd7d4aed137e36014e926c0f5cafb9934234c0)).

## Scope and limits

- **Unconfirmed: a server sometimes aborts while restarting after it was killed.** Antithesis's crash detector saw Raven.Server exit with code 134 (an abort) during a restart, on unpatched 7.2.7 and on the patched builds. No [Guarantee 6](#guarantee-6) check failed in those runs. Replays of the same moment restarted cleanly, so it is rare and timing-dependent, and its message (on the server's console) couldn't be retrieved during this testing, so the cause is unknown. [Write-up](antithesis/scratchbook/violations/server-aborts-during-restart.md).
- **Disk space in early long runs.** The first long runs used Antithesis's default 5 GB simulated disk, which filled late in multi-hour runs and made servers exit or stop answering; those failures are not counted as findings. Later runs used smaller documents and a 10 GB disk.
- **Client version:** all tests used RavenDB.Client 6.0.105 against the 7.2.7 server (needed to run the same tests on 6.0); behaviour specific to 7.x clients wasn't tested.
- **Not covered:** sharding, indexes beyond auto-indexes used by queries, subscriptions, ETL, backups, and secured (TLS) clusters.

## Appendix

### Runs

Report links carry an access token: anyone with the link can open the report. Log links open the Antithesis logs explorer, and need a tenant login.

{{RUN_TABLE}}

### Builds

| Build | Component | Repository | Version | Commit | Changes on top |
|---|---|---|---|---|---|
| current | RavenDB server | [ravendb/ravendb](https://github.com/ravendb/ravendb) | 7.2.7 | [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) | none (Antithesis coverage instrumentation only) |
| before the known bug's fix (prepared, not run) | RavenDB server | same | 6.0.105 | [`da8f8e6b`](https://github.com/ravendb/ravendb/commit/da8f8e6b13e9094f119f2fba846c94005b4bff43) | none; fix is in 6.0.106 [`12288ed6`](https://github.com/ravendb/ravendb/commit/12288ed60c750784b78431192f6f4f1facf1a930) |
| fix check: duplicate create | RavenDB server | same | 7.2.7 + proposed fix | [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) | [duplicate-create-both-acknowledged.patch](antithesis/fixes/duplicate-create-both-acknowledged.patch) |
| fix check: compare-exchange fix only | RavenDB server | same | 7.2.7 + one proposed fix | [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) | [claim-acknowledged-for-two-clients.patch](antithesis/fixes/claim-acknowledged-for-two-clients.patch) |
| fix check: both fixes | RavenDB server | same | 7.2.7 + both proposed fixes | [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) | [duplicate-create-both-acknowledged.patch](antithesis/fixes/duplicate-create-both-acknowledged.patch), [claim-acknowledged-for-two-clients.patch](antithesis/fixes/claim-acknowledged-for-two-clients.patch) |

All server builds use [the same Dockerfile](antithesis/sut/Dockerfile) (`dotnet publish` of `src/Raven.Server`, self-contained, linux-x64; .NET SDK 10.0 for 7.2.7, 8.0.303 for 6.0.105). Base images for the 7.2.7 builds: `mcr.microsoft.com/dotnet/sdk:10.0@sha256:de4fe90a98845d75910b9769662465c84de1a934665c431279d1382b2bddc02b`, `runtime-deps:10.0-noble@sha256:62028293921f5bd6db3d9f9119cd29cd926dfd3c2336da23b09f425e40c3c832`, `runtime:10.0@sha256:a3f9f81954b9c810af2ed18849716c8dc74a4707bd0907fdbd69be81554c0f30`.

Compose directory per build: current: [config/](antithesis/config/docker-compose.yaml); before the known bug's fix: [config-prefix/](antithesis/config-prefix/); fix checks: [config-fixverify-duplicate-create-both-acknowledged/](antithesis/config-fixverify-duplicate-create-both-acknowledged/), [config-fixverify-claim-only/](antithesis/config-fixverify-claim-only/), [config-fixverify-claim-acknowledged-for-two-clients/](antithesis/config-fixverify-claim-acknowledged-for-two-clients/). The compose files changed during the day: server data volumes from run [`7946ae76`]({{URL_7946ae76}}), and `Storage.MaxNumberOfRecyclableJournals=2` from run [`cee80432`]({{URL_cee80432}}); the directories hold the final versions.

Test-command image per run: `6b458145` ([`83c74c67`]({{URL_83c74c67}})); `40901b3a` ([`53c427a2`]({{URL_53c427a2}})); `1a271c0d` ([`05fe1e66`]({{URL_05fe1e66}})); `98a8e8be` ([`d7115776`]({{URL_d7115776}}), [`a7e65424`]({{URL_a7e65424}}), [`7946ae76`]({{URL_7946ae76}})); `d439a9c2` ([`5bc42aa5`]({{URL_5bc42aa5}}), [`c519f419`]({{URL_c519f419}}), [`247f5cfd`]({{URL_247f5cfd}}), [`8e638f56`]({{URL_8e638f56}})); `68de1c9d` ([`8efc22e8`]({{URL_8efc22e8}})); `66f24079` (every later run). Released components used as-is: RavenDB.Client 6.0.105 and Antithesis .NET SDK 3.0.1 (NuGet), in the [test-command image](antithesis/test/Dockerfile).

[dup-log]: {{LOG_DUP1}}
[claim-log]: {{LOG_CLAIM}}
