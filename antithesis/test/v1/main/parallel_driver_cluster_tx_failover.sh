#!/usr/bin/env bash
# Opens accounts and transfers money with cluster-wide transactions through the client's built-in failover, checking every balance snapshot (Guarantee 2).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/ClusterTx.cs (subcommand `cluster-tx-failover`).
exec dotnet /opt/workload/Workload.dll cluster-tx-failover
