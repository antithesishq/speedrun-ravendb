echo "== $(hostname) $(date -u +%FT%T)"
OUT=${ANTITHESIS_OUTPUT_DIR:-/var/log/ravendb}
echo "-- pid1: $(cat /proc/1/cmdline | tr '\0' ' ' | cut -c1-120)"
for p in /proc/[0-9]*; do c=$(tr '\0' ' ' < $p/cmdline 2>/dev/null | cut -c1-60); case "$c" in *Raven.Server*) echo "-- raven pid ${p#/proc/} start_ticks=$(awk '{print $22}' $p/stat) uptime_s=$(cut -d' ' -f1 /proc/uptime)";; esac; done
echo "-- data dir"; ls -la --time-style=full-iso /var/lib/ravendb/data 2>&1 | head -12
ls -la --time-style=full-iso /var/lib/ravendb/data/Databases 2>&1 | head -6
echo "-- log files"; ls -la $OUT/ravendb/$(hostname)/ 2>&1 | head
L=$OUT/ravendb/$(hostname)/server.jsonl
echo "-- startups in log: $(grep -c -i 'Server started\|Starting Raven\|Raven.Server.*start' $L 2>/dev/null)"
grep -i 'Server started\|Starting Raven\|Setup.Mode\|Passive\|bootstrap' $L 2>/dev/null | cut -c1-300 | head -8
echo "-- topology"; curl -s -m 5 http://localhost:8080/cluster/topology | head -c 700; echo
