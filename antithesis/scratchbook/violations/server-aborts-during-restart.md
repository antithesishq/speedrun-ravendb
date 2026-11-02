# Unconfirmed: a RavenDB server sometimes aborts while restarting after it was killed

- **Name:** `server-aborts-during-restart`. **Status:** unconfirmed finding: the crash is real (Antithesis's own process-crash detection), but its cause and whether the environment contributes are not established.
- **Guarantee touched:** possibly [Guarantee 6](../guarantees.md#guarantee-6), but no Guarantee 6 check failed in the final-setup runs that had an abort ([fix-verify-2](../runs/fix-verify-2.md), [hunt-3](../runs/hunt-3.md), [hunt-5](../runs/hunt-5.md)).
- **Seen:**

| Run | Build | Disk | Events | First at vtime |
|---|---|---|---|---|
| [fix-verify-2](../runs/fix-verify-2.md) `cee80432` | 7.2.7 + both fixes | 10 GB, smaller-data workload | raven1 exit 134 ×1, "No unexpected crashes: Raven.Server" ×1 | 48.6 |
| [fix-verify-1](../runs/fix-verify-1.md) `c519f419` | 7.2.7 + duplicate-create fix | 5 GB | raven1 exit 134 ×1, "No unexpected crashes: Raven.Server" ×1 | 205.6 |
| [hunt-1](../runs/hunt-1.md) `247f5cfd` | 7.2.7 unpatched | 5 GB | raven1 134 ×2, raven2 134 ×2, "No unexpected crashes: Raven.Server" ×4 | 355.0 |
| [hunt-2](../runs/hunt-2.md) `8e638f56` | 7.2.7 unpatched | 5 GB | raven1 134 ×1, "No unexpected crashes: Raven.Server" ×1 | ~929 |
| [hunt-3](../runs/hunt-3.md) `562c5bc5` | 7.2.7 unpatched | 10 GB, smaller-data workload | raven2 134 ×1, "No unexpected crashes: Raven.Server" ×1 | ~367 |
| [hunt-5](../runs/hunt-5.md) `9a47f548` | 7.2.7 unpatched | 10 GB, smaller-data workload | raven3 134 ×1, "No unexpected crashes: Raven.Server" ×1 | 149.8 |

- **What the probes showed** (debugging session on fix-verify-2, [outputs](../probes/server-abort-134/)): the server's container had been terminated by Antithesis (not running at vtime 47.0–47.5) and the abort came during its restart. Seven replays from vtime 47.0 all restarted cleanly, so the abort is rare and timing-dependent. Exit code 134 is SIGABRT, which a .NET process raises on an unhandled exception or fail-fast.
- **The doubt:** the abort's message went to the server's console output, which Antithesis captures but which couldn't be downloaded today (the log service was down), so the failing code path is unknown. In the 5 GB-disk runs a full disk may contribute; the 48.6 s case had ample disk.
- **What would settle it:** the console output at one of the crash moments (e.g. `snouty runs logs cee804329fea350775509067de04a8f6-64-9 -- -2346449524264979323 48.57320362376049` once the log service works).
- **Exit codes 29 and 255** (dozens, in 5 GB-disk runs) are a different signature, most likely the disk filling ([false positives](../false-positives.md#server-container-exits)).
