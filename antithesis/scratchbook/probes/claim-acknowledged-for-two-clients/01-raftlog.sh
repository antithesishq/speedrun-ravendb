echo "== $(hostname) $(date -u +%FT%T)"
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
echo "--- $h"
curl -s -m 10 "http://$h:8080/admin/cluster/log?start=100&take=20&detailed=true" > /tmp/l.json; wc -c < /tmp/l.json
tr '{' '\n' < /tmp/l.json | grep -o '"Index":[0-9]*\|"Term":[0-9]*\|"Type":"[^"]*"\|"UniqueRequestId":"[^"]*"\|"Key":"[^"]*"\|"Owner":"[^"]*"\|"RaftCommandIndex":[0-9]*' | paste -sd' ' | sed 's/"Index"/\n"Index"/g' | head -40
done
echo "--- cmpxchg claims/0 now"
curl -s -m 5 "http://ravendb-raven1:8080/databases/antithesis/cmpxchg?key=claims/0"
echo; echo "--- ledger lines"; grep -rh "c222754895fb8fd8-1-421199011b70659d\|3e4827737f31d4de-0-3b5a0385011093fb" /ledger/cmpxchg-unique-claims | head
