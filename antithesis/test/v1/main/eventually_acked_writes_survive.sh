#!/usr/bin/env bash
# After faults stop, checks every acknowledged write recorded in the ledger survived with exact content (Guarantee 1).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/AckedWrites.cs (subcommand `acked-writes-eventually`).
exec dotnet /opt/workload/Workload.dll acked-writes-eventually
