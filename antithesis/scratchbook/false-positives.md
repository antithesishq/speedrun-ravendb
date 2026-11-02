# False-positive review: RavenDB

Each entry: the failing property, the run(s), the checklist result and the classification
(`../../../.claude/skills/speedrun/references/false-positive-review.md` defines the classes).

<a id="workload-dotnet-process-crash"></a>
## Test-client process crash ("No unexpected crashes: dotnet")

- **Runs:** [iterate-1](runs/iterate-1.md) (171 counterexamples), iterate-2 (294), iterate-3 (7).
- **Which process:** only the test client runs a process named `dotnet` (`exec dotnet /opt/workload/Workload.dll <subcommand>` in `ravendb-client`); the RavenDB servers run the self-contained `Raven.Server` binary ([Dockerfile](../sut/Dockerfile)). So this is the workload, not the system under test.
- **What's known:** every test command recorded exit code 0 in every run, and no guarantee assertion failed alongside it. No crash text could be read: Antithesis's log and event-search requests hung for every run this morning (see the run digests).
- **Classification:** `suspect` (harness). Not a RavenDB finding. Recurring in 5 runs (iterate-1 to iterate-5).
- **Next:** catch one live in a run and probe the client container (process exit reason, .NET crash output), then fix the workload.
- **Hardening (p8-fix-1, workload d439a9c2):** `Program.cs` now prints one stderr line for any unhandled exception (`AppDomain.UnhandledException`) and for any unobserved faulted task (`TaskScheduler.UnobservedTaskException`, marked observed); an exception escaping a command becomes exit 1 with the stack on stderr instead of a runtime abort; stdout/stderr are flushed and Main returns its code. `Common.Bounded` attaches an observing continuation to any call it abandons. No `Environment.FailFast`/`Exit`, `timeout` wrapper or signal trap exists anywhere in the harness (wrappers are `exec dotnet ...`; the entrypoint only runs `setup` under `set -e` then `exec sleep infinity`); `DOTNET_DbgEnableMiniDump`/`DOTNET_EnableCrashReport` default off, so left unset. Most likely cause, by elimination: a `dotnet` test-command process ended by a signal where no exit code is recorded (a parallel driver killed at a timeline/branch end, or killed with the client container), not a workload exception, since every recorded exit was 0. The new stderr lines will distinguish an in-process crash from an external kill in the next run.

<a id="cmpxchg-success-other-value"></a>
## Compare-exchange write reported successful with another index or value (Guarantee 3)

- **Run:** iterate-3 (4 counterexamples; first at input hash 4786007478614120683, vtime 76.95).
- **Checker:** `SendAsync` in [CmpXchg.cs](../test/workload/CmpXchg.cs) asserts that a write with `Successful == true` returned an index above the one it expected and, for a put, its own value.
- **Server semantics:** the put handler reports `Successful = (result.Index == raftIndex)` of the write's own Raft entry; a re-sent write with the same raft request id gets the stored result of the original entry from the leader's history (2048 entries), or is appended again if the history no longer has it.
- **Classification:** not a false positive: the assertion details (both workers sent once and were told index 110) and the history-log probes showed it is [claim-acknowledged-for-two-clients](violations/claim-acknowledged-for-two-clients.md).

<a id="wiped-restart-raft-amnesia"></a>
## Acknowledged cluster-wide create overwritten (Guarantee 2): data-wipe explanation, withdrawn

