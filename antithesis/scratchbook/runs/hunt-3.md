# hunt-3 · 562c5bc5784f6e172827794393971b4c-64-9 · current@b8441640 · completed · 300 m
Report: https://honey-whale.antithesis.com/report/lO5WndPtzidoSZKBKUgsavu8/it8T0sjoK3eV_vzVgI0kWQGVdzx_eHDmzJftuFBTzsU.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDEzOjM0OjI2LjcxNzI4OTAzNVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiaXQ4VDBzam9LM2VWX3Z6VmdJMGtXUUdWZHp4X2VIRG16SmZ0dUZCVHpzVS5odG1sIiwicmVwb3J0X2lkIjoibE81V25kUHR6aWRvU1pLQktVZ3NhdnU4In19fQbWB6_dHd842TPdy0fhyV09ZUowYBu2QzHorEWDwQt2lGd2u0NwyetQlQxHiyrLV-IL_g04NoKRQFTrIMpfYQ4
Session: c1e95021de9742d561c5efb8f16a5c1f-64-9. Full faults, turbo, `custom.memory=20` (10 GB disk), `Storage.MaxNumberOfRecyclableJournals=2`, workload 66f24079 (smaller data, error handling).

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 1165 | 272 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 19831 | 10406 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 5944 | 1205 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 3619 | 263 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 1256 | 164 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 858 | 1 |
| Always: Missed Always: compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce | Failing | 505 | 113 |
| Always: Missed Always: rejected compare-exchange write was told the index it expected is current | Failing | 24183 | 129 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 23594 | 143 |
| Always: Missed Always: two acknowledged compare-exchange writes expected the same index | Failing | 3432 | 47 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command produced the same index | Failing | 35682 | 108 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 3418 | 72 |
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 449 |
| No unexpected container exits: container: ravendb-raven2, exit code: 134 | Failing | 0 | 1 |
| No unexpected crashes: Raven.Server | Failing | 0 | 1 |

All other properties passed (102 of 117): every Guarantee 1, 4, 5 and 6 assertion, every test command's exit code, no disk-related server exits.

## Reading

- Guarantee 2 account checks: [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) and the never-committed path of [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- Guarantee 3 compare-exchange checks: [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- "Unexpected server error during a cluster-wide transaction" (449): all RavenDB's own "We are not able to verify that the cluster-wide transaction was succeeded…" ([live stream](../logs/live-hunt-3.ndjson)), the client-visible symptom of [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md).
- Raven.Server abort (raven2 exit 134, vtime ~367): [server-aborts-during-restart](../violations/server-aborts-during-restart.md) (unconfirmed).
