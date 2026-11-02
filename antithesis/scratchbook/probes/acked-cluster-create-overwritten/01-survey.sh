echo "== $(hostname) $(date -u +%T)"
for h in ravendb-raven1 ravendb-raven2 ravendb-raven3; do
  echo "--- $h topology"; curl -s -m 5 http://$h:8080/cluster/topology | head -c 600; echo
done
