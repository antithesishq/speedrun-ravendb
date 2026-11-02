echo "== $(hostname) $(date -u +%FT%T) uptime_s=$(cut -d' ' -f1 /proc/uptime)"
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do echo "-- $h: $(curl -s -m 5 -o /dev/null -w '%{http_code} %{time_total}' http://$h:8080/setup/alive; echo) $(getent hosts $h)"; done
ls /ledger/errors 2>/dev/null | head