- **Run:** iterate-4 (full fault set). Signatures: "account created by an acknowledged cluster-wide open names a different creator" (10), "account balances do not sum to the opening balances of the accounts present" (144), "account balance does not match the transfer records into and out of it" (5).
- **Probed:** debugging session `84fc5d52097706999f0e069b50baf9e9-64-9` at input hash 1584869109958419266, vtime 62.33 ([probe outputs](probes/acked-cluster-create-overwritten/)). The ledger shows worker 1's create of `accounts/1` acknowledged after one send; every node's copy names worker 2, whose create was still in flight.
- **Confound:** raven2 restarted about 52 s into that timeline and its data directory was created fresh at the restart: Antithesis node termination booted it from its image with no data ("may lose all of their modified data and boot fresh from their image", Antithesis docs, Types of faults). raven2 then rejoined as node B. A Raft member losing its log and vote is a fault beyond what Raft, and RavenDB's guarantees, cover (checklist item 3 of the adversarial check: faults beyond the guarantee's promise).
- **Classification:** first `suspect` (harness: data-wiping restarts); **withdrawn.** The "wipe" reading rested on directory timestamps alone. In iterate-5 the same timestamp pattern appeared on a restarted server whose database ID and pre-restart journal survived ([identity probe](probes/acked-cluster-create-overwritten/11-run5-raven3-58.126140722306445.ndjson)), so timestamps don't show a wipe. The same symptom then reproduced with no data loss: see [duplicate-create-both-acknowledged](violations/duplicate-create-both-acknowledged.md).
- **Harness change kept anyway:** each server's data directory is on a named volume (RavenDB's documented Docker setup), which removes the question for later runs.

<a id="plain-group-mixed-by-clock-step"></a>
## Partial transaction read on a replica (Guarantee 4): plain group written through different nodes, clock stepped back

- **Run:** iterate-4. First recorded as a finding ([replica-shows-partial-transaction](violations/replica-shows-partial-transaction.md)); the [adversarial review](adversarial/replica-shows-partial-transaction.md) showed a harness cause, and the probe data confirm it.
- **Cause:** the group was a plain (single-node) group, not cluster-wide: its copies carry no `FromClusterTransaction` flag and no `TRXN` change-vector entry. The failover-style writer sent transaction 2 to raven1, 3 to raven3 and 4 to raven2, so the copies were concurrent multi-master edits. Raven1's clock stepped back about 0.6 s during transaction 2 (Antithesis clock jumps), and RavenDB's documented resolve-to-latest conflict resolution kept transaction 2 on the 14 documents stamped before the step. RavenDB documents that this default can lose updates ([transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support)).
- **Classification:** `false-positive` (checker assumed modification times follow acknowledgement order across nodes).
- **Fix:** pin each plain group's transactions to one node (reads stay on any node), and keep the cross-node mixed-stamp check for those; cluster-wide groups keep their checks.
- **Fixed (p8-fix-1, workload d439a9c2, pending a run):** `TxGroups.cs` draws a home node per plain group and writes every transaction of it through that node's store only (failover off); if the home node fails the group is abandoned (retry style first re-sends the identical transaction to the same node), never re-homed. Cluster-wide groups still use the failover-capable store. Ledger records carry `Node`; assertion details carry `home_node`. Assertions unchanged. Reviewed the other checkers for the same assumption (AckedWrites: write-once ids, identical re-sends; ClusterTx and CmpXchg: Raft-ordered; Converge: accepts any attempted content, never assumes a last writer; Recovers: unique probes): no other instance.

<a id="session-disposed-with-abandoned-call"></a>
## "Disposing session with active async task is forbidden" reported as an unexpected server error (Guarantee 2)

