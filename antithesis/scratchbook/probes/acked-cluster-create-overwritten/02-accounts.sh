echo "== $(hostname) $(date -u +%FT%T)"
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
 echo "--- $h uptime $(curl -s -m 5 http://$h:8080/admin/debug/server-id >/dev/null; echo) "
 curl -s -m 10 "http://$h:8080/admin/cluster/log" | grep -o '"Role":"[^"]*"\|"Term":[0-9]*\|"CommitIndex":[0-9]*' | paste -sd' '
 echo "accounts/1 doc:"; curl -s -m 10 "http://$h:8080/databases/antithesis/docs?id=accounts/1" | grep -o '"OpenedBy":"[^"]*"\|"Balance":[0-9-]*\|"@change-vector":"[^"]*"\|"@flags":"[^"]*"\|"@last-modified":"[^"]*"' | paste -sd' '
 echo "accounts/1 revisions:"; curl -s -m 10 "http://$h:8080/databases/antithesis/revisions?id=accounts/1&start=0&pageSize=12" | tr '{' '\n' | grep -o '"OpenedBy":"[^"]*"\|"Balance":[0-9-]*\|"@change-vector":"[^"]*"\|"@flags":"[^"]*"\|"@last-modified":"[^"]*"' | paste -sd' ' | sed 's/"Balance"/\n"Balance"/g'
 echo "atomic guard:"; curl -s -m 10 "http://$h:8080/databases/antithesis/cmpxchg?key=rvn-atomic/accounts/1" | head -c 300; echo
done
