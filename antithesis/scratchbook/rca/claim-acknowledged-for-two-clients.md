# A compare-exchange claim is acknowledged to two clients after a leader change

- **Finding name:** `claim-acknowledged-for-two-clients`
- **Guarantee:** [Guarantee 3](../../../speedrun-report.md#guarantee-3): "A compare-exchange key created with "only if absent" is granted to at most one client, and a compare-exchange update succeeds only if the item's index still matches the one the client read"
- **Version:** RavenDB 7.2.7, [`b8441640`](https://github.com/ravendb/ravendb/commit/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7) (client RavenDB.Client 6.0.105)
- **Summary in the report:** [the finding](../../../speedrun-report.md#claim-acknowledged-for-two-clients)
- **The proposed fix:** [claim-acknowledged-for-two-clients.patch](../../fixes/claim-acknowledged-for-two-clients.patch) ([Fix](#fix))

**Where it failed.** One failing timeline is analysed here, in run `c519f419` ([report](https://honey-whale.antithesis.com/report/FVNVhLsixqEMkg_39qe8GzzA/fAW1t9GeMBo_8FT6c1vSl_8cbZeJ1mizbGHqjvGNexw.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA4OjA3OjI5LjUwNTgxNDE5NFoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiZkFXMXQ5R2VNQm9fOEZUNmMxdlNsXzhjYlplSjFtaXpiR0hxanZHTmV4dy5odG1sIiwicmVwb3J0X2lkIjoiRlZOVmhMc2l4cUVNa2dfMzlxZThHenpBIn19fTGSpkaHHiBYPWzjcQndemeVS2MaRGixYTGYv9AM29azyVQIVIPZg0W10bMqJta14uMncduG_fBvKRrDRWgBwg4)). The same assertion failed 18 times in that run; the 7 seen in the live failure stream were all for the same claim; the failure was also seen 4 times on the unpatched 7.2.7 build in an earlier run.
[Logs explorer at the failing moment](https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNzguMTA5NDA0NjIyMzQ0MyJ9XSwibyI6Im9yIn0seyJoIjpbeyJjIjoibW9tZW50LmlucHV0X2hhc2giLCJmIjoiZ2VuZXJhbC5jdXN0b20iLCJvIjoibWF0Y2hlcyIsInYiOiItNzk0Mzc0MTk0OTcwNTk1MzUxOCJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiJmN2Y2Zjc3MGVkZTIxY2I2NWY0MjVmODJiMTYyMGY3ZS02NC05In0).

| Timeline | Setup | Failure | Log |
|---|---|---|---|
| [Timeline A](#timeline-a) | compare-exchange claims, retry style (one store per node, client failover off), frequent leader elections | "successful compare-exchange write returned an index or value other than its own", at vtime 78.11 | [log](https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNzguMTA5NDA0NjIyMzQ0MyJ9XSwibyI6Im9yIn0seyJoIjpbeyJjIjoibW9tZW50LmlucHV0X2hhc2giLCJmIjoiZ2VuZXJhbC5jdXN0b20iLCJvIjoibWF0Y2hlcyIsInYiOiItNzk0Mzc0MTk0OTcwNTk1MzUxOCJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiJmN2Y2Zjc3MGVkZTIxY2I2NWY0MjVmODJiMTYyMGY3ZS02NC05In0) |

## Symptom

```text
78.1094  ravendb-client  dotnet  Always FAILED:
  "successful compare-exchange write returned an index or value other than its own"
  {"check":"write-answer","key":"claims/0","kind":"claim","expected":0,
   "op_id":"c222754895fb8fd8-1-421199011b70659d","outcome":"acked","produced":110,
   "current_owner":"3e4827737f31d4de-0-3b5a0385011093fb","sends":1,
   "guarantee":"guarantee-3","property":"cmpxchg-unique-claims"}
```

Worker `c222…-421199011b70659d` asked to create `claims/0` only if absent (index 0). The client
sent the request once. The server answered `Successful = true`, `Index = 110`, but the value it
returned (and the value stored at index 110) belongs to worker `3e48…-3b5a0385011093fb`, which
also sent a single create-if-absent of `claims/0` and was also told `Successful = true, Index = 110`.
Two clients each believe they own the key; only one write ever happened.

## How the tests got there

In [Timeline A](#timeline-a):

| vtime / server clock | What happened | Command |
|---|---|---|
| before 78.1 | Workers race to claim, update and release `claims/0..4` with `PutCompareExchangeValueOperation` / `DeleteCompareExchangeValueOperation`, one `DocumentStore` per node, client failover off | `parallel_driver_cmpxchg_claims_retry.sh` (`workload/CmpXchg.cs`) |
| throughout | Network faults, node pauses, CPU throttling, node restarts (data kept), clock jumps on the 3 servers | fault injector |
| 08:02:16.8 | raven1 (node A) leads term 13 and appends worker `c222`'s claim at index 110; it is never committed in term 13 | |
| 08:02:21.5 | raven2 (node B) leads term 14 from index 104; the claim is retried by the server and appended again, at index 110 in term 14; not committed | |
| 08:02:24.2–24.7 | raven1 leads term 15 from index 105; worker `3e48`'s claim is appended and committed at index 110; worker `c222`'s retry is attached to index 110 without being appended | |
| 78.11 | Both workers receive `Successful = true, Index = 110`; the checker fires | `CmpXchg.cs:111` |

## What the logs show

<a id="timeline-a"></a>
### Timeline A: two leader changes while a claim was in flight

[Logs explorer at this moment](https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNzguMTA5NDA0NjIyMzQ0MyJ9XSwibyI6Im9yIn0seyJoIjpbeyJjIjoibW9tZW50LmlucHV0X2hhc2giLCJmIjoiZ2VuZXJhbC5jdXN0b20iLCJvIjoibWF0Y2hlcyIsInYiOiItNzk0Mzc0MTk0OTcwNTk1MzUxOCJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiJmN2Y2Zjc3MGVkZTIxY2I2NWY0MjVmODJiMTYyMGY3ZS02NC05In0). The rows below come from probes run inside the run right after the
failure ([01-client-78.1094046223443.txt](../probes/claim-acknowledged-for-two-clients/01-client-78.1094046223443.txt), [02-client-78.1094046223443.txt](../probes/claim-acknowledged-for-two-clients/02-client-78.1094046223443.txt)). Request
Guids are shortened to 8 characters.

Raft log (`/admin/cluster/log`) on raven1, the leader of term 15, and the stored value:

```text
raven1 log   Index Term Type                                 UniqueRequestId
             104   14   Noop for B in term 14                2785dc14
             105   15   Noop for A in term 15                196a4024
             106   15   ClusterTransactionCommand            324bd62d
             107   15   UpdateLicenseLimitsCommand           bdade8a4
             108   15   ClusterTransactionCommand            c3f7e2c9
             109   15   ClusterTransactionCommand            d192d313
             110   15   AddOrUpdateCompareExchangeCommand    e642a4d8  Key claims/0, Owner 3e48…3b5a0385011093fb
             111   15   ClusterTransactionCommand            e73f3a16
             112   15   UpdateServerPublishedUrlsCommand     4aa235d4
cmpxchg claims/0 now: {"Owner":"3e4827737f31d4de-0-3b5a0385011093fb"}, Index 110
ledger: c222…421199011b70659d claim expected 0 -> acked Produced 110 Sends 1
        3e48…3b5a0385011093fb claim expected 0 -> acked Produced 110 Sends 1
```

Request-history rows (`/admin/debug/cluster/history-logs`, indexes 104–112), at 08:02:25:

```text
node    Date(server)   Guid      Index Term Committed Type                               State
raven1  08:02:16.807   5be50742  110   13   0         AddOrUpdateCompareExchangeCommand  Appended
raven1  08:02:16.784   927ebd32  109   13   0         ClusterTransactionCommand          Appended
raven1  08:02:16.69…   20f1160c… 104–108, 111, 112 in term 13, all Appended, CommittedTerm 0
raven1  08:02:21.527   2785dc14  104   14   14        Noop for B in term 14              Committed
raven1  08:02:24.221   196a4024  105   15   15        Noop for A in term 15              Committed
raven1  08:02:24.677   e642a4d8  110   15   15        AddOrUpdateCompareExchangeCommand  Committed
raven2  08:02:21.476   2785dc14  104   14   14        Noop for B in term 14              Committed
raven2  08:02:21.478   f2e96633  105   14   0         ClusterTransactionCommand          Appended
raven2  08:02:21.478   5be50742  110   14   0         AddOrUpdateCompareExchangeCommand  Appended
raven2  08:02:21.500   927ebd32  111   14   0         ClusterTransactionCommand          Appended
raven2  08:02:21.508   0f5fbbbc  112   14   0         ClusterTransactionCommand          Appended
raven2  08:02:24.916   e642a4d8  110   14   15        AddOrUpdateCompareExchangeCommand  Committed
raven3  (no rows in 104–112: its history was behind)
```

What this shows (observed):
- **Request `5be50742` was appended at index 110 twice and committed never.** raven1 appended it in
  term 13 (08:02:16.807) and raven2 appended it again in term 14 (08:02:21.478). Neither term
  committed it: raven1's log for term 15 has `e642a4d8` at 110 and no entry carrying `5be50742`
  anywhere in 104–114.
- **Index 110 was committed in term 15 with a different request, `e642a4d8`,** whose value is
  worker `3e48`'s claim. That is the only claim of `claims/0` that was applied.
- **The truncated rows were never cancelled.** raven1 still lists its term-13 rows for 104–112 as
  `Appended`, CommittedTerm 0, with no exception, although its log at those indexes was replaced
  by term 14 and term 15 entries. raven2 likewise keeps its term-14 rows for 105, 110, 111, 112
  as `Appended`. `5be50742`'s row on raven1 still says "index 110".
- **Both workers were told index 110** (ledger lines above, and the assertion's `produced: 110`).

Inferred (not directly visible in the rows):
- `5be50742` is worker `c222`'s claim. The history rows don't show command bodies; it is the only
  other `AddOrUpdateCompareExchangeCommand` ever placed at index 110, it was never applied, and
  `c222` was answered with index 110 and `3e48`'s value.
- The final attempt of `5be50742` reached raven1 as leader of term 15 (the server-side retry of
  `SendToLeaderAsync` re-sends the same command, with the same request id, to whoever leads), found
  the stale history row "5be50742 at index 110" there, and was attached to index 110 without being
  appended. This is the only code path (below) by which a request that is absent from the leader's
  log can be completed with an index.

## Root cause

**In plain words.** The Raft leader deduplicates retried commands by their request id, using a
local "request history" table that records at which log index each request was appended. When a
retry arrives and the history says "already appended at index 110, not committed yet", the leader
does not append it again: it just waits for index 110 to be committed and hands the retry whatever
result index 110 produces. But the history row can be stale: after a leader change the log entry
at index 110 may have been truncated and replaced by a different command. The leader never checks
that the entry at that index is still the same request, and the waiters for an index don't know
which request they wait for. So the retry is completed with the other command's result.
For compare-exchange, `Successful` is computed as "the index of the stored item equals the Raft
index I got back", which is true for both, so both clients are told they won.

**Precisely** (paths relative to the repo root):

1. Handler. `src/Raven.Server/Web/System/Processors/CompareExchange/CompareExchangeHandlerProcessorForPutCompareExchangeValue.cs:41-53`
   builds `AddOrUpdateCompareExchangeCommand` with the client's raft request id, calls
   `ServerStore.SendToLeaderAsync` (`:45`) and reports `Successful = result.Index == raftIndex`
   (`:53`). Both values come from the same `(index, result)` pair returned by the leader, so
   whatever index the leader completes the request with is reported as success when that index
   holds a compare-exchange item.
2. Retry. `src/Raven.Server/Rachis/RachisConsensus.cs:961-1035` (`SendToLeaderAsync`) loops until
   a leader accepts the command: on a `NotLeadingException` from the local leader it retries
   (`:984-988`); otherwise it forwards to the current leader (`:1012-1013`, `PutRaftCommand`).
   Every attempt carries the same `UniqueRequestId`. When a leader steps down, waiters above the
   commit index fail with `NotLeadingException` (`src/Raven.Server/Rachis/Leader.cs:737-767`), which
   triggers the next attempt.
3. Dedup on the leader. `src/Raven.Server/Rachis/Commands/Leader.RachisMergedCommand.cs:105-162`:
   - `:105` `LogHistory.HasHistoryLog(context, Command.UniqueRequestId, out index, …)` returns the
     index stored in the history row.
   - `:108-134` if that index is committed, the stored result is returned (correct only if the
     row is committed for this request).
   - Otherwise, the code falls through to `:146-162` and **registers a waiter on `_entries[index]`
     using the row's index, without appending anything and without checking that the leader's
     log entry at `index` is this request** (or that the log even reaches that index).
   - Only when there is no history row at all is the command appended (`:136-144`,
     `InsertToLeaderLog`, which records the history row at `RachisConsensus.cs:1483`).
4. Waiters are keyed only by index. `Leader.cs:528-546` completes every `_entries[k]` with
   `k <= lastCommit` with `(CommandIndex, Result)`, and `Leader.cs:901-915` (`SetStateOf`, called
   from the state machine, e.g. `src/Raven.Server/ServerWide/ClusterStateMachine.cs:555-558` for
   `AddOrUpdateCompareExchangeCommand` and `:345` for `ClusterTransactionCommand`) stores the
   result of whichever command was applied at that index. If the waiter was created in step 3 for
   request X but index 110 is applied for request Y, X receives Y's result. Two merged commands for
   the same index even share the same `CommandState` (`Leader.RachisMergedCommand.cs:146`).
5. Why the row is stale. History rows are written once per request id and never moved:
   `src/Raven.Server/Rachis/RachisLogHistory.cs:145-148` (`InsertHistoryLog`) returns early when
   a row for the request id already exists, so a later append of the same request at another
   index (or in another term) does not update it. When a follower truncates a divergent suffix
   (`RachisConsensus.cs:1648-1667`), it calls `CancelHistoryEntriesFrom(context, entry.Index, term, …)`
   where `term` is the term of the *local entry being removed* (`:1650`), and
   `CancelHistoryEntriesFrom` skips exactly the rows whose term equals that value
   (`RachisLogHistory.cs:310-311`). So the rows of the truncated term are left as `Appended`
   with no exception, which is what the probe shows on raven1 (term 13) and raven2 (term 14).
   This second defect is not required for the failure: even a properly cancelled row is still
   `Appended` with an index above the commit index, and step 3 would still wait on that index.

Tied to Timeline A: raven1 recorded "5be50742 at 110, term 13" (step 5), lost leadership, and
truncated 104–112 on receiving term 14's entry at 104 without cancelling the rows (step 5). In
term 15 raven1 led again, appended `e642a4d8` at 110 from scratch (no history row for it), and when
`5be50742` was retried to it (step 2) the stale row sent the retry to step 3's fall-through: a waiter
on index 110 instead of an append. Index 110 committed `e642a4d8`; both waiters were completed with
`CompareExchangeResult{Index 110, Value 3e48}` (step 4), and both handlers reported success (step 1).

**Cluster-wide transactions.** The same mechanism applies to `ClusterTransactionCommand`, which
goes through the same `SendToLeaderAsync` → `RachisMergedCommand` path with the raft request id as
its `UniqueRequestId`. In this very timeline `927ebd32` (a cluster-wide transaction appended at 109
in term 13 and at 111 in term 14) was never committed, and its stale row on raven1 points at
index 109, which term 15 committed with another cluster-wide transaction, `d192d313`. What the
client of such a retry sees depends on the command at the stolen index
(`src/Raven.Server/Documents/Handlers/Processors/Batches/AbstractClusterTransactionRequestProcessor.cs:79-80,127-155`):
- another `ClusterTransactionCommand` that the database has already applied: the result is that
  transaction's `ClusterTransactionResult` (`:137-141`); `WaitForDatabaseCompletion` doesn't wait
  because the database's last cluster-wide index is already at or past it
  (`ClusterTransactionRequestProcessor.cs:37-40`), and the client gets **a successful
  `SaveChanges` with the other transaction's results while its own writes were never committed**;
- another `ClusterTransactionCommand` not yet applied by the database: the handler waits on its own
  task id, which never completes, until the request is cancelled (client timeout);
- any other command type (result not a `ClusterTransactionResult`): the handler waits for the
  commit index and looks up its own request id in the history (`:145-151`); the stale row has no
  result, so it throws "We are not able to verify that the cluster-wide transaction was succeeded.
  please consider to upgrade your leader to the latest stable version." That is exactly the error
  the orchestrator observed in run `8efc22e8` (vtime 100.66) with all servers on 7.2.7, where the
  "old leader" explanation in the message cannot apply. The same error also follows when a stale
  row's index is already at or below the commit index (step 3, `:108-131` returns `(index, null)`).

The same run's assertion export also has 13 "transfer record missing after its acknowledged
cluster-wide transaction" failures with `record_on_nodes: []` (acknowledged, present on no node),
and one "account created by an acknowledged cluster-wide open names a different creator". Both are
what the first case predicts, but they were not traced to history rows here. The separate "acknowledged
write missing on a node after the convergence window" failure (one record missing on raven1 only)
is not explained by this mechanism, which would make a record missing on every node.

## Fix

**The patch:** [claim-acknowledged-for-two-clients.patch](../../fixes/claim-acknowledged-for-two-clients.patch)

Two small changes, both in Rachis:

1. **Don't trust a stale history row** (`Leader.RachisMergedCommand.cs`). When a history row exists
   for the request but is not committed, the leader now checks its own log at that index
   (new `RachisConsensus.IsRequestIdAtIndex`). If the index is beyond the log, or the entry there
   carries a different request id, the earlier append was truncated: the command is appended again
   as a new command instead of waiting on (or returning the result of) that index. If the entry is
   still this request, behaviour is unchanged (wait for it). If the entry was compacted away and
   can't be checked, or the row is committed, behaviour is unchanged.
2. **Keep the row pointing at the latest append** (`RachisLogHistory.InsertHistoryLog`). An existing
   row that is not committed is overwritten with the new index and term (state `Appended`, no
   exception) instead of being kept. Without this, after a re-append the row would still point at
   the old index, and a further retry would append the command a third time. Committed rows are
   kept as before.

Why this covers the cases above: a leader never truncates its own log while it leads, and when it
steps down every waiter above the commit index fails (`Leader.cs:737-767`). So checking, at the
moment the waiter is registered, that the leader's entry at that index carries the request id
guarantees the waiter can only be completed by this request's own apply. Cluster-wide transactions
get the same protection because they use the same path. The cancellation bug in step 5 is left as
is: with the fix, a cancelled-or-not stale row is detected by the log check either way.

**Patch check:** the patch applies with `patch --dry-run -p1` and `git apply --check`
from the repo root; it was then built and run in Antithesis: see [How it was checked](#how-it-was-checked).

### How it was checked

- **Together with the other fix:** [fix-verify-2](../runs/fix-verify-2.md) ([report](https://honey-whale.antithesis.com/report/VLHM4lQsrSgSjvyAzVLUALjq/YnyKT_AmtQlzBSMAZmshGofnzRWpHfWc0TenqNyzanM.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiWW55S1RfQW10UWx6QlNNQVptc2hHb2ZuelJXcEhmV2MwVGVucU55emFuTS5odG1sIiwicmVwb3J0X2lkIjoiVkxITTRsUXNyU2dTanZ5QXpWTFVBTGpxIn19LCJuYmYiOiIyMDI2LTExLTAxVDA5OjU4OjEzLjAxMzUzMjY2MloifTWI2NVBIL2mCZ8fbwkemX_4SRMkkI0OxScgHkUfmXKs-2R7CNWSfp6L5PBQlHHIgrb4HE_bv2XOyO5BzG-njwc)): 7.2.7 `b8441640` plus [duplicate-create-both-acknowledged.patch](../../fixes/duplicate-create-both-acknowledged.patch) and [claim-acknowledged-for-two-clients.patch](../../fixes/claim-acknowledged-for-two-clients.patch), 90 m, full faults, turbo: **verified**: every Guarantee 2 and 3 assertion passed and every Guarantee 2 and 3 `Sometimes` marker was hit (e.g. concurrent creates rejected, compare-exchange claims racing, cluster-wide re-sends after unknown outcomes). One server abort (exit 134) in that run is investigated separately.

- **The other fix alone:** [fix-verify-3](../runs/fix-verify-3.md) ([report](https://honey-whale.antithesis.com/report/9MInt3BLkS8v0eGA74DFggNp/ioL96FmYWhtjUdKIj5uU7ZAV6rTS_Emti-rt6Iq8xd4.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDE1OjUwOjExLjIwMDE1NjI2NVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiaW9MOTZGbVlXaHRqVWRLSWo1dVU3WkFWNnJUU19FbXRpLXJ0NklxOHhkNC5odG1sIiwicmVwb3J0X2lkIjoiOU1JbnQzQkxrUzh2MGVHQTc0REZnZ05wIn19fRZO2VvY775fjzIFvqRaNGPD2KLpECK8P_JWZTFZgAa7CXKOwO6X0gU_nyiIX0FExgakkKNVejOqpcz4bKhRWAY)): 7.2.7 plus only claim-acknowledged-for-two-clients.patch, 120 m, full faults: Guarantee 3 held completely (every assertion passed, every Sometimes marker hit), while Guarantee 2 still failed (75 failing checks of "account created by more than one acknowledged cluster-wide open"). The claim patch closes the double grant; the duplicate create needs its own patch; both are needed.

- **A longer run with both fixes:** [hunt-4](../runs/hunt-4.md) ([report](https://honey-whale.antithesis.com/report/O_j8zMIP5F3KsrZnhX-ZLCl2/7dUf3y0J6wT6IYMPTD6JsYJKf8ETTXCC8v3DokOAGjo.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiN2RVZjN5MEo2d1Q2SVlNUFRENkpzWUpLZjhFVFRYQ0M4djNEb2tPQUdqby5odG1sIiwicmVwb3J0X2lkIjoiT19qOHpNSVA1RjNLc3JabmhYLVpMQ2wyIn19LCJuYmYiOiIyMDI2LTExLTAxVDE2OjExOjUwLjYyNjI5NjY4MVoifXelqxI9v7-E4bOg8rvNKZz4PENOmaZGK9QO4LA8knvDFtiRJN9Sq5-6iV1mFYBy-w-Cd4dY9bYV8Dq38kW2Xgs)), 300 m, full faults: no guarantee broken; every Guarantee 2 and 3 `Sometimes` marker hit; no server crashes. RavenDB's "We are not able to verify that the cluster-wide transaction was succeeded…" error still appeared (123 times): the client gets an error, not a false success.

## Comparison

This is a new finding, so there is no upstream fix to compare with.

- **Already known?** No match found among RavenDB's GitHub issues (searched 2026-11-01 for compare-exchange and atomic-guard reports). RavenDB's own tracker (issues.hibernatingrhinos.com) was not searched.
- **Still present on the latest code?** Yes, by reading: `src/Raven.Server/Rachis/Commands/Leader.RachisMergedCommand.cs` on the `v7.2` branch head (`c4fd7d4a`, 2026-10-29) is identical to 7.2.7. Not built.
- **Independent agreement:** the adversarial reviewer, working separately before this analysis, proposed the same path (a request-history row left pointing at a truncated index, and the leader reusing that index for a retried request). The history-log probe, taken after that review, shows the stale row directly.
- **Related:** the same path can acknowledge a cluster-wide transaction that was never committed, which may explain some of the [duplicate-create](duplicate-create-both-acknowledged.md) failures that remained with that finding's fix applied, and RavenDB's own error "We are not able to verify that the cluster-wide transaction was succeeded…" seen in run `8efc22e8fb504a94d034b76790f15ea5-64-9`.
- **Suggested upstream issue** (not filed):
  - *Title:* Retried Raft command acknowledged with another command's result after a leader change (compare-exchange double grant)
  - *Description:* When a retried command's request-history row says "appended at N, not committed", `RachisMergedCommand` waits on index N without checking the entry at N is still that request. After a leader change truncates N and commits a different command there, the retry gets that command's result, and the compare-exchange handler reports `Successful` because the indexes match. Seen on a 3-node 7.2.7 cluster under leader churn: two clients were both told their create-if-absent of the same key succeeded.
