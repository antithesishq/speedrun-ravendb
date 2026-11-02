# hunt-4 · de3a573b3effebec6583d3f4bfc7811e-64-9 · fixverify-claim-acknowledged-for-two-clients@b8441640 · completed · 300 m
Report: https://honey-whale.antithesis.com/report/O_j8zMIP5F3KsrZnhX-ZLCl2/7dUf3y0J6wT6IYMPTD6JsYJKf8ETTXCC8v3DokOAGjo.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiN2RVZjN5MEo2d1Q2SVlNUFRENkpzWUpLZjhFVFRYQ0M4djNEb2tPQUdqby5odG1sIiwicmVwb3J0X2lkIjoiT19qOHpNSVA1RjNLc3JabmhYLVpMQ2wyIn19LCJuYmYiOiIyMDI2LTExLTAxVDE2OjExOjUwLjYyNjI5NjY4MVoifXelqxI9v7-E4bOg8rvNKZz4PENOmaZGK9QO4LA8knvDFtiRJN9Sq5-6iV1mFYBy-w-Cd4dY9bYV8Dq38kW2Xgs
Session: 29932e3921d38f90317623f9a9b0a533-64-9. Build: 7.2.7 (`b8441640`) + [duplicate-create fix](../../fixes/duplicate-create-both-acknowledged.patch) + [stale-index retry fix](../../fixes/claim-acknowledged-for-two-clients.patch). Full faults, turbo, `custom.memory=20`, workload 66f24079.

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 123 |

All other properties passed (116 of 117): every assertion of Guarantees 1–6, every test command's exit code, no server crashes or container exits; every Guarantee 2 and 3 Sometimes marker was hit.

## Reading

- **With both fixes, five hours under the full fault set broke no guarantee.**
- The only failing check, "unexpected server error during a cluster-wide transaction" (123), is RavenDB's "We are not able to verify that the cluster-wide transaction was succeeded…": the client gets an error, not a false success.
