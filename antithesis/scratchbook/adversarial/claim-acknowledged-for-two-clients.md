# Adversarial review: claim-acknowledged-for-two-clients

Finding under review: [../violations/claim-acknowledged-for-two-clients.md](../violations/claim-acknowledged-for-two-clients.md)
(probes: [../probes/claim-acknowledged-for-two-clients/](../probes/claim-acknowledged-for-two-clients/), live stream:
[../logs/live-fixverify-1.ndjson](../logs/live-fixverify-1.ndjson), earlier unpatched failures:
[../logs/props-iterate-3.json](../logs/props-iterate-3.json)).

**Verdict: stands.** I found no harness, configuration or checker explanation. `Successful` is computed on the
server, and the client passes it through unchanged. The server returned `{Index: 110, Value: <3e48's value>, Successful: true}`
to `c2227548…`'s request, and the reason is in RavenDB's own Raft code. I found a server path that produces exactly this
answer, and it needs only leader churn, which is inside the guarantee's promise. The path is a request id whose
**raft-history row still points at an index whose log entry was truncated and replaced**. The leader's dedup step
then attaches the request to whatever command commits at that index (details in section 2). The probe that would
confirm the path is in section 5. Confirming it is root-cause work, not a remaining doubt about the harness.

## 1. Ledger and checker soundness: sound

- **Two logical operations, not one.** The op ids are `c222754895fb8fd8-1-421199011b70659d` and
  `3e4827737f31d4de-0-3b5a0385011093fb`. They have different run prefixes (SDK random hex) and different worker
  suffixes, and each has its own intent/acked pair. Each `SendAsync` call builds a new `PutCompareExchangeValueOperation`.
  A new operation gets a new command object and with it a new `RaftUniqueRequestId = RaftIdGenerator.NewId()` (a GUID,
  `PutCompareExchangeValueOperation.cs:103`). A re-send of one op can't produce a second op id.
- **No hidden re-send.** `Sends` counts `OnBeforeRequest`, which fires on every executor attempt. Both lines say
  `Sends: 1`. A client re-send would carry the same request id anyway, so it can't pick up another client's value.
- **CompareExchangeResult is read as sent.** `ParseFromBlittable` copies `Index`, `Successful` and `Value` straight
  from the response (`CompareExchangeResult.cs:28-43`). The 6.0.105 client has the same shape as far as I know: the
  wire format comes from the server's `DynamicJsonValue`. The client computes nothing.
- **Not an "already holds the same value" answer.** For a create with index 0 on an existing key,
  `AddOrUpdateCompareExchangeCommand` returns the *existing* index, which is not the request's raft index, so
  `Successful` would be false. The two values also differ (two different owners), so "same value" can't apply.
- **"produced 110" is real.** The asserting client got `produced: 110, current_owner: 3e4827…` straight from the
  response (live event, `CmpXchg.cs:88-112`). The server writes `Successful = result.Index == raftIndex`
  (`CompareExchangeHandlerProcessorForPutCompareExchangeValue.cs:53`). So `SendToLeaderAsync` returned
  `raftIndex = 110` **for `c2227548…`'s command**, together with the apply result of the command stored at 110, which
  is `3e48…`'s (`UniqueRequestId e642a4d8…`, owner `3e48…`, term 15, in raven1's log).
- **All 7 live events are one event.** They share the op id and come from branches of one history, so they count
  as one occurrence.

## 2. RavenDB semantics: no documented allowance; an undocumented mechanism fits

RavenDB documents nothing that lets a put return `Successful=true` when its own command wasn't the one applied.
The docs describe compare-exchange as atomic and index-checked, and say it enforces uniqueness. I traced every
way the server can pair a request with an index:

- **Leader path.** `RachisConsensus.SendToLeaderAsync` (`RachisConsensus.cs:961-1036`) loops. It catches
  `NotLeadingException`/`ConcurrencyException` from `PutToLeaderAsync` and **retries with the same command object
  (same request id)**. A follower forwards to the leader (`/admin/rachis/send` → `PutToLeaderAsync`,
  `RachisAdminHandler.cs:65`) and retries while the leader hasn't been reached. When a leader is disposed, its
  uncommitted waiters fail with `NotLeadingException` (`Leader.cs:737-766`). That exception feeds straight back into this retry.
- **Dedup by request id** (`Leader.RachisMergedCommand.cs:105-143`). `LogHistory.HasHistoryLog(guid)` returns the
  index that the history row recorded. If `lastCommitted >= index`, the request is answered from history. **If
  `lastCommitted < index`, the code falls through with that index and doesn't append. It then attaches the request to
  `_leader._entries[index]`, creating that slot if it's empty.** The fall-through ignores the row's
  status (`Appended` or cancelled) and never checks that the entry now at that index carries this request id.
  When the leader applies that index, `SetStateOf(index, result)` stores the result of *whatever command is at that
  index*. Every request attached to the slot gets `(index, result)`. Any command later inserted at that index
  (`InsertToLeaderLog` → `TryGetValue(index)` succeeds) shares the same TaskCompletionSource.
- **Stale history rows survive truncation.** On a log divergence, `AppendEntries` deletes the local entries and calls
  `LogHistory.CancelHistoryEntriesFrom(context, entry.Index, term, …)` with `term` = **the local, divergent entry's
  term** (`RachisConsensus.cs:1647-1667`). `CancelHistoryEntriesFrom` then *skips* rows whose term equals that value
  (`RachisLogHistory.cs:310-311`), which are exactly the truncated ones. They stay `Appended`, mapping
  their guid to an index that now holds a different command. (Even a cancelled row wouldn't help, given the
  fall-through above.)

