# Adversarial review: duplicate-create-both-acknowledged

Finding under review: [../violations/duplicate-create-both-acknowledged.md](../violations/duplicate-create-both-acknowledged.md)
(probes: [../probes/acked-cluster-create-overwritten/](../probes/acked-cluster-create-overwritten/), live stream:
[../logs/live-iterate-5.ndjson](../logs/live-iterate-5.ndjson)).

**Verdict: stands.** I found no harness, configuration or checker explanation. The evidence instead points to
a specific RavenDB mechanism, which this review found and which neither the finding nor its probes mention.
The overwriting create was committed **with atomic guards switched off**. A restarted server treats the cluster
as a pre-5.2 "mixed cluster" until its first steady-state AppendEntries from the leader. Any cluster-wide
transaction it accepts in that window gets `DisableAtomicDocumentWrites = true` written into its Raft
command. The fault behind it (a server killed and restarted, with its disk kept) is within the guarantee's promise.

## 1. Ledger soundness: sound

- **Sends.** `OnBeforeRequest` fires on every attempt, failover re-sends included (`RequestExecutor.cs:1013`, invoked per
  attempt with `attemptNum`). Each worker has its own store, so the counter only sees that worker's requests. A failover
  re-send carries the same Raft request id, so it cannot turn into a second, separate create anyway.
- **Distinct logical operations.** The two acked opens are `0ed05a6d…-0-4d6967b9395ecc73` and `b82d92f5…-3-3e57a7d78e5aa613`.
  They come from different command processes (run ids `0ed05a6d…` and `b82d92f5…`, which are SDK random hex) and
  carry different `OpenedBy` values. They cannot be two attempts of one operation.
- **No interleaving or re-reading.** There is one append-only file per worker (`<mode>-<run>-<w>.jsonl`). Drivers
  never read the ledger, so no process re-uses an old ledger. "acked" means `SaveChangesAsync` returned without an
  exception. The server returns success only after the Raft commit and the database apply
  (`AbstractClusterTransactionRequestProcessor.cs:126-150`).
- **Ack is not even needed.** The balance break only requires that the overwriting create *applied*. The same goes
  for iterate-4's "names a different creator" check: worker -1's acked create was overwritten by worker -2's create.

## 2. Could the second create legitimately succeed? No legitimate path fits

- **No delete path.** No workload code deletes `accounts/*`. TxGroups deletes only its own ids. No expiration is set
  (the guard copies `@expires` only when the document has one), and revisions are not configured (the REV sections are empty).
- **Blind create.** Without a load, `StoreEntityInUnitOfWork` sends no change vector. The server then expects the guard
  at index 0 (`ClusterTransactionCommand.cs:457-470`), i.e. absent. The guard exists after any earlier create, so the
  transaction must be rejected.
