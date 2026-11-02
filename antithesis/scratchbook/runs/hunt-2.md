# hunt-2 · 8e638f564e7c6c5c1c93e1714051d8d9-64-9 · current@b8441640 · completed · 300 m
Report: https://honey-whale.antithesis.com/report/j5EWYszo1bXEf2aPJQuDpMU_/_boZl_kxpjpYDuMoLCXEkbmSFuk8t1H_sQSeMaiSw-s.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiX2JvWmxfa3hwanBZRHVNb0xDWEVrYm1TRnVrOHQxSF9zUVNlTWFpU3ctcy5odG1sIiwicmVwb3J0X2lkIjoiajVFV1lzem8xYlhFZjJhUEpRdURwTVVfIn19LCJuYmYiOiIyMDI2LTExLTAxVDEyOjIyOjI0LjQ2NDk0Mzc2NVoifZJwb_KyjLmjTLjLEKVmSDoZtdLR_poHT--cLB0UOLoL8M8rfN9pF0NyxlXv0eIbibJr3iircZUDpwZmCeTdkQU
Session: 4d6c05372ba04b5e8ede7b6e14f63d6b-64-9. Full faults, turbo, 5 GB disk, workload d439a9c2.

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_failover.sh | Failing | 16456 | 621 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_retry.sh | Failing | 7719 | 82 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_failover.sh | Failing | 9775 | 36 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_retry.sh | Failing | 14677 | 1284 |
| Always: Commands finish with zero exit code: main/parallel_driver_cmpxchg_claims_failover.sh | Failing | 14601 | 20 |
| Always: Commands finish with zero exit code: main/parallel_driver_cmpxchg_claims_retry.sh | Failing | 21074 | 4 |
| Always: Commands finish with zero exit code: main/parallel_driver_converge_writes_failover.sh | Failing | 10384 | 37 |
| Always: Commands finish with zero exit code: main/parallel_driver_converge_writes_pinned.sh | Failing | 7667 | 38 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_failover.sh | Failing | 9529 | 28 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_retry.sh | Failing | 20597 | 56 |
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 964 | 211 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 15300 | 6844 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 4085 | 711 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 2608 | 190 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 965 | 118 |
| Always: Missed Always: acknowledged write missing on a node after the convergence window | Failing | 2496 | 88 |
| Always: Missed Always: cluster recovered within the window after faults stopped | Failing | 2732 | 123 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 787 | 6 |
| Always: Missed Always: every server answered within the window after faults stopped | Failing | 2721 | 134 |
| Always: Missed Always: rejected compare-exchange write was told the index it expected is current | Failing | 22966 | 61 |
| Always: Missed Always: replicas did not converge within the window after faults stopped | Failing | 2407 | 84 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 21263 | 130 |
| Always: Missed Always: two acknowledged compare-exchange writes expected the same index | Failing | 2459 | 105 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command expected the same index | Failing | 35585 | 89 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command produced the same index | Failing | 35590 | 83 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 2453 | 112 |
| No unexpected container exits: container: ravendb-raven1, exit code: 134 | Failing | 0 | 1 |
| No unexpected container exits: container: ravendb-raven1, exit code: 255 | Failing | 0 | 36 |
| No unexpected container exits: container: ravendb-raven1, exit code: 29 | Failing | 0 | 6 |
| No unexpected container exits: container: ravendb-raven2, exit code: 1 | Failing | 0 | 1 |
| No unexpected container exits: container: ravendb-raven2, exit code: 255 | Failing | 0 | 33 |
| No unexpected container exits: container: ravendb-raven2, exit code: 29 | Failing | 0 | 36 |
| No unexpected container exits: container: ravendb-raven3, exit code: 255 | Failing | 0 | 18 |
| No unexpected container exits: container: ravendb-raven3, exit code: 29 | Failing | 0 | 4 |
| No unexpected crashes: Raven.Server | Failing | 0 | 1 |

## Reading

- Guarantee 2 and 3 checks: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) and [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- Raven.Server abort (exit 134 ×1, vtime ~929): [server-aborts-during-restart](../violations/server-aborts-during-restart.md) (unconfirmed).
- Exits 29/255, recovery-window, convergence and "acknowledged write missing on a node" failures, first late in the run (vtime ~548–1060): [disk full](../false-positives.md#disk-full-server-unresponsive) on the old workload and 5 GB disk, plus the [old client session-dispose bug](../false-positives.md#old-workload-late-failures).
- Command error exits: the old workload's escaping exceptions.
