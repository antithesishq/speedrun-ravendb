# A just-restarted server sends cluster-wide transactions without their atomic guards, so two creates of one document are both acknowledged

- **Finding name:** `duplicate-create-both-acknowledged`
- **Guarantee:** [Guarantee 2](../../../speedrun-report.md#guarantee-2): "Two cluster-wide transactions that modify the same document never both succeed: each acknowledged cluster-wide transaction is applied exactly once, and a conflicting one fails with a `ConcurrencyException`."
- **Version:** RavenDB 7.2.7, [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7)
- **Summary in the report:** [the finding](../../../speedrun-report.md#duplicate-create-both-acknowledged)
- **The proposed fix:** [duplicate-create-both-acknowledged.patch](../../fixes/duplicate-create-both-acknowledged.patch) ([Fix](#fix))

**Where it failed.** Two timelines in two runs: run `7946ae76` (`7946ae767e16707d48b0e25c268a1f35-64-9`)
and run `a7e65424` (`a7e6542447dc43500feddf7ea7b27693-64-9`). Both runs had ended before this analysis,
so everything below comes from shell probes run inside the containers at the failing moments
([probes](../probes/acked-cluster-create-overwritten/)) and from the failed assertions ([live-iterate-5.ndjson](../logs/live-iterate-5.ndjson),
[live-iterate-4.ndjson](../logs/live-iterate-4.ndjson)). The log links open the Antithesis logs explorer at that moment of
that timeline.

| Timeline | Run, test command, server that had just restarted | Failure | Log |
|---|---|---|---|
| [Timeline A](#timeline-a) | run `7946ae76`, failover-style cluster-wide driver; raven3 restarted about 3 s earlier | two acknowledged creates of `accounts/7`; pool snapshot sums to 8,501 instead of 8,000, at vtime 51.96 (first failing snapshot at 51.81) | [log](https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNTEuOTU1NTUwNDI4NDc5OTEifV0sIm8iOiJvciJ9LHsiaCI6W3siYyI6Im1vbWVudC5pbnB1dF9oYXNoIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiODI3NDk5NjIxMzQ0ODEwMzc0NyJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiIxNWJiY2ZiY2RlOGFmMmNiZjM4MmZiYTIwMGY2MDU0OS02NC05In0) |
| [Timeline B](#timeline-b) | run `a7e65424`, retry-style cluster-wide driver; raven2 restarted about 7 s earlier | the acknowledged create of `accounts/1` is overwritten by another worker's create, at vtime 62.33 | [log][b] |

## Symptom

Timeline A: the client's own ledger records two creates of `accounts/7` by two different workers.
Both were acknowledged, and each after a single HTTP send, so neither is a client retry:

```text
{"Kind":"open","OpId":"b82d92f5b99f8789-3-3e57a7d78e5aa613","Account":"accounts/7",…,"Phase":"acked","Mode":"failover","Sends":1}
{"Kind":"open","OpId":"0ed05a6d9192c277-0-4d6967b9395ecc73","Account":"accounts/7",…,"Phase":"acked","Mode":"failover","Sends":1}
```

All three servers store `accounts/7` with `"OpenedBy":"0ed05a6d9192c277-0-4d6967b9395ecc73"`, and the
pool check fails:

```text
51.956  client  Always failed: "account balances do not sum to the opening balances of the accounts present"
                {"accounts_present":8,"expected_sum":8000,"sum":8501,"balances":{"accounts/0":0,"accounts/1":0,
                 "accounts/2":502,"accounts/3":1,"accounts/4":499,"accounts/5":4992,"accounts/6":1007,"accounts/7":1500}}
```

Timeline B: the same thing seen from the first creator's side:

```text
62.327  client  Always failed: "account created by an acknowledged cluster-wide open names a different creator"
                {"account":"accounts/1","acked_op_id":"cbb619f9f8c7cf90-1-4f32399a5e37c726",
                 "opened_by":"cbb619f9f8c7cf90-2-e7bd2be0dfecbbf6"}
```

In plain words, each create in the workload is sent with no change vector, which tells the server
"this document must not exist yet". The atomic guard (`rvn-atomic/<id>`) is supposed to enforce
that, so a second create of the same id should fail with a `ConcurrencyException`. Instead, the
second create replaced the existing account, and its sender was told it succeeded. Money that had
already moved in or out of the first account was overwritten by a fresh opening balance of 1,000.
The extra 501 in Timeline A's total is that overwrite (inferred: `accounts/7` held 499 when it was
overwritten).

## How the tests got there

The account pool is `accounts/0`…`accounts/7`, shared by every command in the run, so concurrent
creates of one id are normal and nearly all of them are correctly rejected: Timeline A's ledger
has 141 rejected creates, and 9 acknowledged creates for 8 ids.

In [Timeline A](#timeline-a) (times are vtime, derived from the probes' process start times and uptimes; see the timeline section):

| vtime | What happened | Command |
|---|---|---|
| before ≈ 48.8 | `accounts/7` created by worker `b82d92f5b99f8789-3` (acknowledged), then used in transfers | [`parallel_driver_cluster_tx_failover.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_failover) |
| ≈ 48.8 | raven3 killed and restarted by the fault injector (process start time from the probe) | fault injector |
| between ≈ 48.8 and 51.8 | worker `0ed05a6d9192c277-0`'s first operation, a create of `accounts/7`, acknowledged after one send | [`parallel_driver_cluster_tx_failover.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_failover) |
| 51.81, 51.96 | pool snapshots sum to 8,501 | [`parallel_driver_cluster_tx_failover.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_failover) |
| whole window | network faults, node pauses, CPU throttling and clock jumps active on the three servers | fault injector |

In [Timeline B](#timeline-b):

| vtime | What happened | Command |
|---|---|---|
| before ≈ 55.0 | `accounts/1` created by worker `cbb619f9f8c7cf90-1`, acknowledged after one send | [`parallel_driver_cluster_tx_retry.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_retry) |
| ≈ 55.0 | raven2 killed and restarted (process start time from the probe) | fault injector |
| ≈ 61.5 | new Raft leader: raven1 (node A), term 5; raven2 becomes its follower 0.08 s later | Raft |
| ≈ 62.2 | worker `cbb619f9f8c7cf90-2`'s create of `accounts/1` written on raven1 (its intent is in the ledger; its answer had not yet arrived) | [`parallel_driver_cluster_tx_retry.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_retry) |
| 62.33 | worker `-1` reads `accounts/1` and finds it names `-2` as creator | [`parallel_driver_cluster_tx_retry.sh`](../../../speedrun-tests.md#parallel_driver_cluster_tx_retry) |

## What the logs show

<a id="timeline-a"></a>
### Timeline A: two acknowledged creates of accounts/7, after raven3 restarted

[Timeline A in the logs explorer](https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNTEuOTU1NTUwNDI4NDc5OTEifV0sIm8iOiJvciJ9LHsiaCI6W3siYyI6Im1vbWVudC5pbnB1dF9oYXNoIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiODI3NDk5NjIxMzQ0ODEwMzc0NyJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiIxNWJiY2ZiY2RlOGFmMmNiZjM4MmZiYTIwMGY2MDU0OS02NC05In0). Probe outputs: [12-run5-client-51.95555042847991.txt](../probes/acked-cluster-create-overwritten/12-run5-client-51.95555042847991.txt) (taken at the failing
check, vtime 51.96), [10-run5-*.ndjson](../probes/acked-cluster-create-overwritten/) and `11-run5-raven3-*.ndjson` (taken at
vtime 58.13 in a sibling timeline of the same run that shows the same 8,501 total).

```text
51.96  client   ### LEDGER (both acknowledged creates of accounts/7, one send each)
                {"Kind":"open","OpId":"0ed05a6d9192c277-0-4d6967b9395ecc73","Account":"accounts/7",…,"Phase":"acked","Sends":1}
                {"Kind":"open","OpId":"b82d92f5b99f8789-3-3e57a7d78e5aa613","Account":"accounts/7",…,"Phase":"acked","Sends":1}
51.96  client   ### DOC ravendb-raven1 accounts/7
                "Balance":0 "OpenedBy":"0ed05a6d9192c277-0-4d6967b9395ecc73"
                "@change-vector":"RAFT:1059-OmCaY8t2ZE+pUieey5IT9w,TRXN:482-2Og7Kot7B0mDiPguztFyBw" "@flags":"FromClusterTransaction"
                ### DOC ravendb-raven2 accounts/7   … same OpenedBy, same change vector
                ### DOC ravendb-raven3 accounts/7   "OpenedBy":"0ed05a6d9192c277-0-4d6967b9395ecc73" … TRXN:510-…
                ### REV … (empty: revisions are not enabled, so the creates' own change vectors are gone)
58.15  raven1   raven pid 1 start_ticks=1078       "Role":"Leader" "Term":5 "Since":"2026-11-01T07:25:02.636Z"
58.15  raven2   raven pid 1 start_ticks=1080       "Role":"Follower" "Term":5 "Since":"2026-11-01T07:25:02.639Z"
58.15  raven3   == ravendb-raven3 2026-11-01T07:25:09 uptime_s=55.78
                raven pid 1 start_ticks=4648
                drwxr-xr-x … 2026-11-01 07:25:00.614632850 +0000 .
                -rw------- … 2026-11-01 07:25:00.632632619 +0000 Raven.voron
                "Role":"Follower" "Term":5 "Since":"2026-11-01T07:25:02.6385814Z"
```

What this shows:
- **Observed: two creates of one id were both acknowledged, each after one HTTP send.** The
  checker counts that as a definite outcome (`Classify` in [ClusterTx.cs](../../test/workload/ClusterTx.cs)),
  so neither is an ambiguous retry. Every node stores the second creator.
- **Observed: raven3 had just restarted.** raven1 and raven2 started at 10.8 s of uptime (the
  initial boot); raven3's server started at 46.5 s of uptime, which is about vtime 48.8 (uptime
  and vtime differ by about 2.37 s in every probe), 3 s before the first failing snapshot at 51.81.
  Its data directory was rewritten at 07:25:00.6.
- **Observed, in the sibling timeline: raven3's current follower state began at 07:25:02.6**,
  about 3 s after its restart, when raven1 won term 5. The probe doesn't show whether raven3
  followed an earlier leader before that.
- **Inferred: the second create went through raven3 while raven3 did not yet know the cluster
  version.** The failover client sends writes to its preferred node and fails over between nodes,
  so it can reach raven3. The ledger can't show which node took the request, and the sibling
  timeline's Raft state is from after the branch point. This step is not observed directly in
  Timeline A. [Timeline B](#timeline-b) shows the change-vector evidence for it.
- **Observed: the guard can't show it here.** No revisions were kept, and the stored document was
  later rewritten by a guarded transfer (`TRXN:482` on raven1 and raven2, `accounts/3` has the same
  `TRXN:482`, so it is one transfer between the two), so the create's own change vector is gone.

<a id="timeline-b"></a>
### Timeline B: accounts/1 overwritten by a second create, after raven2 restarted

[Timeline B in the logs explorer][b], at the failing check. Probe outputs:
[02-client-62.33.txt](../probes/acked-cluster-create-overwritten/02-client-62.33.txt), `03-client-62.33.txt` and `04-ravendb-raven{1,2,3}-62.33.ndjson`,
all taken at the failing moment.

```text
62.33  client   ### accounts/1 doc, revisions, atomic guard on each node
       raven1   "Role":"Leader" "Term":5 "CommitIndex":179
                "Balance":1000 "OpenedBy":"cbb619f9f8c7cf90-2-e7bd2be0dfecbbf6"
                "@change-vector":"RAFT:1766-O6j3BNMlOEOksZmCvLt4Zg"            <- no TRXN entry
                "@flags":"FromClusterTransaction" "@last-modified":"2026-11-01T06:24:21.2469435Z"
                {"Key":"rvn-atomic/accounts/1",…,"Index":164}
       raven2   "Role":"Follower" "Term":5 "CommitIndex":193
                "Balance":0 "OpenedBy":"cbb619f9f8c7cf90-2-e7bd2be0dfecbbf6"
                "@change-vector":"RAFT:1923-O6j3BNMlOEOksZmCvLt4Zg,TRXN:200-OmCaY8t2ZE+pUieey5IT9w"
                {"Key":"rvn-atomic/accounts/1",…,"Index":189}
       raven3   … same document as raven2 …   {"Key":"rvn-atomic/accounts/1",…,"Index":200}
62.33  client   -- all opens of accounts/1
                {"OpId":"cbb619f9f8c7cf90-0-059404d825e50ddb",…,"Phase":"rejected","Sends":1}
                {"OpId":"cbb619f9f8c7cf90-0-2888ff9cf6767cf5",…,"Phase":"rejected","Sends":1}
                {"OpId":"cbb619f9f8c7cf90-1-4f32399a5e37c726",…,"Phase":"acked","Sends":1}
                {"OpId":"cbb619f9f8c7cf90-2-e7bd2be0dfecbbf6",…,"Phase":"intent","Sends":0}
62.36  raven1   raven pid 1 start_ticks=1078   "Role":"Leader" "Term":5 "Since":"2026-11-01T06:24:19.9248835Z"
62.36  raven2   == ravendb-raven2 2026-11-01T06:24:21 uptime_s=59.99
                raven pid 1 start_ticks=5260
                drwxr-xr-x … 2026-11-01 06:24:15.576680905 +0000 .
                -rw------- … 2026-11-01 06:24:15.794678098 +0000 Raven.voron
                "Role":"Follower" "Term":5 "Since":"2026-11-01T06:24:19.9996171Z"
62.36  raven3   raven pid 1 start_ticks=1079   "Role":"Follower" "Term":5 "Since":"2026-11-01T06:24:20.5875610Z"
```

What this shows:
- **Observed: the second create was written with atomic document writes turned off.** A
  cluster-wide write with guards on gets a change vector `RAFT:<n>-<db>,TRXN:<raft index>-<cluster tx id>`;
  with guards off it gets only `RAFT:<n>-<db>`
  (`src/Raven.Server/Utils/ChangeVectorUtils.cs:418-431`, called with
  `DisableAtomicDocumentWrites == false` at `src/Raven.Server/Documents/Handlers/Batches/Commands/ClusterTransactionMergedCommand.cs:58`
  and `src/Raven.Server/ServerWide/Commands/ClusterTransactionCommand.cs:658`). raven1's copy of
  `-2`'s create, `RAFT:1766-O6j3BNMlOEOksZmCvLt4Zg`, has no `TRXN` entry. The later transfer on
  raven2 and raven3 has one (`TRXN:200`, and raven3's guard index is 200).
- **Observed: raven2 had restarted about 7 s earlier.** raven1 and raven3 started at about 10.8 s
  of uptime; raven2 started at 52.6 s (about vtime 55.0, wall clock about 06:24:13.6). Its data
  directory was rewritten at 06:24:15.6. A leader (raven1, term 5) existed from 06:24:19.92 and
  raven2 followed it from 06:24:20.00. `-2`'s create reached raven1's database at 06:24:21.25.
  These are wall clocks from different containers in a run with clock jumps, so the order is good
  but the gaps are approximate.
- **Observed: guard indexes differ per node (164, 189, 200).** This is apply lag, not divergence.
  raven1 had just become leader and had applied less, and each node was read a moment later than
  the one before. The guard is written at Raft apply and the document later, by the database's
  cluster-transaction thread, so raven1 shows guard 164 next to an older document.
- **Inferred: worker `-1`'s create was also sent without its guard.** The guarded transfer that
  produced `TRXN:200` carries `OpenedBy -2`, so it built on `-2`'s document, whose change vector has
  no `TRXN` entry. That makes the transfer expect guard index 0. That check only passes if no guard
  existed when the first guarded transfer after `-2`'s create was applied, so `-1`'s create cannot
  have created one. Both creates went through the guard-less path, which is consistent with both
  workers choosing raven2 (the retry driver picks a random node per attempt) during its window.

Across both timelines: in each one, a server process restart preceded the duplicate create by a
few seconds, and no other server restarted.

## Root cause

**In plain language.** A cluster-wide transaction is only conflict-free if its Raft command asks
for atomic guards. Each server decides that when it receives the request, and only checks one
thing: whether the cluster might still contain servers older than 5.2, which don't know about
guards. It answers that question from its in-memory "cluster minimal version". That value starts
at 0 every time the server process starts, and stays 0 until the node hears from a leader or
becomes one. During those seconds, a restarted server reads 0 as "this is an old mixed cluster",
builds the transaction with guards switched off, waits for a leader, and sends it. The leader and
every other node then apply it as written: no guard check and no guard update. So a create that
should have failed because the document already exists replaces it, and the client is told it
succeeded. The rest of the cluster is fully current. Only the restarted node is wrong, and the
decision it made is baked into the Raft log.

**Precisely.**

1. The cluster minimal version is a plain field with no initial value
   (`src/Raven.Server/ServerWide/ClusterCommandsVersionManager.cs:38-39`), created fresh on every
   start (`src/Raven.Server/Rachis/RachisConsensus.cs:271`), and never persisted. It is set only
   when the node becomes leader (`src/Raven.Server/Rachis/RachisConsensus.cs:427`, `:937-946`,
   `src/Raven.Server/Rachis/Candidate.cs:70`, `:176-179`), when a leader negotiates with a follower
   (`src/Raven.Server/Rachis/FollowerAmbassador.cs:880-883`), or when a follower in steady state
   receives `AppendEntries` (`src/Raven.Server/Rachis/Follower.cs:108`, reached only after log
   negotiation, `Follower.cs:780-799`). Between process start and that moment it is 0.
2. The cluster-wide batch handler reads it at request time and passes it into the options
   (`src/Raven.Server/Documents/Handlers/Processors/Batches/AbstractClusterTransactionRequestProcessor.cs:64-66`).
   The constructor treats anything below 52_000 as a mixed cluster and turns guards off:
   `DisableAtomicDocumentWrites = disableAtomicDocumentWrites || clusterMinVersion < 52_000;`
   (`src/Raven.Server/ServerWide/Commands/ClusterTransactionCommand.cs:131-135`). The other ways to
   turn guards off don't apply here: the client sends no `disableAtomicDocumentWrites` query
   option, `Cluster.DisableAtomicDocumentWrites` is not set, and client 6.0.105 sends
   `Raven-Client-Version`, so the client-version fallback (`AbstractClusterTransactionRequestProcessor.cs:171-189`)
   keeps guards on.
3. The command, with options already decided, is then sent to the leader. `SendToLeaderAsync`
   waits up to `Cluster.OperationTimeoutInSec` (15 s) for one if the node doesn't know a leader yet
   (`src/Raven.Server/Rachis/RachisConsensus.cs:961-1033`). So a request that arrives in the window
   is held until the cluster recovers, and is then committed with guards off even though the node
   by then knows the real version. That is why the window lasts several seconds after a restart.
4. Every node applies the command from the serialized options
   (`src/Raven.Server/ServerWide/ClusterStateMachine.cs:1051-1059`).
   `ExecuteCompareExchangeCommands` builds and checks the atomic guards only when
   `Options?.DisableAtomicDocumentWrites == false`
   (`src/Raven.Server/ServerWide/Commands/ClusterTransactionCommand.cs:363-366`). `EnsureAtomicDocumentWrites`
   (`:444-470`) is where a document with no change vector would have become "expect guard index 0",
   which fails against an existing guard. With guards off, that check never runs, the document
   commands are queued as they are (`SaveCommandsBatch`), and the database writes them with a
   `RAFT`-only change vector (`ClusterTransactionMergedCommand.cs:58`). The create replaces the
   existing document, and the request processor acknowledges it once its own database has applied
   it (`AbstractClusterTransactionRequestProcessor.cs:79-80`).
5. The guard is now out of step with the document: it still has the index of the last guarded
   write, or doesn't exist at all. A later guarded write that read the overwritten document either
   fails, or, when no guard exists, passes and recreates the guard on top of the overwrite. That is
   how Timeline B's transfers carried `-2`'s document forward with valid `TRXN` entries.

The same constructor is used when restoring compare-exchange values from a backup
(`src/Raven.Server/Smuggler/Documents/Actions/AbstractDatabaseCompareExchangeActions.cs:139-140`),
so an import that starts on a just-restarted node has the same gap.

## Fix

**The patch:** [duplicate-create-both-acknowledged.patch](../../fixes/duplicate-create-both-acknowledged.patch)

The patch treats a cluster minimal version of 0 as "not known yet", not as "older than 5.2".
`ClusterTransactionOptions` turns atomic document writes off only when the caller asked for it or
the version is known and below 52_000 (`clusterMinVersion > 0 && clusterMinVersion < 52_000`). This
covers every case in the root cause:

- A request that arrives on a node before it hears from a leader is built with guards on, as it
  would be anywhere else in a 7.2 cluster. The decision no longer depends on how long the node
  has been up.
- The leader and the state machine need no change. They already apply guards whenever the command
  says so, and the command now says so.
- The backup-restore caller gets the same correction, because the fix is in the shared constructor.
- Real mixed clusters (a reachable node that reports a version below 52_000) keep the old
  behaviour, because a known low version still turns guards off.

The patch leaves one case open. A server older than 5.2 in the cluster, combined with a request
arriving on a just-restarted newer node, would now carry guards. 7.2 is not expected to run in a
cluster with servers older than 5.2. If RavenDB wants to cover that case anyway, the next step is
to have the request processor wait (within the existing 15 s) until the version is known before
building the options, or to let the leader fill in the flag when it appends the command.
Either way, deciding at request time from a value that resets on restart is the defect.

**How it was checked:** the patch applies cleanly to the 7.2.7 tree (`git apply --check` and
`patch --dry-run -p1`). It was then built and run in Antithesis: see [How it was checked](#how-it-was-checked).

[b]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNjIuMzI3NDE1MDU0NjY0MDE2In1dLCJvIjoib3IifSx7ImgiOlt7ImMiOiJtb21lbnQuaW5wdXRfaGFzaCIsImYiOiJnZW5lcmFsLmN1c3RvbSIsIm8iOiJtYXRjaGVzIiwidiI6IjE1ODQ4NjkxMDk5NTg0MTkyNjYifV0sIm8iOiJvciJ9XSwibyI6ImFuZCJ9LCJ0Ijp7ImciOmZhbHNlLCJtIjoiIn0sInkiOiJub25lIn19LCJzIjoiOGMzMDgzNjBkMWY1YmRhM2ZiY2M4M2JjZmVkM2VhZDAtNjQtOSJ9

### How it was checked

- **This fix alone:** [fix-verify-1](../runs/fix-verify-1.md) (7.2.7 + this patch, 60 m, full faults): **not verified**; Guarantee 2 still failed, probably through the stale-index retry path described in [claim-acknowledged-for-two-clients](claim-acknowledged-for-two-clients.md).
- **Together with the other fix:** [fix-verify-2](../runs/fix-verify-2.md) ([report](https://honey-whale.antithesis.com/report/VLHM4lQsrSgSjvyAzVLUALjq/YnyKT_AmtQlzBSMAZmshGofnzRWpHfWc0TenqNyzanM.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiWW55S1RfQW10UWx6QlNNQVptc2hHb2ZuelJXcEhmV2MwVGVucU55emFuTS5odG1sIiwicmVwb3J0X2lkIjoiVkxITTRsUXNyU2dTanZ5QXpWTFVBTGpxIn19LCJuYmYiOiIyMDI2LTExLTAxVDA5OjU4OjEzLjAxMzUzMjY2MloifTWI2NVBIL2mCZ8fbwkemX_4SRMkkI0OxScgHkUfmXKs-2R7CNWSfp6L5PBQlHHIgrb4HE_bv2XOyO5BzG-njwc)): 7.2.7 `b8441640` plus [duplicate-create-both-acknowledged.patch](../../fixes/duplicate-create-both-acknowledged.patch) and [claim-acknowledged-for-two-clients.patch](../../fixes/claim-acknowledged-for-two-clients.patch), 90 m, full faults, turbo: **verified**: every Guarantee 2 and 3 assertion passed and every Guarantee 2 and 3 `Sometimes` marker was hit (e.g. concurrent creates rejected, compare-exchange claims racing, cluster-wide re-sends after unknown outcomes). One server abort (exit 134) in that run is investigated separately.

- **The other fix alone:** [fix-verify-3](../runs/fix-verify-3.md) ([report](https://honey-whale.antithesis.com/report/9MInt3BLkS8v0eGA74DFggNp/ioL96FmYWhtjUdKIj5uU7ZAV6rTS_Emti-rt6Iq8xd4.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDE1OjUwOjExLjIwMDE1NjI2NVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiaW9MOTZGbVlXaHRqVWRLSWo1dVU3WkFWNnJUU19FbXRpLXJ0NklxOHhkNC5odG1sIiwicmVwb3J0X2lkIjoiOU1JbnQzQkxrUzh2MGVHQTc0REZnZ05wIn19fRZO2VvY775fjzIFvqRaNGPD2KLpECK8P_JWZTFZgAa7CXKOwO6X0gU_nyiIX0FExgakkKNVejOqpcz4bKhRWAY)): 7.2.7 plus only claim-acknowledged-for-two-clients.patch, 120 m, full faults: Guarantee 3 held completely (every assertion passed, every Sometimes marker hit), while Guarantee 2 still failed (75 failing checks of "account created by more than one acknowledged cluster-wide open"). The claim patch closes the double grant; the duplicate create needs its own patch; both are needed.

- **A longer run with both fixes:** [hunt-4](../runs/hunt-4.md) ([report](https://honey-whale.antithesis.com/report/O_j8zMIP5F3KsrZnhX-ZLCl2/7dUf3y0J6wT6IYMPTD6JsYJKf8ETTXCC8v3DokOAGjo.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiN2RVZjN5MEo2d1Q2SVlNUFRENkpzWUpLZjhFVFRYQ0M4djNEb2tPQUdqby5odG1sIiwicmVwb3J0X2lkIjoiT19qOHpNSVA1RjNLc3JabmhYLVpMQ2wyIn19LCJuYmYiOiIyMDI2LTExLTAxVDE2OjExOjUwLjYyNjI5NjY4MVoifXelqxI9v7-E4bOg8rvNKZz4PENOmaZGK9QO4LA8knvDFtiRJN9Sq5-6iV1mFYBy-w-Cd4dY9bYV8Dq38kW2Xgs)), 300 m, full faults: no guarantee broken; every Guarantee 2 and 3 `Sometimes` marker hit; no server crashes. RavenDB's "We are not able to verify that the cluster-wide transaction was succeeded…" error still appeared (123 times): the client gets an error, not a false success.

## Comparison

This is a new finding, so there is no upstream fix to compare with.

- **Already known?** No match found among RavenDB's GitHub issues for atomic guards or cluster-wide transactions (searched 2026-11-01: closest are [#20404](https://github.com/ravendb/ravendb/issues/20404), atomic guards left behind after delete by query, and [#15387](https://github.com/ravendb/ravendb/issues/15387), index mismatch errors; neither is this). RavenDB's own tracker (issues.hibernatingrhinos.com) was not searched.
- **Still present on the latest code?** Yes, by reading: the `v7.2` branch head (`c4fd7d4a`, 2026-10-29) still has `DisableAtomicDocumentWrites = disableAtomicDocumentWrites || clusterMinVersion < 52_000;` in `ClusterTransactionCommand.cs` (line 134). Not built.
- **Independent agreement:** the adversarial reviewer, working separately and before this analysis, proposed the same mechanism (a restarted node's cluster minimal version of 0 turning atomic guards off).
- **Suggested upstream issue** (not filed):
  - *Title:* Cluster-wide transaction accepted without atomic-guard checks when sent to a node that has just restarted
  - *Description:* After a server restarts, `ClusterCommandsVersionManager.CurrentClusterMinimalVersion` is 0 until the node hears from a leader. A cluster-wide batch arriving in that window builds `ClusterTransactionOptions` with `DisableAtomicDocumentWrites = true` (0 < 52 000), so the transaction is committed without guard checks: two cluster-wide creates of the same new document are both acknowledged and the second overwrites the first. Seen in a 3-node 7.2.7 cluster under process restarts; a version of 0 should be treated as unknown (wait for or fetch the real version), not as a mixed cluster.
