# fix-verify-1 · c519f4192e9e15680f7f1ff6301b1c09-64-9 · fixverify-duplicate-create-both-acknowledged@b8441640 · completed · 60 m
Report: https://honey-whale.antithesis.com/report/FVNVhLsixqEMkg_39qe8GzzA/fAW1t9GeMBo_8FT6c1vSl_8cbZeJ1mizbGHqjvGNexw.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA4OjA3OjI5LjUwNTgxNDE5NFoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiZkFXMXQ5R2VNQm9fOEZUNmMxdlNsXzhjYlplSjFtaXpiR0hxanZHTmV4dy5odG1sIiwicmVwb3J0X2lkIjoiRlZOVmhMc2l4cUVNa2dfMzlxZThHenpBIn19fTGSpkaHHiBYPWzjcQndemeVS2MaRGixYTGYv9AM29azyVQIVIPZg0W10bMqJta14uMncduG_fBvKRrDRWgBwg4
Session: f7f6f770ede21cb65f425f82b1620f7e-64-9. Build: 7.2.7 + [duplicate-create fix](../../fixes/duplicate-create-both-acknowledged.patch). Full faults, turbo, data volumes, workload d439a9c2 (before the smaller-data and error-handling fixes).

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_failover.sh | Failing | 3255 | 18 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_retry.sh | Failing | 1508 | 3 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_failover.sh | Failing | 2376 | 4 |
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_retry.sh | Failing | 2489 | 198 |
| Always: Commands finish with zero exit code: main/parallel_driver_cmpxchg_claims_failover.sh | Failing | 2185 | 6 |
| Always: Commands finish with zero exit code: main/parallel_driver_converge_writes_pinned.sh | Failing | 1906 | 1 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_failover.sh | Failing | 3838 | 14 |
| Always: Commands finish with zero exit code: main/parallel_driver_tx_groups_retry.sh | Failing | 3115 | 26 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 1188 | 8 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 847 | 33 |
| Always: Missed Always: acknowledged write missing on a node after the convergence window | Failing | 774 | 25 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 151 | 2 |
| Always: Missed Always: every server answered within the window after faults stopped | Failing | 744 | 27 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 3972 | 18 |
| Always: Missed Always: transfer record missing after its acknowledged cluster-wide transaction | Failing | 212 | 37 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 761 | 2 |
| No unexpected container exits: container: ravendb-raven1, exit code: 134 | Failing | 0 | 1 |
| No unexpected container exits: container: ravendb-raven1, exit code: 29 | Failing | 0 | 13 |
| No unexpected container exits: container: ravendb-raven2, exit code: 255 | Failing | 0 | 1 |
| No unexpected container exits: container: ravendb-raven3, exit code: 255 | Failing | 0 | 12 |
| No unexpected crashes: Raven.Server | Failing | 0 | 1 |

## Reading

- **Fix not verified.** Guarantee 2 still fails with the patch ("account created by more than one acknowledged cluster-wide open" 33, "transfer record missing after its acknowledged cluster-wide transaction" 37). The [double-grant root cause](../rca/claim-acknowledged-for-two-clients.md) probably gives a second path to the same symptom (a retried command acknowledged with another command's result), which this build doesn't fix. Retested with both fixes in fix-verify-2.
- **Guarantee 3** ([claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md)) found here first with details.
- **Server containers exited by themselves** (raven1 exit 134 ×1 and 29 ×13, raven2 255 ×1, raven3 255 ×12; one Raven.Server crash). Antithesis restarts only containers it kills, so these servers stayed down, which accounts for the recovery-window failures (27). Likely trigger: the 5 GB simulated disk filling ([disk full](../false-positives.md#disk-full-server-unresponsive)); classified suspect until the smaller-data runs.
- Command error exits: the old workload's escaping exceptions, fixed in later workload versions.
