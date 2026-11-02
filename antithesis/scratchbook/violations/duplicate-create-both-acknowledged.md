# Two cluster-wide transactions that create the same document are both acknowledged, and the second overwrites the first

- **Name:** `duplicate-create-both-acknowledged`
- **Guarantee:** [Guarantee 2](../guarantees.md#guarantee-2) (two cluster-wide transactions that modify the same document never both succeed).
- **Version:** RavenDB 7.2.7 (`b8441640`), current. Client RavenDB.Client 6.0.105.
- **Run:** iterate-5, `7946ae767e16707d48b0e25c268a1f35-64-9`, 30 m, full fault set (network faults; node pause, throttle and termination on the 3 servers; clock jumps), server data on named volumes. Also seen, and probed at vtime 62.33 (the [root-cause file's Timeline B](../rca/duplicate-create-both-acknowledged.md#timeline-b), with the guard-less change-vector evidence), in iterate-4 (`a7e6542447dc43500feddf7ea7b27693-64-9`) as "account created by an acknowledged cluster-wide open names a different creator".
- **Found:** live, from the run's failure stream ([live-iterate-5.ndjson](../logs/live-iterate-5.ndjson)), then probed inside the live run ([probe outputs](../probes/acked-cluster-create-overwritten/)).

## The failing check

"account balances do not sum to the opening balances of the accounts present": 8 accounts present, expected
total 8,000, every snapshot on several timelines totals exactly 8,501 (vtimes 51.8 to 59.4).

Timeline A is the same in the [root-cause file](../rca/duplicate-create-both-acknowledged.md#timeline-a); its Timeline B (run `a7e65424`) is not repeated here; Timeline C is a sibling of Timeline A in the same run.

| Timeline | Moment | Evidence |
|---|---|---|
| <a id="timeline-a"></a>Timeline A ([log][a]) | input hash 8274996213448103747, vtime 51.96 | ledger, every node's account documents and transfer records: [12-run5-client-51.95555042847991.txt](../probes/acked-cluster-create-overwritten/12-run5-client-51.95555042847991.txt) |
| <a id="timeline-c"></a>Timeline C ([log][c]) | input hash 5548514342849527899, vtime 58.13 | server survey and identity: [10-run5-*](../probes/acked-cluster-create-overwritten/), [11-run5-raven3-58.126140722306445.ndjson](../probes/acked-cluster-create-overwritten/11-run5-raven3-58.126140722306445.ndjson) |

Adversarial review: [adversarial/duplicate-create-both-acknowledged.md](../adversarial/duplicate-create-both-acknowledged.md) (verdict: stands). Root cause: [rca/duplicate-create-both-acknowledged.md](../rca/duplicate-create-both-acknowledged.md).

## What the probes showed (Timeline A)

- **Two acknowledged creates of `accounts/7`.** The client ledger (on the shared volume, written before and after each
  send) records `0ed05a6d9192c277-0-4d6967b9395ecc73` and `b82d92f5b99f8789-3-3e57a7d78e5aa613`, two different workers,
  both cluster-wide sessions with the client's failover, both `acked` after exactly **one** HTTP send each. Thirteen other
  creates of `accounts/7` were rejected with a concurrency error, as expected.
- **The second create overwrote the first after money had moved.** Transfer records out of `accounts/7` total 1,501
  more than the records into it, yet one opening balance is 1,000: the account was reset to 1,000 by the second create
  after 501 had already left. That is the 501 extra in every snapshot. All three nodes store `accounts/7` with
  `OpenedBy = 0ed05a6d…` and the same cluster-transaction change vector shape (`RAFT:…,TRXN:…`).
- **No data loss on restart.** raven3 restarted about 46 s into Timeline C and kept its data: same database ID
  (`4Osqqj…`, the only C entry in every change vector), system journal from before the restart.

## Why it breaks the guarantee as written

RavenDB documents cluster-wide transactions as conflict-free, protected by atomic guards, with a conflicting one
failing with a `ConcurrencyException` ([cluster transaction overview](https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview),
[transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support)). Two creates of one new
document, each expecting it to be absent, were both acknowledged, and the second silently replaced the first.

[a]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNTEuOTU1NTUwNDI4NDc5OTEifV0sIm8iOiJvciJ9LHsiaCI6W3siYyI6Im1vbWVudC5pbnB1dF9oYXNoIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiODI3NDk5NjIxMzQ0ODEwMzc0NyJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiIxNWJiY2ZiY2RlOGFmMmNiZjM4MmZiYTIwMGY2MDU0OS02NC05In0
[c]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNTguMTI2MTQwNzIyMzA2NDQ1In1dLCJvIjoib3IifSx7ImgiOlt7ImMiOiJtb21lbnQuaW5wdXRfaGFzaCIsImYiOiJnZW5lcmFsLmN1c3RvbSIsIm8iOiJtYXRjaGVzIiwidiI6IjU1NDg1MTQzNDI4NDk1Mjc4OTkifV0sIm8iOiJvciJ9XSwibyI6ImFuZCJ9LCJ0Ijp7ImciOmZhbHNlLCJtIjoiIn0sInkiOiJub25lIn19LCJzIjoiMTViYmNmYmNkZThhZjJjYmYzODJmYmEyMDBmNjA1NDktNjQtOSJ9
