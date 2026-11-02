#!/usr/bin/env bash
# Overwrites shared documents through the client's built-in failover so replicas have concurrent changes to merge (Guarantee 5).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/Converge.cs (subcommand `converge-failover`).
exec dotnet /opt/workload/Workload.dll converge-failover
