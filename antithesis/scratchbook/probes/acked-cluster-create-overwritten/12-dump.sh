echo "== $(hostname) $(date -u +%FT%T) uptime_s=$(cut -d' ' -f1 /proc/uptime)"
echo "### LEDGER"
cat /ledger/cluster-tx-no-lost-update/*.jsonl | grep -v '"intent"'
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
 for i in 0 1 2 3 4 5 6 7; do
  echo "### REV $h accounts/$i"
  curl -s -m 5 "http://$h:8080/databases/antithesis/revisions?id=accounts/$i&start=0&pageSize=50" | tr '{' '\n' | grep -o '"Balance":[0-9-]*\|"OpenedBy":"[^"]*"\|"@change-vector":"[^"]*"\|"@flags":"[^"]*"' | paste -sd' ' | sed 's/"Balance"/\n"Balance"/g'
  echo "### DOC $h accounts/$i"
  curl -s -m 5 "http://$h:8080/databases/antithesis/docs?id=accounts/$i" | grep -o '"Balance":[0-9-]*\|"OpenedBy":"[^"]*"\|"@change-vector":"[^"]*"\|"@flags":"[^"]*"' | paste -sd' '
 done
 echo "### LEDGERDOCS $h"
 curl -s -m 10 "http://$h:8080/databases/antithesis/docs?startsWith=ledger/&pageSize=1024" | tr '{' '\n' | grep -o '"@id":"ledger/[^"]*"\|"From":"[^"]*"\|"To":"[^"]*"\|"Amount":[0-9]*' | paste -sd' ' | sed 's/"@id"/\n"@id"/g'
done
