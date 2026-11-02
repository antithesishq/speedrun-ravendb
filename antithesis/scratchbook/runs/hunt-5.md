# hunt-5 · 9a47f548e9bc72e57ce87eeb88f2ef18-64-9 · current@b8441640 · completed · 240 m
Report: https://honey-whale.antithesis.com/report/VpGEGvxe1hR91yKrmgBA9a9j/0DNhOTBMeUvxknUSlrQv3ULbiwwaof6UxPV2oaPDVgA.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDE1OjM1OjMwLjY2Njc2OTUzNloiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiMEROaE9UQk1lVXZ4a25VU2xyUXYzVUxiaXd3YW9mNlV4UFYyb2FQRFZnQS5odG1sIiwicmVwb3J0X2lkIjoiVnBHRUd2eGUxaFI5MXlLcm1nQkE5YTlqIn19fX9OGEXrWZiLFgBGJwxGgOA3v6pNXZexCTksUykHZ9dCDRgegLzjggAJsUZ64h2XSDKQP-8OmsHWHHg0aoINGAY
Session: 16fee48a999fc9417295670a6d44447a-64-9. Full faults, turbo, `custom.memory=20`, `custom.timing.discrete=true` (experiment), workload 66f24079.

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 928 | 213 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 14719 | 5446 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 4120 | 1059 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 2495 | 126 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 950 | 87 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 613 | 2 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 14403 | 44 |
| Always: Missed Always: two acknowledged compare-exchange writes expected the same index | Failing | 2339 | 66 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command expected the same index | Failing | 20865 | 101 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command produced the same index | Failing | 20875 | 91 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 2338 | 67 |
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 120 |
| No unexpected container exits: container: ravendb-raven3, exit code: 134 | Failing | 0 | 1 |
| No unexpected crashes: Raven.Server | Failing | 0 | 1 |

## Reading

- Same picture as [hunt-3](hunt-3.md): only [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md), [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md) and its server error, and one [server abort during restart](../violations/server-aborts-during-restart.md) (raven3, vtime [149.76604452496395]). Guarantees 1, 4, 5 and 6 held.
- The discrete-timing experiment found nothing new.
