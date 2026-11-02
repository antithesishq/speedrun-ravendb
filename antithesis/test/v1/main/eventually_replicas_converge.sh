#!/usr/bin/env bash
# After faults stop, waits for every node to hold identical documents and checks every acknowledged write is on every node (Guarantee 5).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/Converge.cs (subcommand `replicas-converge-eventually`).
exec dotnet /opt/workload/Workload.dll replicas-converge-eventually
