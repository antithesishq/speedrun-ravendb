#!/usr/bin/env bash
# After faults stop, reconciles every account and transfer record with every recorded cluster-wide attempt (Guarantee 2).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/ClusterTx.cs (subcommand `cluster-tx-eventually`).
exec dotnet /opt/workload/Workload.dll cluster-tx-eventually
