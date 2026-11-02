# iterate-1 · 53c427a24b37484b66c7cfe3f6349ffa-64-9 · current@b8441640 · completed · 30 m
session_id: 6fcafbbe1dfdf934217bb5ef934c7aeb-64-9
Report: https://honey-whale.antithesis.com/report/0P4hxe3bBk0-Kwptg77Q8KIC/WdxjNvVatKCC6JakgME8eRf7uJmfuXGswJCB2o8Eq70.html?auth=v2.public.eyJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiV2R4ak52VmF0S0NDNkpha2dNRThlUmY3dUptZnVYR3N3SkNCMm84RXE3MC5odG1sIiwicmVwb3J0X2lkIjoiMFA0aHhlM2JCazAtS3dwdGc3N1E4S0lDIn19LCJuYmYiOiIyMDI2LTExLTAxVDA0OjA1OjM0LjIyOTUyMjk0OVoifRoGQpC7nnEoy9J-cCnm_5Eor5jpPmYT3g55zfollXOG11jfdbGXFpklXLq3KZcCwjz7WMQhWjB3r7GnnHzkHw8

Summary: 41 properties, 40 passing, 1 failing ("No unexpected crashes: dotnet", 171 counterexamples). Every Guarantee 1 property passes. Every Guarantee 1 Sometimes assertion was reached in both directions. All three Guarantee 1 commands always exited 0. Instrumentation and symbols: passing.

| Property | Guarantee | Status | Examples | Counterexamples |
|---|---|---|---|---|
| All commands were run to completion at least once | antithesis default | Passing | 1 | 0 |
| All commands were started at least once | antithesis default | Passing | 1 | 0 |
| AlwaysOrUnreachable assertions | antithesis default | Passing | 0 | 0 |
| Containers joined the Antithesis network | antithesis default | Passing | 4 | 0 |
| Customer output volume | antithesis default | Passing | 1 | 0 |
| Every instrumented module has symbols | antithesis default | Passing | 1 | 0 |
| Invalid paths found during Antithesis instrumention | antithesis default | Passing | 1 | 0 |
| Never: Invalid commands found | antithesis default | Passing | 0 | 0 |
| No Antithesis build errors | antithesis default | Passing | 1 | 0 |
| No Antithesis build warnings | antithesis default | Passing | 1 | 0 |
| No Antithesis errors | antithesis default | Passing | 0 | 0 |
| No Antithesis session errors | antithesis default | Passing | 0 | 0 |
| No unexpected container exits | antithesis default | Passing | 0 | 0 |
| Paths found for Antithesis instrumentation | antithesis default | Passing | 1 | 0 |
| Peak memory usage | antithesis default | Passing | 18213 | 0 |
| Recent software version provided | antithesis default | Passing | 1 | 0 |
| Software images match expected platform | antithesis default | Passing | 3 | 0 |
| Software was instrumented | antithesis default | Passing | 1 | 0 |
| Test ran with full parallelism | antithesis default | Passing | 1 | 0 |
| The Antithesis Fault Injector was started | antithesis default | Passing | 1 | 0 |
| Thread pausing was enabled | antithesis default | Passing | 3 | 0 |
| Unique commands found | antithesis default | Passing | 1 | 0 |
| Unreachability assertions | antithesis default | Passing | 0 | 0 |
| Virtual time per wall time | antithesis default | Passing | 1 | 0 |
| Always: Commands finish with zero exit code: main/eventually_acked_writes_survive.sh | guarantee-1 (command) | Passing | 903 | 0 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_failover.sh | guarantee-1 (command) | Passing | 1604 | 0 |
| Always: Commands finish with zero exit code: main/parallel_driver_acked_writes_retry.sh | guarantee-1 (command) | Passing | 3457 | 0 |
| Always: Missed Always: Setup: cluster has 3 members and the test database is on all 3 | setup/bootstrap | Passing | 1 | 0 |
| Always: Missed Always: acknowledged write has different content after recovery | guarantee-1 | Passing | 700 | 0 |
| Always: Missed Always: acknowledged write missing after recovery | guarantee-1 | Passing | 700 | 0 |
| Always: Missed Always: acknowledged write missing on every node | guarantee-1 | Passing | 4951 | 0 |
| Always: Missed Always: acknowledged write read back with different content | guarantee-1 | Passing | 4949 | 0 |
| Always: Missed Always: write with unknown outcome has different content after recovery | guarantee-1 | Passing | 63 | 0 |
| Always: SDK Minimum Version: Language name: C#, sdk version: 3.0.1+b3378afd34 | antithesis default | Passing | 6978 | 0 |
| No unexpected crashes: dotnet | antithesis default | Failing | 0 | 171 |
| Sometimes: Reachable: Setup: workload reached the ready state | setup/bootstrap | Passing | 1 | 0 |
| Sometimes: Sometimes: acknowledged write not yet visible on the node that served the read | guarantee-1 | Passing | 2288 | 2992 |
| Sometimes: Sometimes: acknowledged write that needed a failover or re-send read back after recovery | guarantee-1 | Passing | 184 | 700 |
| Sometimes: Sometimes: write acknowledged after the client failed over from a failed node | guarantee-1 | Passing | 143 | 1763 |
| Sometimes: Sometimes: write re-sent after an unknown outcome was acknowledged | guarantee-1 | Passing | 866 | 3587 |
| Sometimes: Sometimes: write with unknown outcome found applied after recovery | guarantee-1 | Passing | 63 | 76 |

