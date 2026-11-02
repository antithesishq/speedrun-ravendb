# fix-verify-3 · 69e6363042aceae82df435323c1deb9c-64-9 · fixverify-claim-only@b8441640 · completed · 120 m
Report: https://honey-whale.antithesis.com/report/9MInt3BLkS8v0eGA74DFggNp/ioL96FmYWhtjUdKIj5uU7ZAV6rTS_Emti-rt6Iq8xd4.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDE1OjUwOjExLjIwMDE1NjI2NVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiaW9MOTZGbVlXaHRqVWRLSWo1dVU3WkFWNnJUU19FbXRpLXJ0NklxOHhkNC5odG1sIiwicmVwb3J0X2lkIjoiOU1JbnQzQkxrUzh2MGVHQTc0REZnZ05wIn19fRZO2VvY775fjzIFvqRaNGPD2KLpECK8P_JWZTFZgAa7CXKOwO6X0gU_nyiIX0FExgakkKNVejOqpcz4bKhRWAY
Session: 4f49610551ad08093ed3c8bd021e370b-64-9. Build: 7.2.7 (`b8441640`) + only the [stale-index retry fix](../../fixes/claim-acknowledged-for-two-clients.patch). Full faults, turbo, `custom.memory=20`, workload 66f24079.

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 504 | 70 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 7669 | 1152 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 2387 | 248 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 1524 | 75 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 506 | 44 |
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 40 |

## Reading

- **Guarantee 3 held completely** with this fix alone: every compare-exchange assertion passed, and every Guarantee 3 Sometimes marker was hit (e.g. "compare-exchange write acknowledged after the client re-sent it to another node" 372, "compare-exchange operation re-sent after an unknown outcome reached a definite answer" 868).
- **Guarantee 2 still failed** ("account created by more than one acknowledged cluster-wide open" 75): the [duplicate-create](../violations/duplicate-create-both-acknowledged.md) path (atomic guards turned off on a just-restarted node) is independent of this fix. Together with [fix-verify-1](fix-verify-1.md) (that fix alone, Guarantee 2 still failing) and [fix-verify-2](fix-verify-2.md) (both fixes, everything held), each patch closes one path and both are needed.
- Unexpected server error (40 events; the 22 in the live stream are all RavenDB's "We are not able to verify that the cluster-wide transaction was succeeded…"): it persists with both fixes, so at least part of it comes from another path.
- No server aborts in this run.
