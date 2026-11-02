# fix-verify-2 · cee804329fea350775509067de04a8f6-64-9 · fixverify-claim-acknowledged-for-two-clients@b8441640 · completed · 90 m
Report: https://honey-whale.antithesis.com/report/VLHM4lQsrSgSjvyAzVLUALjq/YnyKT_AmtQlzBSMAZmshGofnzRWpHfWc0TenqNyzanM.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiWW55S1RfQW10UWx6QlNNQVptc2hHb2ZuelJXcEhmV2MwVGVucU55emFuTS5odG1sIiwicmVwb3J0X2lkIjoiVkxITTRsUXNyU2dTanZ5QXpWTFVBTGpxIn19LCJuYmYiOiIyMDI2LTExLTAxVDA5OjU4OjEzLjAxMzUzMjY2MloifTWI2NVBIL2mCZ8fbwkemX_4SRMkkI0OxScgHkUfmXKs-2R7CNWSfp6L5PBQlHHIgrb4HE_bv2XOyO5BzG-njwc
Session: d960df950766384eabb90087f4d248b5-64-9. Build: 7.2.7 (`b8441640`) + [duplicate-create fix](../../fixes/duplicate-create-both-acknowledged.patch) + [stale-index retry fix](../../fixes/claim-acknowledged-for-two-clients.patch). Full faults, turbo, `custom.memory=20` (10 GB disk), `Storage.MaxNumberOfRecyclableJournals=2`, workload 66f24079.

## Result

- **Guarantees 2 and 3: every correctness assertion passed** (0 counterexamples), and **every Guarantee 2 and 3 Sometimes marker was hit**:

| Sometimes marker | Hit / not hit |
|---|---|
| balance snapshot read after money had moved between accounts | 5835 / 3264 |
| claim of a compare-exchange key that read as absent lost to another client's claim | 5347 / 7379 |
| cluster-wide group rewrite rejected because the copy it was based on was behind | 2680 / 255 |
| cluster-wide operation re-sent after an unknown outcome reached a definite result | 661 / 2439 |
| cluster-wide transaction acknowledged after the client re-sent it to another node | 324 / 3747 |
| cluster-wide transfer rejected with a concurrency error | 4813 / 5316 |
| compare-exchange key claimed again after it had been held | 5607 / 7287 |
| compare-exchange key claimed by more than one acknowledged claim during the run | 209 / 1033 |
| compare-exchange operation re-sent after an unknown outcome reached a definite answer | 1330 / 3008 |
| compare-exchange value written with an unknown outcome found at end of run | 239 / 312 |
| compare-exchange write acknowledged after the client re-sent it to another node | 549 / 4602 |
| compare-exchange write with a stale index rejected | 6985 / 7744 |
| compare-exchange write with an unknown outcome found applied on re-read | 73 / 1769 |
| create of an account that read as missing was rejected because another client created it first | 638 / 5508 |
| transfer with an unknown outcome was found applied after recovery | 87 / 94 |
| transfer with an unknown outcome was found not applied after recovery | 94 / 87 |

- All other guarantee assertions passed too.
- **Failing:**
  - No unexpected container exits: container: ravendb-raven1, exit code: 134 (1)
  - No unexpected crashes: Raven.Server (1)
  - Sometimes: Sometimes: first recovery attempt failed and a later one succeeded (1001)
- The raven1 abort (exit 134) at vtime 48.6 is under investigation ([server abort](../false-positives.md#server-abort-134)); "first recovery attempt failed and a later one succeeded" is the known harness gap (failover hides a single dead server).
