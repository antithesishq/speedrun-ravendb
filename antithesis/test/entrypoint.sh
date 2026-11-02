#!/usr/bin/env bash
# Workload container: form the cluster and create the test database (emits setup_complete via the
# Antithesis SDK), then stay idle. Antithesis runs the test commands in /opt/antithesis/test/v1/.
set -euo pipefail
dotnet /opt/workload/Workload.dll setup
exec sleep infinity
