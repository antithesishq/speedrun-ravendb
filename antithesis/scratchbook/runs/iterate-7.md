# iterate-7 · 8efc22e8fb504a94d034b76790f15ea5-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/LXEsB8ArdVjJGwcLBWCHK9f-/ykIRmqo9cJFPycO_BePn8ne7ECouYZrPsKHKLYSgORc.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA4OjAzOjQxLjU2ODE4MjM0MloiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoieWtJUm1xbzljSkZQeWNPX0JlUG44bmU3RUNvdVlaclBzS0hLTFlTZ09SYy5odG1sIiwicmVwb3J0X2lkIjoiTFhFc0I4QXJkVmpKR3djTEJXQ0hLOWYtIn19faT8ryE-fHhiB0diysmQExwLZOHOL3HkRzEcTsdAblPdNT4TR-kd07eK1GZdoaY9Aoq8XnkkECOXF8VKdvzdjgk
Session: a71992e277646149037ae04cd96d5e8b-64-9. Full faults, data volumes, workload 68de1c9d (exceptions recorded on the ledger, node-fault errors handled as unknown outcomes).

| Property | Status | Examples | Counterexamples | Classification |
|---|---|---|---|---|
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_retry.sh | Failing | 378 | 1 | |
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 43 | 9 | |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 553 | 260 | |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 200 | 32 | |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 122 | 5 | |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 43 | 2 | |
| Always: Missed Always: every server answered within the window after faults stopped | Failing | 111 | 5 | |
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 11 | |
| Sometimes: Sometimes: first recovery attempt failed and a later one succeeded | Failing | 0 | 116 | |

- Guarantee 2 account checks: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) (and the acknowledged-but-never-committed path of [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md)).
- Unexpected server error (11): 8 client-side session disposes ([false positive](../false-positives.md#session-disposed-with-abandoned-call)), 3 RavenDB "We are not able to verify that the cluster-wide transaction was succeeded" (evidence for [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md)).
- Recovery window (5): suspected [disk full](../false-positives.md#disk-full-server-unresponsive); re-check with the smaller-data workload.
- acked_writes_retry exit 1 (1): workload exception; recorded on the ledger from the next workload version.
- The cluster_tx_retry error exits of iterate-6 are gone.
