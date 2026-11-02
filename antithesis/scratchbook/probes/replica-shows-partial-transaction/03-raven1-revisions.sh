echo "== $(hostname) $(date -u +%FT%T)"
G=27d2d199f53e5850-0-546472c64ac59530
echo "--- raven1 docs"
curl -s -m 20 "http://ravendb-raven1:8080/databases/antithesis/docs?startsWith=txgroups/$G/items/&pageSize=100" | tr '{' '\n' | grep -o '"Item":[0-9]*\|"Seq":[0-9]*\|"@change-vector":"[^"]*"' | paste -sd' ' | sed 's/"Item"/\n"Item"/g' | sed '/^$/d' | sort -t: -k2 -n
for n in 18 19 32 33; do for h in ravendb-raven1 ravendb-raven3; do
echo "--- revisions item $n on $h"
curl -s -m 20 "http://$h:8080/databases/antithesis/revisions?id=txgroups/$G/items/$n&start=0&pageSize=10" | tr '{' '\n' | grep -o '"Seq":[0-9]*\|"Stamp":"[^"]*"\|"@change-vector":"[^"]*"\|"@flags":"[^"]*"\|"@last-modified":"[^"]*"' | paste -sd' ' | sed 's/"Seq"/\n"Seq"/g'
done; done
echo "--- revisions config"; curl -s -m 10 "http://localhost:8080/databases/antithesis/revisions/config" | head -c 400; echo
