#!/usr/bin/env bash
# Overwrites shared documents on randomly chosen nodes with an explicit re-send loop, creating replication conflicts (Guarantee 5).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/Converge.cs (subcommand `converge-pinned`).
exec dotnet /opt/workload/Workload.dll converge-pinned
