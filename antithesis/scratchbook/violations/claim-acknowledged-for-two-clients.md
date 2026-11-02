# A compare-exchange claim is acknowledged to two clients at once, so both believe they hold the key

- **Name:** `claim-acknowledged-for-two-clients`
- **Guarantee:** [Guarantee 3](../guarantees.md#guarantee-3) (a compare-exchange key created with "only if absent" is granted to at most one client).
- **Version:** RavenDB 7.2.7 (`b8441640`). Seen on the build with the [duplicate-create fix](../../fixes/duplicate-create-both-acknowledged.patch) applied (fix-check run `c519f4192e9e15680f7f1ff6301b1c09-64-9`, 60 m, full faults, turbo), and the same check failed 4 times on unpatched 7.2.7 in iterate-3 (`d71157760999820edc19e729753ddd5b-64-9`, network faults only), whose details couldn't be read then.
- **Check that fired:** "successful compare-exchange write returned an index or value other than its own" (Guarantee 3 driver check).
- **Found:** live from the failure stream ([live-fixverify-1.ndjson](../logs/live-fixverify-1.ndjson)); probed inside the live run ([probe outputs](../probes/claim-acknowledged-for-two-clients/)).

<a id="timeline-a"></a>
## Timeline A (input hash -7943741949705953518, vtime 78.11)

[Log at the failing moment][a]

Assertion details: key `claims/0`, kind `claim` (create, expected index 0), op `c222754895fb8fd8-1-421199011b70659d`,
outcome `acked`, one HTTP send, produced index **110**, but the returned value's owner is
`3e4827737f31d4de-0-3b5a0385011093fb`, another client.

What the probe found (the probe ran over about 30 s of virtual time after the failing moment) ([output](../probes/claim-acknowledged-for-two-clients/01-client-78.1094046223443.txt)):

- **Client ledger** (shared volume, written before and after each send): both `c2227548…-1-421199…` and
  `3e482773…-0-3b5a03…` claimed `claims/0` with expected index 0, each sent once, and **both are recorded `acked`
  with produced index 110**. They are different worker processes using per-node stores with failover off.
- **Raft log** on raven1 (`/admin/cluster/log`; the raven2 excerpt in the probe output was cut off before index 110): index 110 is a single `AddOrUpdateCompareExchangeCommand`
  for `claims/0` with owner `3e482773…`. There is no entry carrying `c2227548…`'s value near it.
- **Stored value:** `claims/0` = owner `3e482773…` at index 110.
- **Cluster:** frequent leader changes (raven1 in term 15, raven2 in term 17–18, raven3 in term 24 with its log at index ~101).

So one client's claim was answered with the index and value of the other client's committed write, and the server
reported it as successful (`Successful` is computed as "the result's index equals the index of this request's Raft entry").

## Why it breaks the guarantee as written

Adversarial review: [adversarial/claim-acknowledged-for-two-clients.md](../adversarial/claim-acknowledged-for-two-clients.md) (verdict: stands).

RavenDB documents compare-exchange as the way to enforce uniqueness across the cluster, with atomic, index-checked,
Raft-consistent writes ([compare-exchange overview](https://docs.ravendb.net/7.1/compare-exchange/overview)). Two clients
were each told their create-if-absent succeeded, for the same key.

[a]: https://honey-whale.antithesis.com/search?search=v6veyJxIjp7Im4iOnsiciI6eyJoIjpbeyJoIjpbeyJjIjoibW9tZW50LnZ0aW1lIiwiZiI6ImdlbmVyYWwuY3VzdG9tIiwibyI6Im1hdGNoZXMiLCJ2IjoiNzguMTA5NDA0NjIyMzQ0MyJ9XSwibyI6Im9yIn0seyJoIjpbeyJjIjoibW9tZW50LmlucHV0X2hhc2giLCJmIjoiZ2VuZXJhbC5jdXN0b20iLCJvIjoibWF0Y2hlcyIsInYiOiItNzk0Mzc0MTk0OTcwNTk1MzUxOCJ9XSwibyI6Im9yIn1dLCJvIjoiYW5kIn0sInQiOnsiZyI6ZmFsc2UsIm0iOiIifSwieSI6Im5vbmUifX0sInMiOiJmN2Y2Zjc3MGVkZTIxY2I2NWY0MjVmODJiMTYyMGY3ZS02NC05In0
