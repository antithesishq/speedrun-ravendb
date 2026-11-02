echo "== $(hostname) $(date -u +%FT%T) uptime_s=$(cut -d' ' -f1 /proc/uptime)"
for p in /proc/[0-9]*; do c=$(tr '\0' ' ' < $p/cmdline 2>/dev/null | cut -c1-80); [ -n "$c" ] && echo "pid ${p#/proc/} state=$(awk '{print $3}' $p/stat) start=$(awk '{print $22}' $p/stat) threads=$(ls $p/task | wc -l) $c"; done
echo "-- listening"; cat /proc/net/tcp | awk 'NR>1 && $4=="0A" {print $2}' | head
echo "-- local alive"; curl -s -m 5 -o /dev/null -w '%{http_code} %{time_total}\n' http://localhost:8080/setup/alive
curl -s -m 5 http://localhost:8080/admin/cluster/log | grep -o '"Role":"[^"]*"\|"Term":[0-9]*\|"CommitIndex":[0-9]*' | head -3 | paste -sd' '
echo "-- data"; ls -la --time-style=full-iso /var/lib/ravendb/data/System 2>&1 | head -5
df -h /var/lib/ravendb/data 2>&1 | tail -1
