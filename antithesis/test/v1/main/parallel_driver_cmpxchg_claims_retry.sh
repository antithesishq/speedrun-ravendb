#!/usr/bin/env bash
# Claims, updates and releases shared compare-exchange keys on per-node stores with an explicit re-read and re-send loop (Guarantee 3).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/CmpXchg.cs (subcommand `cmpxchg-retry`).
exec dotnet /opt/workload/Workload.dll cmpxchg-retry
