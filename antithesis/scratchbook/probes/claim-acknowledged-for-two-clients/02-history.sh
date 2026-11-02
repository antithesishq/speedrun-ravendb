echo "== $(hostname) $(date -u +%FT%T)"
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
 echo "--- $h history-logs"
 curl -s -m 15 "http://$h:8080/admin/debug/cluster/history-logs" > /tmp/h.json; wc -c < /tmp/h.json
 tr '{' '\n' < /tmp/h.json | grep -E '"Index":(10[4-9]|11[0-2])[,}]' | cut -c1-400 | head -30
done
