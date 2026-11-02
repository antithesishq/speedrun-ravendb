# Briefing: RavenDB · RavenDB 7.2.7

<!-- Internal: for the customer-facing engineer who will turn this into a demo, a blog post or a
presentation. Never share this file with the customer. -->

**Status:** {{STATUS}}
**Dates:** 2026-11-01 03:33 UTC → {{END}} · **Skill:** speedrun v0.7, variant baseline
**Budget used:** {{RUN_COUNTS}} · run-hours {{RUN_HOURS}} / 40 · elapsed {{ELAPSED}}
**Customer report:** [speedrun-report.md](speedrun-report.md)

## The short version

Two real, new consistency bugs in RavenDB 7.2.7, both "the cluster acknowledged a write and then lost it", both root-caused to specific server lines, and both still on the `v7.2` branch head. Lead with [the compare-exchange double grant](speedrun-report.md#claim-acknowledged-for-two-clients): the servers' own request-history logs show the two appends and the different commit directly (one request appended at index 110 in terms 13 and 14, a different command committed at 110 in term 15); the final step, the request attached to index 110, is inferred from code, two independent reviewers reached the same mechanism, and with both patches every Guarantee 2 and 3 check held for 90 minutes with every hard case reached. [The duplicate cluster-wide create](speedrun-report.md#duplicate-create-both-acknowledged) is the same symptom as the known bug RavenDB-22294 (fixed in 2024), reached on today's release by a different path. The caveat not to forget: nothing has been reported to RavenDB yet, so coordinate disclosure before any public content.

## Sharing the report

- **Safe to share as is:** [speedrun-report.md](speedrun-report.md). Its relative links point to these files; share them with it, or the links break:
  - [antithesis/scratchbook/rca/duplicate-create-both-acknowledged.md](antithesis/scratchbook/rca/duplicate-create-both-acknowledged.md)
  - [antithesis/scratchbook/rca/claim-acknowledged-for-two-clients.md](antithesis/scratchbook/rca/claim-acknowledged-for-two-clients.md)
  - [antithesis/fixes/duplicate-create-both-acknowledged.patch](antithesis/fixes/duplicate-create-both-acknowledged.patch)
  - [antithesis/fixes/claim-acknowledged-for-two-clients.patch](antithesis/fixes/claim-acknowledged-for-two-clients.patch)
  - [antithesis/scratchbook/violations/server-aborts-during-restart.md](antithesis/scratchbook/violations/server-aborts-during-restart.md) (linked from Scope and limits)
  - the run digests the root-cause files link to: [fix-verify-1](antithesis/scratchbook/runs/fix-verify-1.md), [fix-verify-2](antithesis/scratchbook/runs/fix-verify-2.md), [fix-verify-3](antithesis/scratchbook/runs/fix-verify-3.md), [hunt-4](antithesis/scratchbook/runs/hunt-4.md); and [probes/](antithesis/scratchbook/probes/), which the root-cause and abort files cite
  - The shared files still link to a few internal files ([guarantees.md](antithesis/scratchbook/guarantees.md), [false-positives.md](antithesis/scratchbook/false-positives.md), other run digests). Those links will break in the customer copy unless those files are sent too; they are internal working notes, so review them first. The run digests' links to this briefing were removed.
  - [speedrun-tests.md](speedrun-tests.md), which the report links for every command, and the test code in [antithesis/test/](antithesis/test/), the [Dockerfile](antithesis/sut/Dockerfile) and the [compose file](antithesis/config/docker-compose.yaml)
- **The report's run links carry access tokens.** Anyone with one can open that run's report. Remove them before publishing anything publicly.
- **Never share the licence file** `antithesis/config/license.json` (the user's RavenDB key; it is also baked into the server images in the honey-whale registry). Strip it from any archive of the workspace.
- **Not for the customer:** this briefing and the rest of the scratchbook. The report mentions the unconfirmed [server abort during restart](#server-aborts-during-restart) in Scope and limits, labelled unconfirmed; it leaves out the false positives.
- **Disclosure:** neither finding has been reported upstream. Each root-cause file ends with a suggested issue title and description. RavenDB's tracker is issues.hibernatingrhinos.com.
- **Licence on sharing results:** RavenDB's [EULA](https://github.com/ravendb/ravendb/blob/b84416401c6cd51a7d9a17f6d2fc7604b739fdf7/LICENSE.txt) licenses the server under AGPLv3 and the client under MIT; a search of it found no clause on publishing benchmarks or test results (the only "publishing" mention is about RavenDB publishing changes to its terms). The tests ran under a RavenDB Community licence key supplied by the user; check the Community licence's own terms before publishing results publicly.

## How confident we are

| Finding | Guarantee broken | Failing examples / runs | Adversarial verdict | Root cause | Fix check |
|---|---|---|---|---|---|
| [Duplicate cluster-wide create acknowledged twice](speedrun-report.md#duplicate-create-both-acknowledged) | [Guarantee 2](speedrun-report.md#guarantee-2) | {{DUP_SEEN}} | stands ([review](antithesis/scratchbook/adversarial/duplicate-create-both-acknowledged.md)) | [new](antithesis/scratchbook/rca/duplicate-create-both-acknowledged.md#comparison) | alone: not verified ([fix-verify-1](antithesis/scratchbook/runs/fix-verify-1.md)); needed: with only the other fix the duplicate create stayed ([fix-verify-3](antithesis/scratchbook/runs/fix-verify-3.md)); with both fixes: verified ([fix-verify-2]({{URL_cee80432}})) |
| [Compare-exchange claim acknowledged to two clients](speedrun-report.md#claim-acknowledged-for-two-clients) | [Guarantee 3](speedrun-report.md#guarantee-3) (and 2) | {{CLAIM_SEEN}} | stands ([review](antithesis/scratchbook/adversarial/claim-acknowledged-for-two-clients.md)) | [new](antithesis/scratchbook/rca/claim-acknowledged-for-two-clients.md#comparison) | alone: Guarantee 3 verified ([fix-verify-3](antithesis/scratchbook/runs/fix-verify-3.md)); with both fixes: verified ([fix-verify-2]({{URL_cee80432}}), [hunt-4](antithesis/scratchbook/runs/hunt-4.md)) |

**Caveats:**
- The root-cause analyses were blinded procedurally (no adversarial review, no upstream fix, no hypotheses in their inputs; the duplicate-create agent's inputs were checked for hints). The model may still have seen related RavenDB code or bugs in training data. Both adversarial reviewers proposed the same mechanisms before the blinded analyses, independently.
- **Mechanism evidence differs between the two.** The double grant's appends and commit are observed directly in the servers' request-history logs; the attach-to-index step is inferred from code. The duplicate create's (version 0 after restart) is inferred from code plus a fingerprint (a guard-less change vector, a restart seconds before); the restarted node's version reading 0 at that moment was not observed.
- The duplicate-create patch alone did not stop the Guarantee 2 failures; only the combination did. So the report presents the fixes as a pair, and doesn't claim the first patch fixes its symptom by itself.
- Faults include clock jumps; neither mechanism depends on wall-clock time, and a 300-minute run with no clock jumps or throttling ([`81c69667`]({{URL_81c69667}}), [digest](antithesis/scratchbook/runs/hunt-6.md)) still showed both findings.
- Tuned settings (rehab 15 s, adding a replica 60 s, replication retry cap 30 s) play no part in either mechanism, per both adversarial reviews. The 2-recyclable-journals setting and the 20 GB machine were added later, after the reviews, and weren't reviewed; both findings appeared before and after them.

## Unconfirmed findings

<a id="server-aborts-during-restart"></a>
### A RavenDB server sometimes aborts while restarting after it was killed

- **What was seen:** "No unexpected crashes: Raven.Server" and container exit code 134 during restarts after Antithesis killed a server: {{ABORT_SEEN}}. No [Guarantee 6](speedrun-report.md#guarantee-6) check failed in the runs with an abort. The report mentions it under Scope and limits, labelled unconfirmed.
- **The specific doubt:** the cause. The abort message went to the server's console, which Antithesis captures, but the log-download service hung all day, so it couldn't be read. In the 5 GB-disk runs a full disk may contribute; the vtime-48.6 case had ample disk.
- **What was tried:** a debugging session at the fix-verify-2 crash; seven replays from vtime 47.0 all restarted cleanly (it's rare and timing-dependent). [Probe outputs](antithesis/scratchbook/probes/server-abort-134/).
- **What would settle it:** the console output at a crash moment, once the log service works: `snouty runs logs cee804329fea350775509067de04a8f6-64-9 -- -2346449524264979323 48.57320362376049` ([log][abort-log]).
- **Evidence:** [write-up](antithesis/scratchbook/violations/server-aborts-during-restart.md). No adversarial review (cause unknown, so nothing to defend against yet).

## Leads

- **History rows of truncated entries aren't cancelled** (the double-grant root cause, step 5): `CancelHistoryEntriesFrom` is passed the truncated entry's own term and skips exactly the rows it should cancel. The blinded analysis says it isn't needed for the failure but keeps rows stale longer. Not separately tested.
- **A misleading server error:** "We are not able to verify that the cluster-wide transaction was succeeded. please consider to upgrade your leader to the latest stable version." appears in an all-7.2.7 cluster; it is a symptom of the double grant's path (a cluster-wide transaction completed with a non-cluster-transaction result), but see the next lead: it doesn't go away with the fixes.

- **The "not able to verify" error survives both fixes.** With both patches it still appeared 123 times in the 5-hour [hunt-4](https://honey-whale.antithesis.com/report/O_j8zMIP5F3KsrZnhX-ZLCl2/7dUf3y0J6wT6IYMPTD6JsYJKf8ETTXCC8v3DokOAGjo.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiN2RVZjN5MEo2d1Q2SVlNUFRENkpzWUpLZjhFVFRYQ0M4djNEb2tPQUdqby5odG1sIiwicmVwb3J0X2lkIjoiT19qOHpNSVA1RjNLc3JabmhYLVpMQ2wyIn19LCJuYmYiOiIyMDI2LTExLTAxVDE2OjExOjUwLjYyNjI5NjY4MVoifXelqxI9v7-E4bOg8rvNKZz4PENOmaZGK9QO4LA8knvDFtiRJN9Sq5-6iV1mFYBy-w-Cd4dY9bYV8Dq38kW2Xgs) (449 times in the comparable unpatched [hunt-3](antithesis/scratchbook/runs/hunt-3.md)), while every Guarantee 2 and 3 check held: the client gets an error, not a false success, so no guarantee broke. Another path still hands a cluster-wide batch a result it can't parse (`GetClusterTransactionDatabaseCommandsResults`); not investigated. Worth mentioning to RavenDB alongside the findings.

## Evidence for each finding

| Finding | Run | Failing moment | Log | Local evidence |
|---|---|---|---|---|
| [Duplicate cluster-wide create](speedrun-report.md#duplicate-create-both-acknowledged) | [`a7e65424`]({{URL_a7e65424}}) | input_hash `1584869109958419266`, vtime `62.327415054664016` | [logs explorer][dup1-log] | [probes 02–04](antithesis/scratchbook/probes/acked-cluster-create-overwritten/) |
| same | [`7946ae76`]({{URL_7946ae76}}) | input_hash `8274996213448103747`, vtime `51.95555042847991` | [logs explorer][dup5-log] | [ledger and account dump](antithesis/scratchbook/probes/acked-cluster-create-overwritten/12-run5-client-51.95555042847991.txt) |
| [Compare-exchange double grant](speedrun-report.md#claim-acknowledged-for-two-clients) | [`c519f419`]({{URL_c519f419}}) | input_hash `-7943741949705953518`, vtime `78.1094046223443` | [logs explorer][claim-log] | [Raft log + ledger](antithesis/scratchbook/probes/claim-acknowledged-for-two-clients/01-client-78.1094046223443.txt), [request-history log](antithesis/scratchbook/probes/claim-acknowledged-for-two-clients/02-client-78.1094046223443.txt) |

## Method notes

- **False positives caught:** {{FP_COUNT}} ([false-positives.md](antithesis/scratchbook/false-positives.md)). The most instructive:
  - [Partial transaction read on a replica](antithesis/scratchbook/false-positives.md#plain-group-mixed-by-clock-step): first recorded as a finding; the adversarial reviewer showed the group was not cluster-wide and a clock jump let RavenDB's documented resolve-to-latest pick an older version. The checker was fixed (plain groups pinned to one node).
  - [Data-wipe explanation, withdrawn](antithesis/scratchbook/false-positives.md#wiped-restart-raft-amnesia): the duplicate create was first blamed on Antithesis restarting a server with an empty disk, from directory timestamps alone; a database-ID probe in a later run showed data survives restarts, and the symptom reproduced. Data was moved to named volumes anyway.
  - [Simulated disk full](antithesis/scratchbook/false-positives.md#disk-full-server-unresponsive): multi-hour runs filled the default 5 GB disk, making servers exit and stop answering. Fixed with about 7x less data written (payloads capped at 8 KiB), 2 recyclable journals and a 10 GB disk.
- **Iteration runs:** 7 practice runs of 30 minutes, plus a 5-minute setup run.
- **Fault types used:** `simulation` launcher. Setup and the first three practice runs: network faults only. All later runs: network faults plus node pause, CPU throttle and termination on the three servers, and clock jumps. One hunt ([hunt-6](antithesis/scratchbook/runs/hunt-6.md)) left out clock jumps and throttling. Hunts and fix checks on the turbo tier.
- **Fault types needed but unavailable:** none.
- **Harness gaps:**
  - The Antithesis log-download and event-search API (`runs logs`, `runs search` without `--follow`, `runs events`) hung for every run, all day, tenant-wide. Workaround: live failure streams (`runs search --follow`) and probes inside live runs and debugging sessions (`runs exec`), which gave all the evidence above. The server abort's message is the one thing this left unreadable.
  - The Sometimes marker "first recovery attempt failed and a later one succeeded" was never hit: the client's failover hides a single dead server at the start of the quiet period.
- **Recurring warnings:** "No unexpected crashes: dotnet" (the test client) in five runs (iterate-1 to iterate-5: 171, 294, 7, 6, 1): unhandled exceptions in the test client; fixed by error handling in the workload. "Peak memory usage" failed in hunt-1 (5 GB/10 GB machine).
- **Disclosures about blinding:** two workload-writing agents saw a property file's "Known closed issues" section (RavenDB-22294 for Guarantee 2, RavenDB-20762 for Guarantee 3) despite instructions; both report designing only from the catalog spec, and the workload has no bug-specific markers.
- **Runs cancelled early:** three debugging sessions, each closed once its probes were done.
- **The user supplied a RavenDB licence key** at the start (an unlicensed server can't form a cluster).

## Content hooks

- "RavenDB said yes to two clients for the same unique key, and its own Raft history shows why: one request, two leaders, one log slot reused."
- "The known bug from 2024 (two cluster-wide creates both succeed) is back on 7.2.7, by a new path: a restarted server briefly believes the cluster is running pre-5.2 versions."
- Diagram: the three-term timeline of index 110 (term 13 append, term 14 re-append, term 15 different commit) from the history-log probe.
- Angle: finding consistency bugs when the platform's log service is down: live failure streams plus probes inside the running simulation were enough to root-cause both.
- Angle: the false-positive discipline: one "finding" was withdrawn by the adversarial review, one harness theory (data wipe) was withdrawn by a probe.

## Still running at the deadline

{{STILL_RUNNING}}

## Open questions

- The cause of the [server abort during restart](#server-aborts-during-restart).
- Behaviour with a 7.x client (all tests used 6.0.105).

## Artifacts

| What | Where |
|---|---|
| Customer report | [speedrun-report.md](speedrun-report.md) |
| How the tests work | [speedrun-tests.md](speedrun-tests.md) |
| State / log | [speedrun-state.json](antithesis/scratchbook/speedrun-state.json), [speedrun-log.md](antithesis/scratchbook/speedrun-log.md) |
| Guarantees | [guarantees.md](antithesis/scratchbook/guarantees.md) |
| Harness | [config/](antithesis/config/), [config-prefix/](antithesis/config-prefix/), [config-fixverify-duplicate-create-both-acknowledged/](antithesis/config-fixverify-duplicate-create-both-acknowledged/), [config-fixverify-claim-acknowledged-for-two-clients/](antithesis/config-fixverify-claim-acknowledged-for-two-clients/), [config-fixverify-claim-only/](antithesis/config-fixverify-claim-only/), [test/](antithesis/test/), [sut/](antithesis/sut/) |
| Findings | [violations/](antithesis/scratchbook/violations/), [adversarial/](antithesis/scratchbook/adversarial/), [rca/](antithesis/scratchbook/rca/), [fixes/](antithesis/fixes/), [probes/](antithesis/scratchbook/probes/) |
| Runs | [runs/](antithesis/scratchbook/runs/); the full run table is in the [report's appendix](speedrun-report.md#runs) |
| Build provenance | the [report's appendix](speedrun-report.md#builds) |

[dup1-log]: {{LOG_DUP1}}
[dup5-log]: {{LOG_DUP5}}
[claim-log]: {{LOG_CLAIM}}
[abort-log]: {{LOG_ABORT}}
