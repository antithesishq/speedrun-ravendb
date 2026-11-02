echo "== $(hostname) $(date -u +%FT%T)"
G=27d2d199f53e5850-0-546472c64ac59530
for h in ravendb-raven3 ravendb-raven2; do
  echo "--- $h"
  curl -s -m 20 "http://$h:8080/databases/antithesis/docs?startsWith=txgroups/$G/items/&pageSize=100" | tr '{' '\n' | grep -o '"Item":[0-9]*\|"Seq":[0-9]*\|"Stamp":"[^"]*"\|"@change-vector":"[^"]*"\|"@last-modified":"[^"]*"' | paste -sd' ' | sed 's/"Item"/\n"Item"/g' | sed '/^$/d' | sort -t: -k2 -n | head -70
done
