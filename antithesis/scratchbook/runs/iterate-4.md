# iterate-4 · a7e6542447dc43500feddf7ea7b27693-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/xheY6C7KF6mBw_jH73Jq-jQQ/AXp3OiR6Rq-YZSHeTaGkTi38g5HAlaK3aSuyanB5xCo.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA1OjU4OjQwLjgyMDk3NTQyM1oiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiQVhwM09pUjZScS1ZWlNIZVRhR2tUaTM4ZzVIQWxhSzNhU3V5YW5CNXhDby5odG1sIiwicmVwb3J0X2lkIjoieGhlWTZDN0tGNm1Cd19qSDczSnEtalFRIn19fcpL2TDBE0bN8aAVXwEhePbn9xjHnHo_MzvYZwELe9ofD-2saTNZd9NXtIJxMWXSdSywdohshr_3i5qtivwEDQE
Session: 8c308360d1f5bda3fbcc83bcfed3ead0-64-9. Faults: network + node pause, throttle, termination on the 3 servers + clock jumps.

| Property | Guarantee | Status | Examples | Counterexamples |
|---|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | | Failing | 28 | 5 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | | Failing | 472 | 144 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | | Failing | 157 | 10 |
| Always: Missed Always: load of a transaction's documents returned only part of it or mixed transactions | | Failing | 725 | 1 |
| Always: Missed Always: query returned documents of one group from different transactions | | Failing | 646 | 1 |
| No unexpected crashes: dotnet | | Failing | 0 | 6 |
| Sometimes: Sometimes: a converged document carries changes made through more than one node | | Passing | 76 | 46 |
| Sometimes: Sometimes: acknowledged write not yet visible on the node that served the read | | Passing | 312 | 465 |
| Sometimes: Sometimes: acknowledged write that needed a failover or re-send read back after recovery | | Passing | 12 | 31 |
| Sometimes: Sometimes: balance snapshot read after money had moved between accounts | | Passing | 413 | 275 |
| Sometimes: Sometimes: claim of a compare-exchange key that read as absent lost to another client's claim | | Passing | 382 | 530 |
| Sometimes: Sometimes: cluster-wide group rewrite rejected because the copy it was based on was behind | | Passing | 96 | 0 |
| Sometimes: Sometimes: cluster-wide operation re-sent after an unknown outcome reached a definite result | | Passing | 22 | 261 |
| Sometimes: Sometimes: cluster-wide transaction acknowledged after the client re-sent it to another node | | Passing | 39 | 185 |
| Sometimes: Sometimes: cluster-wide transfer rejected with a concurrency error | | Passing | 328 | 407 |
| Sometimes: Sometimes: compare-exchange key claimed again after it had been held | | Passing | 410 | 531 |
| Sometimes: Sometimes: compare-exchange key claimed by more than one acknowledged claim during the run | | Passing | 19 | 103 |
| Sometimes: Sometimes: compare-exchange operation re-sent after an unknown outcome reached a definite answer | | Passing | 117 | 213 |
| Sometimes: Sometimes: compare-exchange value written with an unknown outcome found at end of run | | Passing | 14 | 24 |
| Sometimes: Sometimes: compare-exchange write acknowledged after the client re-sent it to another node | | Passing | 63 | 320 |
| Sometimes: Sometimes: compare-exchange write with a stale index rejected | | Passing | 501 | 537 |
| Sometimes: Sometimes: compare-exchange write with an unknown outcome found applied on re-read | | Passing | 8 | 163 |
| Sometimes: Sometimes: create of an account that read as missing was rejected because another client created it first | | Passing | 41 | 422 |
| Sometimes: Sometimes: first recovery attempt failed and a later one succeeded | | Failing | 0 | 129 |
| Sometimes: Sometimes: group of 16 or more documents read whole after faults stopped | | Passing | 41 | 50 |
| Sometimes: Sometimes: group rewritten by several transactions read whole after faults stopped | | Passing | 32 | 46 |
| Sometimes: Sometimes: multi-document transaction acknowledged after the client re-sent it to another node | | Passing | 194 | 355 |
| Sometimes: Sometimes: multi-document transaction re-sent after an unknown outcome was acknowledged | | Passing | 190 | 468 |
| Sometimes: Sometimes: read on another node saw a multi-document transaction acknowledged elsewhere whole | | Passing | 453 | 800 |
| Sometimes: Sometimes: read on the acknowledging node returned a concurrent writer's newer value | | Passing | 23 | 303 |
| Sometimes: Sometimes: read saw an older transaction than the latest acknowledged one | | Passing | 731 | 759 |
| Sometimes: Sometimes: replicas still differed when the convergence check started | | Passing | 29 | 93 |
| Sometimes: Sometimes: transfer with an unknown outcome was found applied after recovery | | Passing | 8 | 9 |
| Sometimes: Sometimes: transfer with an unknown outcome was found not applied after recovery | | Passing | 9 | 8 |
| Sometimes: Sometimes: write acknowledged after the client failed over from a failed node | | Passing | 17 | 219 |
| Sometimes: Sometimes: write re-sent after an unknown outcome was acknowledged | | Passing | 145 | 586 |
| Sometimes: Sometimes: write to a shared document acknowledged after a client failover | | Passing | 44 | 348 |
| Sometimes: Sometimes: write with unknown outcome found applied after recovery | | Passing | 4 | 8 |

All other properties passing (110 of 117).

## Failures by signature (from the live stream, 162 events)

| Signature | Events | Classification |
|---|---|---|
| account balances do not sum to the opening balances (Guarantee 2) | 144 | real: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md); the data-wipe reading was withdrawn ([false positives](../false-positives.md#wiped-restart-raft-amnesia)) |
| account created by an acknowledged cluster-wide open names a different creator (Guarantee 2) | 10 | real: same |
| account balance does not match the transfer records (Guarantee 2) | 5 | real: same |
| load / query of a group saw a partial transaction (Guarantee 4) | 2 | false positive (harness-caused): [replica-shows-partial-transaction](../violations/replica-shows-partial-transaction.md), see [false positives](../false-positives.md#plain-group-mixed-by-clock-step) |
| test-client dotnet crash | 6 | suspect (harness), recurring |
