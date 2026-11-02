echo "== $(hostname) $(date -u +%FT%T)"
ls /ledger | head; ls /ledger/* | head -20
grep -rh "cbb619f9f8c7cf90-1-4f32399a5e37c726\|cbb619f9f8c7cf90-2-e7bd2be0dfecbbf6" /ledger 2>/dev/null | head -20
echo "-- all opens of accounts/1"
grep -rh '"accounts/1"' /ledger 2>/dev/null | grep -i '"open"' | head -30
