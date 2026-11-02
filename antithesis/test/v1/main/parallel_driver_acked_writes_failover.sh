#!/usr/bin/env bash
# Writes write-once documents through the client's built-in failover and reads its acknowledged writes back (Guarantee 1).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/AckedWrites.cs (subcommand `acked-writes-failover`).
exec dotnet /opt/workload/Workload.dll acked-writes-failover
