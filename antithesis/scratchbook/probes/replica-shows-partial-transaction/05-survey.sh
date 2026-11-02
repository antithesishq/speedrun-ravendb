echo "== $(hostname) $(date -u +%FT%T) uptime_s=$(cut -d' ' -f1 /proc/uptime)"
for p in /proc/[0-9]*; do c=$(tr '\0' ' ' < $p/cmdline 2>/dev/null | cut -c1-60); case "$c" in *Raven.Server*) echo "raven pid ${p#/proc/} start_ticks=$(awk '{print $22}' $p/stat)";; esac; done
ls -la --time-style=full-iso /var/lib/ravendb/data/System 2>&1 | head -5
curl -s -m 5 http://localhost:8080/admin/cluster/log | grep -o '"Role":"[^"]*"\|"Term":[0-9]*\|"CommitIndex":[0-9]*\|"Since":"[^"]*"\|"LastAppendedTime":"[^"]*"' | head -5 | paste -sd' '
curl -s -m 5 http://localhost:8080/cluster/topology | grep -o '"Leader":"[^"]*"\|"CurrentTerm":[0-9]*\|"NodeTag":"[^"]*"' | paste -sd' '
