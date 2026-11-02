#!/usr/bin/env bash
# After faults stop, checks every compare-exchange key's acknowledged history and final state against every recorded write (Guarantee 3).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/CmpXchg.cs (subcommand `cmpxchg-eventually`).
exec dotnet /opt/workload/Workload.dll cmpxchg-eventually