**The path these produce, and how it matches the probe:** raven3's log has `Noop for A in term 13` at 101, so raven1 led term 13.
raven1's log has a term-13 entry at 103, then `Noop for B in term 14` at 104 and `Noop for A in term 15` at 105.
So raven1 led term 13 and appended entries past 103 that weren't replicated. raven2 won term 14 and truncated
raven1 from 104 on, but the term-13 history rows were kept (skipped). raven1 then won term 15 and appended 105,
106, … up to 110 = `3e48…`'s put. If `c2227548…`'s put had been appended by raven1 at 110 in term 13,
the following happens. Its waiter fails with `NotLeadingException` when the term-13 leader is disposed.
`SendToLeaderAsync` keeps retrying on raven1, because forwarding to raven2 fails without reaching it, which is normal
under a partition. Once raven1 leads term 15, `HasHistoryLog(c222's guid)` returns 110 while `lastCommitted < 110`,
so the request attaches to slot 110. Both requests then receive `(110, 3e48's result)` and both compute
`Successful = true`. The client made one HTTP send, and all retries happened inside the server. This matches
every observation: both ledger lines are `acked` with `Produced 110`, `Sends 1` each, a single entry at 110 with
`3e48…`'s request id, no entry carrying `c2227548…`'s value, and the stored value `3e48…`@110.

I haven't seen `c2227548…`'s request id or raven1's history rows directly, so the exact path is inferred from code.
That affects *where* the bug is, not *whether* the server gave the answer: the server did report success.

## 3. Harness intervention, configuration, faults: none fit

- **Harness intervention.** The SUT image is a plain `dotnet publish` of 7.2.7 with `ENTRYPOINT Raven.Server`. It has
  no supervisor, restart script, `LD_PRELOAD` or shim. `patches/common/` is empty. The fix-check build adds only
  `zz-fix-duplicate-create-both-acknowledged.patch` (identical to `fixes/duplicate-create-both-acknowledged.patch`).
- **The patch.** It changes only `ClusterTransactionOptions` in `ClusterTransactionCommand.cs`, which sets
  `DisableAtomicDocumentWrites` for cluster-wide transactions. Compare-exchange puts use
  `AddOrUpdateCompareExchangeCommand` through `CompareExchangeHandlerProcessorForPutCompareExchangeValue`, which never
  builds `ClusterTransactionOptions`. Rachis, the history log and leader dedup are untouched. The check also failed 4
  times on unpatched 7.2.7 (iterate-3), so the patch can't be the cause.
- **Tuning.** The tuned settings are rehab time, replica-add time and replication reconnect backoff. None of them
  touches elections, `OperationTimeout`, `ElectionTimeout` or `LogHistoryMaxEntries`, and all Rachis settings are at
  their defaults.
- **Faults.** The enabling condition is leader churn: terms 13→15 around index 104-110, with an uncommitted
  tail truncated. That is the ordinary Raft fault model (partitions, node restarts with their disks kept on named
  volumes), and compare-exchange's uniqueness promise must hold under it. Raft safety must not depend on clocks.
  Clock jumps can add churn (`EnsureThatWeHaveLeadership` uses `DateTime.UtcNow`), but more churn is not a
  harness artifact. The path above uses no wall-clock decision. No fault destroyed data: the stored value matches
  the log on raven1.
- **Probe artifacts.** The probe isn't involved in the symptom: it started after the assertion (vtime 78.12, after
  78.11) and only reads.

## 4. Reproduction

- One occurrence on the patched build (fix-check run `c519f419…-64-9`, timeline A, all 7 events the same op).
- 4 counterexamples of the same check on unpatched 7.2.7 (iterate-3, `d7115776…-64-9`, network faults only).
  Their details weren't captured, so "same mechanism" is assumed, not shown. The fact that it fired with network
  faults only fits a partition-driven leader change.

**Corrections to the finding's write-up** (they don't affect the verdict):
- The probe output does **not** show index 110 on raven2. raven2's excerpt stops at 127…120 (`head -40`), and only
  raven1's shows 110.
- The probe wasn't "a few ms later". Each `/admin/cluster/log` curl ran until its 10 s timeout (the output
  was cut off), so the three node reads span vtime 78→108, and the stored-value read happened at 108.

## 5. What would strengthen it / settle the mechanism

1. In a probe of the failing timeline, `GET /admin/debug/cluster/history-logs` on each node
   (`RachisAdminHandler.cs:181`). Expect raven1 to hold **two rows with Index 110**: `e642a4d8…` (Committed, term 15)
   and a second guid with State `Appended` (or cancelled) and term 13, which would be `c2227548…`'s request. A probe
   that rewinds to vtime ~70-78 and pulls history-logs plus raven1's server log (leader dispose in term 13,
   `NotLeadingException` retries) would pin the order down.
2. Log the request id in the workload. Have the driver record `RaftUniqueRequestId` (or send a custom request
   id), so the ledger line can be joined to the history row.
3. Get counterexample details for the unpatched iterate-3 failures (the same probe), to show it's the same mechanism on stock 7.2.7.
4. Write a deterministic RavenDB unit test: the leader appends command X at index N, then loses leadership before
   commit, and the new leader truncates N. Re-elect the old node with a log shorter than N, re-send X's request id,
   then commit command Y at N. If X is answered `(N, Y's result)`, the bug is shown without Antithesis.