- **loadFirst create.** If the load returned null, the server includes `rvn-atomic/<id>`, but only when its index ≤
  the database's `ClusterWideTransactionIndexWaiter.LastIndex` (`DocumentHandlerProcessorForGet.cs:93-97,137`;
  `IncludeCompareExchangeValuesCommand.cs:103`). The client then turns the "create" into an update against that
  guard (`InMemoryDocumentSessionOperations.cs:888-893`, `ClusterTransactionSession.cs:250-255`). This path would
  need a node that reports the document missing while it has already applied the transaction that created it,
  which is itself a server inconsistency. It also cannot explain the change vector shape in [the mechanism section](#5-the-mechanism-the-evidence-points-to-sut-side).
- **Conclusion.** Neither client path legitimately overwrites an existing document.

## 3. Balance arithmetic: sound, with probe-reading caveats

- **The 501 is real.** On every node, `accounts/7` = 0 while 1,000 + records in − records out = −501. The deficit is
  exactly 501 on all three nodes. The live checks are single-request, single-node snapshots (one read transaction in
  `DocumentHandlerProcessorForGet`). Transfers are the only writes to accounts. Each cluster transaction applies
  atomically per node.
- **Caveats about the probe (not about the finding):**
  - The `LEDGERDOCS` lines in [12-run5-client-51.95555042847991.txt](../probes/acked-cluster-create-overwritten/12-run5-client-51.95555042847991.txt)
    are shifted by one. `@metadata.@id` comes after the fields, so each line's From/To/Amount belong to the next id.
    Sums are unaffected; matching records to transfers line by line would be wrong.
  - The probe read each document with its own curl while drivers were running, so per-node totals are not snapshots
    (raven1 sums to 9,003). Only the `accounts/7` −501 is robust.
  - raven3 holds a newer `accounts/7` (`RAFT:1142…,TRXN:510`) than raven1/raven2 (`RAFT:1059…,TRXN:482`). That is a
    lagging replica, not "the same change vector".
- **Order of the creates.** Ledger file order is filename order, not time order. Since `OpenedBy = 0ed05a6d…`
  survives, `0ed05a6d…`'s create was the overwriting one. Its worker's next operation moved 4,991 out of
  `accounts/3`, which happened late in the run.

## 4. Harness, configuration, faults: no cause found

- **No harness code between the fault and the symptom.** There are no SUT patches (`patches/common/` is empty), no
  shims, no supervisor and no restart policy (Antithesis restarts containers). The server runs as the image
  entrypoint with `settings.json = {}`.
- **Data persisted.**
  - run 5: raven3 keeps its database id `4Osqqj…`, and its journals are numbered 10 and 11.
  - iterate-4: raven2's `Journals` directory predates its restart.
  - I agree with withdrawing the iterate-4 "data wipe" reading.
- **Tuning.** Rehab 15 s, adding a replica 60 s and replication retry 30 s touch failure detection and replication, not
  Raft command options or guards. `Cluster.DisableAtomicDocumentWrites` is at its default (false). The client sets
  no `DisableAtomicDocumentWritesInClusterWideTransaction` and always sends `Raven-Client-Version`
  (`RequestExecutor.cs:1260`), so the version check at `AbstractClusterTransactionRequestProcessor.cs:171-188` does not fire.
- **Clock jumps.** Guard validation compares Raft indexes, not times, and nothing here depends on guard expiry or
  compare-exchange tombstone cleanup (no guard is ever deleted).
- **The restart fault.** Killing and restarting one server while it keeps its disk is within Guarantee 2's promise.

## 5. The mechanism the evidence points to (SUT side)

- **Atomic guards are switched off per transaction, on the node that receives it.**
  `AbstractClusterTransactionRequestProcessor.ProcessAsync` builds
  `new ClusterTransactionOptions(raftRequestId, disableAtomicDocumentWrites, CommandsVersionManager.CurrentClusterMinimalVersion)`.
  The options constructor sets `DisableAtomicDocumentWrites = disable || clusterMinVersion < 52_000`
  (`ClusterTransactionCommand.cs:131-135`). The options travel inside the Raft command, and the leader skips
  `EnsureAtomicDocumentWrites` when the flag is set (`ClusterTransactionCommand.cs:365-366`).
- **A restarted node reports cluster version 0.** `_currentClusterMinimalVersion` lives only in memory and starts at 0.
  It is set only in `SetClusterVersion`, which is called from: becoming a single-node leader, becoming leader, a
  follower's **steady-state** AppendEntries (`Follower.cs:108`), and a leader's ambassador (`ClusterCommandsVersionManager.cs:249`).
  A follower sets `LeaderTag` *before* log negotiation (`Follower.cs:765-768`). So for the whole negotiation (replay,
  or snapshot install) a restarted node knows where to forward commands, yet computes its options with version 0.
- **The iterate-4 probe shows the fingerprint directly.** On raven1, `accounts/1` held `OpenedBy = cbb619f9…-2` (the
  overwriter), Balance 1000, with change vector `RAFT:1766-O6j3…` and **no `TRXN` entry**
  ([02-client-62.33.txt](../probes/acked-cluster-create-overwritten/02-client-62.33.txt)). A cluster-transaction
  document gets a change vector without TRXN only when `options.DisableAtomicDocumentWrites != false`
  (`ClusterTransactionMergedCommand.cs:58`, `ChangeVectorUtils.cs:418-431`). The guard on raven1 was still at 164,
  i.e. the create did not advance it. raven2 had restarted about 6 s earlier: process start at 52.6 s uptime
  ([04-ravendb-raven2-62.33.ndjson](../probes/acked-cluster-create-overwritten/04-ravendb-raven2-62.33.ndjson)).
  It became leader A's follower at 06:24:20.0, and the overwrite is stamped 06:24:21.25. The writer was a retry-style worker, pinned to one node.
- **Run 5 timing matches.** raven3's process started at 46.5 s uptime (vtime ≈ 48.9;
  [10-run5-ravendb-raven3](../probes/acked-cluster-create-overwritten/10-run5-ravendb-raven3-58.126140722306445.ndjson)).
  A new term (A as leader) began at 07:25:02.6. The first failing snapshot came at vtime 51.81. The later
  transfers rewrote `accounts/7` with TRXN again: a read adds TRXN from the old guard (`DocumentHandlerProcessorForGet.cs:111-121`),
  so normal operation resumes and hides the fingerprint.
- **Why this does not weaken the finding.** It is server code accepting a cluster-wide transaction with its
  documented conflict protection silently off, because of a transient in-memory value after an in-promise restart.
  Clients get no signal.

## 6. Reproduction

- **What was seen.**
  - iterate-5: many timelines branch after vtime ≈ 51.8, all with the same +501.
  - The live stream also shows +1 (8001), +500 (8500) and +2,509 (10509) on other timelines. These are probably
    further overwrites, but they are unanalysed.
  - iterate-4: the same symptom on `accounts/1`, with the TRXN-less fingerprint.
- **Remaining doubt.**
  - For run 5's overwrite, which node received `0ed05a6d…`'s create and its change vector were not captured.
    Revisions are off, and later transfers rewrote the document.
  - The guard-off mechanism is shown only for iterate-4's instance; for run 5 it is inferred from timing.
  - Either way, nothing on the harness side fits.
- **What would strengthen it.**
  1. On the leader, read the Raft log around the overwrite (`/admin/cluster/log`, or the debug Raft log, on raven1
     between vtime 48.9 and 51.8 of timeline A). Look for the `ClusterTransactionCommand` that puts `accounts/7` with
     `OpenedBy = 0ed05a6d…`, and check that its `Options.DisableAtomicDocumentWrites` is `true`.
  2. Turn on revisions for `accounts`, or log the change vector returned by every acked open, so the TRXN-less
     fingerprint is kept.
  3. A deterministic reproduction outside Antithesis: create a document cluster-wide; restart one node; while that
     node is negotiating with the leader, send it a blind cluster-wide create of the same id. Expect success and an
     overwrite.
