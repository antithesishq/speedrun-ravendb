# Live queries

FAILED:
```
filter(ev => (a => a && a.hit && ((a.assert_type == "always" && a.condition === false) || (a.assert_type == "reachability" && !a.must_hit)))(ev.antithesis_assert))
```

REMAINDER (known signatures excluded):
```
filter(ev => (a => a && a.hit && ((a.assert_type == "always" && a.condition === false) || (a.assert_type == "reachability" && !a.must_hit)) && !(["account balances do not sum to the opening balances of the accounts present","account created by an acknowledged cluster-wide open names a different creator","unexpected server error during a cluster-wide transaction","account created by more than one acknowledged cluster-wide open","account balance does not match the transfer records into and out of it","rejected compare-exchange write was told the index it expected is current","successful compare-exchange write returned an index or value other than its own","account creator differs from its acknowledged cluster-wide open","two acknowledged compare-exchange writes produced the same index","two acknowledged compare-exchange writes expected the same index","two acknowledged compare-exchange writes in one command produced the same index","two acknowledged compare-exchange writes in one command expected the same index","compare-exchange key granted to a second claim without a release of the first","every server answered within the window after faults stopped","transfer record missing after its acknowledged cluster-wide transaction","acknowledged write missing on a node after the convergence window"]).includes(a.message))(ev.antithesis_assert))
```
