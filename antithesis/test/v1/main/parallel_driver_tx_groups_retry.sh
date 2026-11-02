#!/usr/bin/env bash
# Writes multi-document transactions to groups it owns on per-node stores, re-sending the same transaction after an unknown outcome, and reads each back on a random node (Guarantee 4).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/TxGroups.cs (subcommand `tx-groups-retry`).
exec dotnet /opt/workload/Workload.dll tx-groups-retry
