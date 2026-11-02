#!/usr/bin/env bash
# Writes write-once documents with an explicit re-send loop across nodes and reads its acknowledged writes back (Guarantee 1).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/AckedWrites.cs (subcommand `acked-writes-retry`).
exec dotnet /opt/workload/Workload.dll acked-writes-retry
