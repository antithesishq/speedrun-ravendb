#!/usr/bin/env bash
# After faults stop, retries a document write+read and a cluster-wide write+read until they succeed and every server answers, within 120 s (Guarantee 6).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/Recovers.cs (subcommand `recovers-after-faults-eventually`).
exec dotnet /opt/workload/Workload.dll recovers-after-faults-eventually
