# iterate-3 · d71157760999820edc19e729753ddd5b-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/7_ek8zroZsTzvuTlsVG4QnJS/-tKBIiJB5XPnAbxBaC2PtxHvtcaQfWBQJzvFDzCvvDU.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA1OjAzOjQ0LjQ0NzU0NTY5MVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiLXRLQklpSkI1WFBuQWJ4QmFDMlB0eEh2dGNhUWZXQlFKenZGRHpDdnZEVS5odG1sIiwicmVwb3J0X2lkIjoiN19lazh6cm9ac1R6dnVUbHNWRzRRbkpTIn19fRWGl87t0pqpLd_WMlQo9FBoX1BIIkAWgmI8GyFd4ijPB7QpZbc-yF5Ud_KzEGAh7PclX_ws0O41rZjVr4ptvQ8

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 920 | 4 |
| No unexpected crashes: dotnet | Failing | 0 | 7 |

## Reading

- Network faults only, workload 98a8e8be, all six guarantees. Guarantees 4–6 passed. "Successful compare-exchange write returned an index or value other than its own" failed 4 times: the first sighting of [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md), recognised after its details were seen in [fix-verify-1](fix-verify-1.md). Test-client crash 7 ([false positives](../false-positives.md#workload-dotnet-process-crash)).
