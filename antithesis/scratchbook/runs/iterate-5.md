# iterate-5 · 7946ae767e16707d48b0e25c268a1f35-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/PIQPLnNynL4JMOlYBj3v4hDi/oCahFublVXno7czBc_OJj5sU-dYHUW275CY67DBIhCM.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0Ijoib0NhaEZ1YmxWWG5vN2N6QmNfT0pqNXNVLWRZSFVXMjc1Q1k2N0RCSWhDTS5odG1sIiwicmVwb3J0X2lkIjoiUElRUExuTnluTDRKTU9sWUJqM3Y0aERpIn19LCJuYmYiOiIyMDI2LTExLTAxVDA2OjU5OjM1LjA4NDIyMDc1NVoifZ6r3HWv_mtcRvtCD43eIl1U5u63AoVq7YLcXL_SwMIWp8WT_oZ_Q1A_8Qt_Ek7SUgOofP_S4uAtWKtlTwk_jAc
Session: 15bbcfbcde8af2cbf382fba200f60549-64-9. Faults: network + node pause, throttle, termination on the 3 servers + clock jumps. Server data on named volumes. Workload 98a8e8be.

| Property | Guarantee | Status | Examples | Counterexamples |
|---|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | Guarantee 2 | Failing | 33 | 5 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Guarantee 2 | Failing | 642 | 84 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Guarantee 2 | Failing | 225 | 12 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Guarantee 2 | Failing | 133 | 5 |
| No unexpected crashes: dotnet |  | Failing | 0 | 1 |
| Sometimes: Sometimes: first recovery attempt failed and a later one succeeded |  | Failing | 0 | 119 |

All other properties passing (111 of 117), including every Guarantee 1, 3, 4, 5 and 6 correctness assertion.

## Failures by signature

| Signature | Classification |
|---|---|
| the four Guarantee 2 account checks | real: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) (adversarial verdict: stands) |
| test-client dotnet crash (1) | suspect (harness), recurring: [false positives](../false-positives.md#workload-dotnet-process-crash) |
| Sometimes "first recovery attempt failed and a later one succeeded" never hit | harness gap: the client's failover hides a single dead server at the start of the quiet period |

A server killed during the run (raven3, about 46 s into one timeline) kept its data: same database ID, pre-restart journal ([identity probe](../probes/acked-cluster-create-overwritten/11-run5-raven3-58.126140722306445.ndjson)).
