echo "== $(hostname) $(date -u +%FT%T) uptime_s=$(cut -d' ' -f1 /proc/uptime)"
echo "-- db journals (oldest first)"; ls -la --time-style=full-iso -tr /var/lib/ravendb/data/Databases/antithesis/Journals 2>&1 | head -6
echo "-- system journals"; ls -la --time-style=full-iso -tr /var/lib/ravendb/data/System/Journals 2>&1 | head -6
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
 echo "-- $h db id: $(curl -s -m 5 http://$h:8080/databases/antithesis/stats | grep -o '"DatabaseId":"[^"]*"\|"DatabaseChangeVector":"[^"]*"\|"CountOfDocuments":[0-9]*' | paste -sd' ')"
done
echo "-- an early doc's change vector (durable/ prefix, first 2)"
curl -s -m 5 "http://ravendb-raven1:8080/databases/antithesis/docs?startsWith=durable/&pageSize=2" | grep -o '"@change-vector":"[^"]*"' | head -2