Notes on the table: "Always: Missed Always: X" is the Antithesis label for an Always assertion. For these, the examples are evaluations where the condition held, and none failed. For Sometimes assertions, the counterexamples are evaluations where the condition was false. That is normal: each one also has examples where it was true, so each passes. The setup/bootstrap properties pass ("Setup: cluster has 3 members..." 1/0, "Setup: workload reached the ready state" 1/0). No Guarantee 2-6 properties appear, which is expected because this run had only the Guarantee 1 commands.

## Failing: No unexpected crashes: dotnet
- moment: input_hash=7013247753798711200 vtime=324.17397025809623 (this is the only moment the properties API returns; the property has 171 counterexamples, 0 examples, and no details field)
- log link: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiMzI0LjE3Mzk3MDI1ODA5NjIzIn1dLCJvIjoib3IifSx7ImgiOlt7ImMiOiJtb21lbnQuaW5wdXRfaGFzaCIsImYiOiJnZW5lcmFsLmN1c3RvbSIsIm8iOiJtYXRjaGVzIiwidiI6IjcwMTMyNDc3NTM3OTg3MTEyMDAifV0sIm8iOiJvciJ9XSwibyI6ImFuZCJ9LCJ0Ijp7ImciOmZhbHNlLCJtIjoiIn0sInkiOiJub25lIn19LCJzIjoiNmZjYWZiYmUxZGZkZjkzNDIxN2JiNWVmOTM0YzdhZWItNjQtOSJ9
- log: NOT RETRIEVED. Every log/event endpoint for this run hung and returned 0 bytes:
  - `snouty --json runs logs <run> 7013247753798711200 324.17397025809623`: timeout 600 s, and again with timeout 1800 s. Output: antithesis/scratchbook/logs/iterate-1_crash_7013247753798711200.ndjson (empty).
  - The same call with `--begin-vtime 300`: timeout 600 s. Output: antithesis/scratchbook/logs/iterate-1_crash_7013247753798711200_slice300.ndjson (empty).
  - `snouty runs search` (regex for Unhandled exception/SIGSEGV/SIGABRT/Fatal error/signal, and also a plain `contains({output_text: "Unhandled exception"})`): timeouts of 600 s and 300 s, 0 events.
  - `snouty runs events <run> "No unexpected crashes: dotnet"`: timeout 120 s, 0 events.
  - `snouty runs show` and `snouty runs properties` did respond, so the outage is limited to the log/event endpoints.
- which process/container (worked out from the harness, not seen in a log): **ravendb-client (the workload)**.
  - The property is keyed on the process name `dotnet`.
  - The servers (ravendb-raven1/2/3) run the self-contained apphost /opt/ravendb/server/Raven.Server. It is built with `--self-contained true` on runtime-deps (antithesis/sut/Dockerfile:23,53), so their process name is `Raven.Server`. They have no `dotnet` host.
  - Only the ravendb-client image (antithesis/test/Dockerfile, based on dotnet/runtime:10.0) runs `dotnet`. Every test command runs `exec dotnet /opt/workload/Workload.dll <subcommand>`.
  - In this run, the subcommand is one of: acked-writes-failover, acked-writes-retry, acked-writes-eventually, or setup.
- which test command: UNKNOWN without the log. All three "Commands finish with zero exit code" properties pass: eventually 903/0, failover 1604/0, retry 3457/0.
  - So the crashing dotnet processes never caused a command to be recorded with a nonzero exit.
  - Interpretation, not seen in a log: the crashes are probably dotnet processes that ended abnormally where the test composer does not count an exit code. One case is a parallel driver killed at a timeline or branch end. Another is a runtime abort (SIGABRT, an unhandled exception) during shutdown. The 171 counterexamples against 0 examples fit a recurring, systematic event rather than a rare SUT bug.
- timeline: not available, because no log events could be retrieved. The only known data point is: vtime 324.17397025809623, timeline 7013247753798711200, crash of a process named `dotnet`, inferred to be in container ravendb-client.
- details: none. The property has no details field, and no exception text, signal, or stack trace could be retrieved. Retry `snouty --json runs logs 53c427a24b37484b66c7cfe3f6349ffa-64-9 7013247753798711200 324.17397025809623` when the logs API responds, or open the log link above in a browser.
