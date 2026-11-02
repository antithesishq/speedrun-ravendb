# iterate-6 · 5bc42aa5e24864accbd8c8ecde3dc821-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/K1PlNbzUv6xDDFhoHRFL_kaP/34qtYdQzdKY_6cCar17kn55w6Em2SxPWuMhIQAbcN9c.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA3OjA3OjUwLjcxODYxMDI0NloiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiMzRxdFlkUXpkS1lfNmNDYXIxN2tuNTV3NkVtMlN4UFd1TWhJUUFiY045Yy5odG1sIiwicmVwb3J0X2lkIjoiSzFQbE5ielV2NnhEREZob0hSRkxfa2FQIn19febpTSW6ywn7CNGgyEXQdpGIR12nBBvgPw7b-XNML-LFmaSoDIfGjaSUzgxjxIIRWdcLC2ePA1a8KE996V_suA4

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Commands finish with zero exit code: main/parallel_driver_cluster_tx_retry.sh | Failing | 274 | 13 |
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 27 | 6 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 570 | 208 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 180 | 9 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 110 | 7 |
| Sometimes: Sometimes: compare-exchange write with an unknown outcome found applied on re-read | Failing | 0 | 121 |
| Sometimes: Sometimes: first recovery attempt failed and a later one succeeded | Failing | 0 | 97 |

## Reading

- Full faults, data volumes, workload d439a9c2 (plain groups pinned to one node, crash handlers). The Guarantee 4 [false positive](../false-positives.md#plain-group-mixed-by-clock-step) and the test-client crash are gone. The Guarantee 2 checks still fail ([duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md)). New: `parallel_driver_cluster_tx_retry.sh` exited non-zero 13 times from an escaping exception, whose text was unreadable (log API down). The next workload records exceptions on the ledger ([iterate-7](iterate-7.md)).
