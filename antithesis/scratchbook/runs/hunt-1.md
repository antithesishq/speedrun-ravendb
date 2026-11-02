# hunt-1 · 247f5cfd729ddd558eafc937a04d5c39-64-9 · current@b8441640 · completed · 240 m
Report: https://honey-whale.antithesis.com/report/KwlC7GG_uaNhtA08MrpB5Fvo/s9QARTR977keTdN5zXSSo6N2_uyr049YDmI-f8Y8ekY.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiczlRQVJUUjk3N2tlVGRONXpYU1NvNk4yX3V5cjA0OVlEbUktZjhZOGVrWS5odG1sIiwicmVwb3J0X2lkIjoiS3dsQzdHR191YU5odEEwOE1ycEI1RnZvIn19LCJuYmYiOiIyMDI2LTExLTAxVDExOjE5OjA1LjUwNTIzNjc1NFoifUeFSrt0LzgPbgQ2VcxO7h3KLubNmyjmDRvcR0-dJvDTv9bvVdcrpVGK4bmt508RdGVhzg2fuiN_GdBrtgdCUQQ
Session: 9743cb1e500ff51e6fb6fa5026d84a8c-64-9. Full faults, turbo, 5 GB disk, workload d439a9c2.

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Peak memory usage | Failing | 229132 | 138 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_failover.sh | Failing | 8467 | 50 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_retry.sh | Failing | 10907 | 65 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_failover.sh | Failing | 7014 | 16 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_retry.sh | Failing | 6078 | 166 |
| Always: Commands finish with zero exit code: main/parallel_driver_cmpxchg_claims_failover.sh | Failing | 7875 | 14 |
| Always: Commands finish with zero exit code: main/parallel_driver_cmpxchg_claims_retry.sh | Failing | 10215 | 35 |
| Always: Commands finish with zero exit code: main/parallel_driver_converge_writes_failover.sh | Failing | 6518 | 2 |
| Always: Commands finish with zero exit code: main/parallel_driver_converge_writes_pinned.sh | Failing | 5381 | 24 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_failover.sh | Failing | 19141 | 14 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_retry.sh | Failing | 8240 | 2 |
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 725 | 117 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 13485 | 2512 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 3784 | 286 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 2332 | 125 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 744 | 77 |
| Always: Missed Always: cluster recovered within the window after faults stopped | Failing | 2345 | 71 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 615 | 9 |
| Always: Missed Always: compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce | Failing | 295 | 67 |
| Always: Missed Always: every server answered within the window after faults stopped | Failing | 2323 | 93 |
| Always: Missed Always: rejected compare-exchange write was told the index it expected is current | Failing | 13488 | 21 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 12653 | 75 |
| Always: Missed Always: transfer record missing after its acknowledged cluster-wide transaction | Failing | 623 | 1 |
| Always: Missed Always: two acknowledged compare-exchange writes expected the same index | Failing | 2322 | 5 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command expected the same index | Failing | 18017 | 73 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command produced the same index | Failing | 17983 | 106 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 2313 | 14 |
| No unexpected container exits: container: ravendb-raven1, exit code: 1 | Failing | 0 | 1 |
| No unexpected container exits: container: ravendb-raven1, exit code: 134 | Failing | 0 | 2 |
| No unexpected container exits: container: ravendb-raven1, exit code: 255 | Failing | 0 | 12 |
| No unexpected container exits: container: ravendb-raven1, exit code: 29 | Failing | 0 | 18 |
| No unexpected container exits: container: ravendb-raven2, exit code: 134 | Failing | 0 | 2 |
| No unexpected container exits: container: ravendb-raven2, exit code: 255 | Failing | 0 | 18 |
| No unexpected container exits: container: ravendb-raven2, exit code: 29 | Failing | 0 | 9 |
| No unexpected container exits: container: ravendb-raven3, exit code: 255 | Failing | 0 | 29 |
| No unexpected container exits: container: ravendb-raven3, exit code: 29 | Failing | 0 | 37 |
| No unexpected crashes: Raven.Server | Failing | 0 | 4 |

## Reading

- Guarantee 2 account checks: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) and the never-committed path of [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- Guarantee 3 compare-exchange checks: [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- Raven.Server aborts (exit 134 ×4, crashes ×4, first at vtime 355): [server-aborts-during-restart](../violations/server-aborts-during-restart.md) (unconfirmed).
- Exits 29/255, recovery-window and convergence failures late in the run, Peak memory usage: [disk full](../false-positives.md#disk-full-server-unresponsive) on the old workload and 5 GB disk, and the [old client session-dispose bug](../false-positives.md#old-workload-late-failures).
- Command error exits: the old workload's escaping exceptions (fixed in later versions).