- **Run:** iterate-7 (`8efc22e8fb504a94d034b76790f15ea5-64-9`), new "unexpected server error during a cluster-wide transaction" assertion, input hash 3611899140052453654, vtime 117.35.
- **Cause:** the workload's 60-second guard (`Common.Bounded`) abandons a client call that hangs past the request timeout; the cluster-tx retry driver then disposes the session while the abandoned call is still running, and the client throws `InvalidOperationException` from `Dispose`. This is our code, not the server.
- **Classification:** `false-positive`. **Fix:** treat a session whose call was abandoned as unknown-outcome and don't dispose it synchronously (or classify this client-side exception as node-fault-like).
- **Fixed (p8-fix-3, workload 66f24079, pending a run):** `Common.Bounded` now throws `CallAbandonedException` (a `TimeoutException`, so fault-like; outcome unknown, recorded ambiguous) and marks the owning `SessionScope`; every driver session is opened through `Common.OpenSession` and a scope whose call was abandoned is disposed in that call's continuation, never synchronously (`SafeDispose`, never throws). `ClusterTxCommon.OnError` also recognises the client's "Disposing session with active async task is forbidden" (`Common.IsClientSessionInUse`) and only logs it and writes it to `/ledger/errors/`, never through the unexpected-server-error assertion; server errors (including the server's own `InvalidOperationException`) still go through it. Assertions unchanged.
- **Not a false positive:** the other event of the same assertion in that run, RavenDB's own `InvalidOperationException` "We are not able to verify that the cluster-wide transaction was succeeded…" raised by the server's cluster-transaction batch processor (input hash 2734881716737365321, vtime 100.66), is a server-side error passed to the root-cause work on [claim-acknowledged-for-two-clients](violations/claim-acknowledged-for-two-clients.md).

<a id="disk-full-server-unresponsive"></a>
## Server unreachable at the end of the recovery window (Guarantee 6): simulated disk full

- **Runs:** fix-check `c519f4192e9e15680f7f1ff6301b1c09-64-9` (raven1 not running at vtime 343) and hunt-2 `8e638f564e7c6c5c1c93e1714051d8d9-64-9` (raven2 unreachable for the whole 120 s window at vtime 548).
- **Probe** (hunt-2, [output](probes/server-unreachable-after-faults/03-hunt2-raven2-548.3954954545479.ndjson)): raven2's process is up and answers locally a moment later, but `/var/lib/ravendb/data` is on a 4.9 GB filesystem that is **100% full** (6.5 MB free). Antithesis's simulated machine has 5 GB of disk by default (half of `custom.memory`), shared by the three servers' data, and the workload's payloads (up to 256 KB documents, 64-document groups with 64 KB payloads) fill it over a long run.
- **Classification:** `false-positive` (harness: data volume too large for the simulated disk; the Antithesis docs warn that a full disk "fails in ways that look like findings").
- **Fix:** shrink what the workload writes (smaller payload menus, bounded document counts), then, if still needed, raise `custom.memory` (disk = half of it). Re-check free space with a probe late in the next long run.
- **Fixed in part (p8-fix-3, workload 66f24079, pending a run):** payload menus capped at 8 KiB (AckedWrites {0…8192}, at most 256 KiB per SaveChanges, at most 512 documents / 512 KiB per invocation; Converge ≤ 8 KiB; TxGroups m ∈ {2,4,16}, payload ∈ {0, 256 B, 2 KiB}). Local 10-minute loop (4 parallel random drivers, no faults): live document data grew ~84 MB per server (13 → 97 MB used) against ~590 MB before (`du` 82 → 3,200 MB before; 194 → 2,130 MB after). What remains on disk is mostly Voron's preallocated files: 256 MB journals for the database and for the `Auto/TxItems/By'Group'` index (~1.6 GB per server), scratch buffers and up to 32 recyclable journals kept for reuse (`Storage.MaxNumberOfRecyclableJournals`, default 32). Journal size doubles whenever a journal fills within 90 s (`src/Voron/Impl/Journal/WriteAheadJournal.cs:137`), so it tracks transaction rate, not payload size. Remaining levers, not applied: raise `custom.memory` at launch (disk = half of it), and the tuning candidates in [tuning.md](tuning.md#disk-footprint-candidates).
- **Effect on findings:** the two double-acknowledgement findings were first seen within 50–80 s of virtual time, long before the disk fills; they're unaffected, but later failures in long runs must be checked against disk use.

<a id="acked-record-missing-on-one-node"></a>
## One acknowledged transfer record missing only on raven1 after the convergence window (Guarantee 5)

- **Run:** fix-check `c519f4192e9e15680f7f1ff6301b1c09-64-9` only (build with the duplicate-create patch). One record, `ledger/ad0e95e799f77bd0-0-6693a49bea5d0505`, reported missing on raven1 in many timelines from vtime 109 on; present on the other nodes.
- **Confounds:** raven1 is the server that was later found not running (vtime 343) in this run, and the run's servers likely filled the 5 GB simulated disk ([disk full](#disk-full-server-unresponsive)); the patched build is also a factor. Not seen on unpatched 7.2.7 so far.
- **Classification:** `suspect`. Re-check in runs with the smaller-data workload; if it recurs there, probe raven1's cluster-transaction apply state for that record.

<a id="server-container-exits"></a>
## Server containers exiting by themselves (Antithesis default "No unexpected container exits")

- **Run:** fix-verify-1 (`c519f4192e9e15680f7f1ff6301b1c09-64-9`, old data-heavy workload): raven1 exit 134 (abort) once and exit 29 thirteen times, raven2 exit 255 once, raven3 exit 255 twelve times, and one "No unexpected crashes: Raven.Server". Not seen in the 30-minute runs.
- **Effect:** Antithesis restarts only containers it terminates, so a server that exits on its own stays down: this explains the recovery-window failures in that run.
- **Likely cause:** the 5 GB simulated disk filling ([disk full](#disk-full-server-unresponsive)). Unconfirmed: the crash text is in the server's stdout, which the log service can't return today.
- **Classification:** `suspect`. Re-check with the smaller-data workload and 10 GB disk; if a server still exits, probe its free disk and its own log files at the exit moment.

<a id="old-workload-late-failures"></a>
## Late recovery and convergence failures in hunts 1 and 2 (old workload, 5 GB disk)

- **Runs:** hunt-1 `247f5cfd729ddd558eafc937a04d5c39-64-9` and hunt-2 `8e638f564e7c6c5c1c93e1714051d8d9-64-9`, both on workload `d439a9c2` with the default 5 GB simulated disk.
- **Signatures:** "cluster recovered within the window after faults stopped" (38 and 49 events, vtime 768–863): every event's last error is the client-side "Disposing session with active async task is forbidden" ([false positive](#session-disposed-with-abandoned-call)); "replicas did not converge within the window after faults stopped" (41, hunt-2, late in the run, consistent with the disk filling).
- **Classification:** `false-positive` (workload bug, fixed in `66f24079`) and `suspect` (disk full). Hunt-3, on `66f24079` with a 10 GB disk, shows neither.
- **Not a false positive:** "compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce" (34, hunt-1) is the end-of-run check seeing the effect of [claim-acknowledged-for-two-clients](violations/claim-acknowledged-for-two-clients.md): an acknowledged claim whose command was never committed leaves a final state no acknowledged write explains.

<a id="server-abort-134"></a>
## Raven.Server abort (exit 134) early in a run, on the patched builds

- **Runs:** fix-verify-2 (`cee804329fea350775509067de04a8f6-64-9`, both fixes, 10 GB disk, smaller-data workload): raven1 exit 134 once, "No unexpected crashes: Raven.Server" once, at vtime ~48.6, far too early for the disk to be full. fix-verify-1 (duplicate-create fix only) also had one raven1 exit 134 (vtime 205.6). Not seen on unpatched 7.2.7 runs so far.
- **Probed** (debugging session `19c278de55bb6a7e094916c26eedc488-64-9`, [outputs](probes/server-abort-134/)): raven1's container was not running at vtime 47.0–47.5 (Antithesis had terminated it); the crash was during its restart. Seven replay branches from vtime 47.0 all restarted raven1 cleanly (banner at 48.4, "Server started" at 50.0, database loaded at 50.4), so the abort is rare and timing-dependent; its output went to the server's stdout, which can't be retrieved while the log service is down. The replays also confirm the server's own log lines are captured as structured events.
- **Classification:** promoted to an unconfirmed finding: hunt-1 on unpatched 7.2.7 also had Raven.Server aborts (exit 134 ×4), so the patches don't cause it. See [server-aborts-during-restart](violations/server-aborts-during-restart.md).
