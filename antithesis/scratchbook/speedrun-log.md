# speedrun log: RavenDB

2026-11-01T03:33:43Z P0 pending→running setup; invocation dir /home/exedev, workspace /home/exedev/ravendb
2026-11-01T03:34:46Z P0 running→done preflight all ok; deadline from invocation 2026-11-01 22:00 America/New_York (03:00Z Nov 2), cutoff 21:00 ET; ceiling 40 run-hours
2026-11-01T03:35:08Z P0 note inputs.md written; Glean: 2022 POC (closed lost), Rachis NRE RavenDB-19632 found then; free licence 3-node limit noted
2026-11-01T03:35:16Z P1 pending→running delegated to antithesis-customer-research
2026-11-01T03:37:51Z P1 running→done system-brief.md; licence concern: unlicensed server documented as 1 node
2026-11-01T03:39:14Z P2 pending→done 6 guarantees sourced from docs.ravendb.net; Guarantee 5 needs ≥2 nodes (licence)
2026-11-01T03:39:21Z P2 USER-ASK licence key for 3-node cluster (non-blocking; continuing with design for both; single-node fallback)
2026-11-01T03:39:27Z P3 pending→running sub-agent: SUT = RavenDB itself (rank 0), control candidates
2026-11-01T03:43:30Z P3 USER-DECISION user supplied a RavenDB licence (Name: Antithesis); saved to antithesis/config/license.json (mode 600, never quoted in reports). Topology: 3-node cluster
2026-11-01T03:47:17Z P3 running→done RavenDB 7.2.7 (b8441640); leading control RavenDB-22294 on Guarantee 2 (prefix 6.0.105); alt RavenDB-22230 Guarantee 3; .NET instrumentation supported
2026-11-01T03:47:26Z P6b pending→running background sub-agent: confirm RavenDB-22294 prefix 6.0.105 builds; licence + client compatibility
2026-11-01T03:48:27Z P5 pending→running delegated to antithesis-setup (invocation 1), in parallel with P4 and P6b
2026-11-01T03:58:31Z P5 run setup-1 launched 83c74c67b34a58face6e09fa029c9fa5-64-9 (5 m, current, network only)
2026-11-01T03:58:43Z P6b running→done RavenDB-22294 prefix 6.0.105 builds (sdk 8.0.303); workload client to be pinned to RavenDB.Client 6.0.105
2026-11-01T04:00:01Z P4 running→done research layer written; tuning Replication.RetryMaxTimeoutInSec=30 added
2026-11-01T04:00:54Z P6 pending→running property acked-writes-survive (guarantee-1) invocation 1
2026-11-01T04:17:48Z P5 run setup-1 completed: all properties passing, setup_complete reached, .NET instrumentation active
2026-11-01T04:25:32Z P5 running→done setup-1 green
2026-11-01T04:25:32Z P6 property acked-writes-survive implemented (validate 1 cycle); lead: RavenDB.Client 6.0.105 SaveChanges can hang past RequestTimeout against a paused node (workload guards at 60 s)
2026-11-01T04:25:32Z P8 pending→running iterate-1 launched 53c427a24b37484b66c7cfe3f6349ffa-64-9 (30 m, network only, workload 40901b3a)
2026-11-01T04:25:40Z P6 property cluster-tx-no-lost-update (guarantee-2, control) invocation 1
2026-11-01T04:34:39Z P6 property cluster-tx-no-lost-update implemented (validate 2 cycles, workload cef191b2). DISCLOSURE: the workload agent accidentally saw the evidence file's Known closed issues section via a grep; it reports the design follows only the catalog spec (open/transfer/reconcile). To note in briefing method notes.
2026-11-01T04:34:47Z P6 property cmpxchg-unique-claims (guarantee-3) invocation 1
2026-11-01T04:42:53Z P6 property cmpxchg-unique-claims implemented. P8 iterate-2 launched 05fe1e66cfddc7b471cd2d35cc9d8788-64-9 (30 m, network only, workload 1a271c0d)
2026-11-01T04:42:53Z P6 property tx-all-or-nothing-visible (guarantee-4) invocation 1
2026-11-01T04:50:30Z P6 property tx-all-or-nothing-visible implemented (workload 8d76a0dc). Note: backward clock jump could legitimately mix group stamps (resolve-to-latest by last-modified); watch under clock_skip
2026-11-01T04:50:38Z P6 property replicas-converge (guarantee-5) invocation 1
2026-11-01T04:58:09Z P6 property replicas-converge implemented (workload a1c71b86)
2026-11-01T04:58:09Z P6 property recovers-after-faults (guarantee-6) invocation 1
2026-11-01T05:01:38Z P6 running→done all 6 properties implemented (workload 98a8e8be)
2026-11-01T05:04:37Z P7 running→done pre-fix config builds+validates; same-workload 5/5 PASS
2026-11-01T05:06:19Z P8 iterate-1 completed: all Guarantee 1 assertions pass, all Sometimes hit; failing default 'No unexpected crashes: dotnet' (171) → triage
2026-11-01T05:23:11Z P8 iterate-2 completed: Guarantees 1-3 all Always pass, all 20 Sometimes hit; only failing: No unexpected crashes: dotnet (294)
2026-11-01T05:23:48Z P8 iterate-3 launched d71157760999820edc19e729753ddd5b-64-9 (30 m, network only, workload 98a8e8be, all 6 guarantees)
2026-11-01T06:04:12Z P8 iterate-3 completed: Guarantees 4-6 pass; failing: 'successful compare-exchange write returned an index or value other than its own' (4), dotnet crash (7)
2026-11-01T06:18:49Z P8 iterate-4 launched a7e6542447dc43500feddf7ea7b27693-64-9 (30 m, FULL fault set, workload 98a8e8be) while cmpxchg own-value failure and client crash are under review
2026-11-01T06:19:17Z P8 recurring warning told user: client dotnet crash (3 runs); Antithesis logs/search API hanging for all runs
2026-11-01T06:21:23Z P8 platform: snouty runs logs / runs search / runs events hang tenant-wide (also on dragonfly run 331d9b41); runs show/properties fine. Told user. Workaround: probe live runs with runs exec
2026-11-01T07:01:06Z P8 iterate-4 completed (full faults): failing Guarantee 2 (creator mismatch 10, sum 144, balance/records 5), Guarantee 4 (partial load 1, mixed query 1), dotnet crash 6, Sometimes 'first recovery attempt failed' unhit. Live stream captured details. Leading harness explanation: Antithesis node termination may boot a server fresh from its image (data wipe = Raft amnesia). Debug session 84fc5d52 opened at 1584869109958419266@62.33
2026-11-01T07:18:08Z P8 iterate-4 FP review: Guarantee 4 partial read = real (probed; no restarts; raven1 late apply of cluster tx 2 won resolve-to-latest conflict on raven3) → violation replica-shows-partial-transaction → adversarial; Guarantee 2 creator mismatch = suspect, confounded by raven2 wiped restart (data dir recreated) → fix: named volumes for data
2026-11-01T07:19:37Z P8 harness fix: named data volume per server (compose); iterate-5 launched 7946ae767e16707d48b0e25c268a1f35-64-9 (full faults, 30 m)
2026-11-01T07:22:45Z P8 adversarial verdict harness-caused for replica-shows-partial-transaction: plain group written via different nodes + clock step back → documented resolve-to-latest. Reclassified false-positive; workload fix: pin plain groups to one node
2026-11-01T07:27:49Z P8 fix-1 done (TxGroups pinning + crash handlers, workload d439a9c2); iterate-6 launched 5bc42aa5e24864accbd8c8ecde3dc821-64-9 (full faults)
2026-11-01T07:34:47Z P8 iterate-5 live: Guarantee 2 sum 8501≠8000; probe: ledger shows 2 acked creates of accounts/7 (1 send each); no data loss (raven3 restart kept DatabaseId). New violation duplicate-create-both-acknowledged → adversarial. Run-4 'data wipe' reading withdrawn (same timestamp pattern, no identity check)
2026-11-01T07:42:01Z P8 adversarial verdict STANDS for duplicate-create-both-acknowledged (reviewer hypothesis: restarted node reports cluster minimal version 0 → DisableAtomicDocumentWrites for cluster tx). control.moot=true. → P10 RCA
2026-11-01T07:43:01Z P10 pending→running blinded RCA for duplicate-create-both-acknowledged (blind dir in scratchpad; inputs: raw probes, live streams, harness, property w/o closed issues)
2026-11-01T07:53:11Z P10 blinded RCA done for duplicate-create-both-acknowledged: restarted node's cluster minimal version 0 → DisableAtomicDocumentWrites for cluster tx; blind_hash 52489df8fe12686b
2026-11-01T07:56:33Z P10 fix-verify duplicate-create-both-acknowledged launched c519f4192e9e15680f7f1ff6301b1c09-64-9 (60 m, turbo, full faults)
2026-11-01T08:00:41Z P8 iterate-5 completed: only Guarantee 2 (the finding) + dotnet crash 1 + recovery Sometimes unhit; no Guarantee 4 failure
2026-11-01T08:01:25Z P9 hunt-1 launched 247f5cfd729ddd558eafc937a04d5c39-64-9 (240 m, turbo, full faults)
2026-11-01T08:01:32Z P9 hunt-2 launched 8e638f564e7c6c5c1c93e1714051d8d9-64-9 (300 m, turbo, full faults)
2026-11-01T08:10:38Z P8 iterate-6 completed: G4 FP gone, dotnet crash gone; new: cluster_tx_retry nonzero exit 13 (escaping exception, text unreadable: logs API down) → fix-2: record exceptions on /ledger + handle. P8 done (green full, harness-wise)
2026-11-01T08:23:44Z P8 fix-2 done (workload 68de1c9d); iterate-7 launched 8efc22e8fb504a94d034b76790f15ea5-64-9 (30 m full faults)
2026-11-01T08:31:46Z P9 new violation claim-acknowledged-for-two-clients (fix-check run c519f419 + iterate-3): two clients both acked claims/0 at index 110; raft log has one entry at 110 (other client). Fix-check also failing Guarantee 2 checks → fix partial. → adversarial
2026-11-01T08:36:59Z P9 adversarial STANDS for claim-acknowledged-for-two-clients (reviewer hypothesis: raft-request-id history row survives truncation, resend attached to another command at same index)
2026-11-01T08:38:22Z P10 blinded RCA started for claim-acknowledged-for-two-clients; probe 02 (history-logs) shows request 5be50742 appended at 110 in term 13 (raven1) and again at 110 in term 14 (raven2), 110 committed in term 15 with another command
2026-11-01T08:39:15Z P9 iterate-7 live: unexpected-error assertion fired twice: (a) client session dispose with abandoned call = FP (workload), (b) server 'not able to verify cluster-wide transaction succeeded' = SUT error, evidence for RCA
2026-11-01T08:42:56Z P9 Guarantee 6 failures = simulated disk full (4.9G 100% on hunt-2 raven2) → FP; workload fix-3: shrink data + session-dispose FP
2026-11-01T08:46:05Z P10 blinded RCA done for claim-acknowledged-for-two-clients (high confidence): leader waits on stale history index without checking the entry is still this request; blind_hash fa703125a9ef53a7
2026-11-01T08:56:05Z P9 G5 'acked write missing on a node' only in fix-check run (raven1, one record) → suspect (disk-full + patched build confounds)
2026-11-01T09:04:26Z P9 iterate-7 completed; digest written
2026-11-01T09:13:25Z P10 fix-verify (both fixes) launched cee804329fea350775509067de04a8f6-64-9 (90 m, turbo, full faults, memory 20, workload 66f24079); tuning: Storage.MaxNumberOfRecyclableJournals=2
2026-11-01T09:17:07Z P10 fix-verify-1 (dup fix only) completed: NOT verified (G2 still fails); server container exits 134/29/255 (likely disk full, old workload)
2026-11-01T09:19:07Z P9 hunt-3 launched 562c5bc5784f6e172827794393971b4c-64-9 (300 m, turbo, full faults, memory 20, workload 66f24079)
2026-11-01T10:27:05Z P9 remainder streams: hunts 1-2 late G6/G5 failures = old-workload session-dispose FP + disk; cmpxchg final-state = double-grant effect; hunt-3 remainder empty
2026-11-01T11:19:24Z P10 fix-verify-2 (both fixes) completed: VERIFIED for Guarantees 2 and 3 (0 failures, all Sometimes hit). Remaining: raven1 exit 134 + Raven.Server crash at vtime 48.6 → debug session 19c278de55bb6a7e094916c26eedc488-64-9
2026-11-01T11:34:59Z P10 abort-134 probe: crash during restart after kill; 7 replay branches no abort → rare, timing-dependent; output not retrievable (logs API). suspect
2026-11-01T11:57:24Z P9 hunt-4 launched de3a573b3effebec6583d3f4bfc7811e-64-9 on fixverify-claim-acknowledged-for-two-clients build (both fixes), 300 m
2026-11-01T12:03:06Z P11 speedrun-tests.md written (16 commands, 74+2 assertions); builder in antithesis/scratchbook/tools/
2026-11-01T12:20:52Z P9 hunt-1 completed: also exit 134 aborts on unpatched → unconfirmed finding server-aborts-during-restart; disk-full exits 29/255; Peak memory usage failing
2026-11-01T12:21:20Z P9 hunt-5 launched 9a47f548e9bc72e57ce87eeb88f2ef18-64-9 (current, 240 m, timing.discrete=true, memory 20)
2026-11-01T13:29:31Z P9 hunt-2 completed (digest); hunt-6 launched 81c696678969d77ecb38b5895f3b188c-64-9 (no clock jumps/throttle, 300 m)
2026-11-01T13:52:52Z P9 hunt-6 (no clock jumps, no throttle) live: both findings reproduce (Guarantee 2 duplicate-create checks and Guarantee 3 double-grant checks); hunt-4 (both fixes) still 0 failures
2026-11-01T14:35:22Z P9 hunt-3 completed: clean except the two findings, 449 server 'not able to verify' errors, 1 abort; Guarantees 1,4,5,6 held with final setup
2026-11-01T14:38:31Z P10 fix-verify claim-only launched 69e6363042aceae82df435323c1deb9c-64-9 (120 m). Plain hunts on current stopped (hunts 2 and 3 added nothing new)
2026-11-01T15:01:16Z P10 fix-verify claim-only live: Guarantee 2 duplicate-create checks still fail with only the stale-index fix → version-0 path is independent; both fixes needed
2026-11-01T15:33:15Z P9 hunt-4 (both fixes): first failure = 1x server 'not able to verify cluster-wide transaction' error at vtime 92.4; no Guarantee 2/3 violation; recorded as lead
2026-11-01T16:59:25Z P10 fix-verify-3 (claim fix only) completed: Guarantee 3 held (all Sometimes hit); Guarantee 2 still fails (75 dup creates) → both fixes needed
2026-11-01T17:02:38Z P9 hunt-5 completed: nothing new (discrete timing); 1 more abort
2026-11-01T17:17:56Z P9 hunt-4 (both fixes, 300 m) completed: no guarantee broken, all G2/G3 Sometimes hit, no aborts; only 123 'not able to verify' server errors
- 2026-11-01T18:45:42Z hunt-6 completed: both findings without clock faults; P9/P10 done, plain hunts stopped (two in a row added nothing)
- 2026-11-01T19:00:48Z P11 done: document review (2 passes) fixed; exit checks pass. Speedrun complete.
