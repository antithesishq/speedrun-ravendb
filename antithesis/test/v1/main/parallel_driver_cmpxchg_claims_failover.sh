#!/usr/bin/env bash
# Claims, updates and releases shared compare-exchange keys through the client's built-in failover (Guarantee 3).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/CmpXchg.cs (subcommand `cmpxchg-failover`).
exec dotnet /opt/workload/Workload.dll cmpxchg-failover
