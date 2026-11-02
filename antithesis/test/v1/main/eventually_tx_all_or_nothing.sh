#!/usr/bin/env bash
# After faults stop, reads recorded transaction groups on every node by load, prefix scan and query and checks each is all-or-nothing (Guarantee 4).
# Thin wrapper: the logic, its "how it works" notes and its Checks list are in
# antithesis/test/workload/TxGroups.cs (subcommand `tx-groups-eventually`).
exec dotnet /opt/workload/Workload.dll tx-groups-eventually
